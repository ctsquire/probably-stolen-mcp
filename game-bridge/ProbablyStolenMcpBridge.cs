using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace ProbablyStolenMcpBridge
{
    public sealed class BridgeMod : IMod
    {
        private ModLog log;
        private BridgeRunner runner;

        public void Init(ModManifest manifest)
        {
            log = new ModLog(manifest);
        }

        public void OnEnable()
        {
            if (runner != null) return;
            var host = new GameObject("Probably Stolen MCP Bridge");
            UnityEngine.Object.DontDestroyOnLoad(host);
            runner = host.AddComponent<BridgeRunner>();
            runner.Log = log;
        }

        public void OnDisable()
        {
            if (runner == null) return;
            runner.enabled = false;
            UnityEngine.Object.Destroy(runner.gameObject);
            runner = null;
        }
    }

    public sealed class BridgeRunner : MonoBehaviour
    {
        private const string ModId = "probably_stolen_mcp_bridge";
        private const int ReadProtocolVersion = 1;
        private const int ActionProtocolVersion = 2;
        private const int BridgeVersion = 34;
        /// <summary>Largest request the bridge acts on; larger ones get an error reply.</summary>
        private const int MaxRequestLength = 4096;
        /// <summary>Requests this large are not even parsed, so the caller times out.</summary>
        private const int MaxReadableRequestLength = 65536;
        private const float CleanupIntervalSeconds = 60f;
        private static readonly TimeSpan StaleFileAge = TimeSpan.FromMinutes(1);
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private readonly string bridgeInstance = Guid.NewGuid().ToString("N");
        internal ModLog Log;
        private float nextPoll;
        private float nextCleanup;
        private string shopSession = "";
        /// <summary>The PlayerStore the current shopSession belongs to; a different one means a different game.</summary>
        private PlayerStore sessionStore;
        private StoreClientInstance previousCustomer;
        private string customerToken = "";
        private readonly InventoryBridge inventory = new InventoryBridge();
        private readonly AfterhoursBridge afterhours = new AfterhoursBridge();
        private readonly StatusOverlay statusOverlay = new StatusOverlay();
        private readonly SecurityBridge security = new SecurityBridge();
        private readonly DialogueBridge dialogue = new DialogueBridge();
        private readonly OfferBridge offers = new OfferBridge();
        private readonly TradeBridge trades = new TradeBridge();
        private readonly MenuBridge mainMenu = new MenuBridge();
        /// <summary>Request files that could not be read or deleted, logged once each until the next cleanup.</summary>
        private readonly HashSet<string> unreadableRequests = new HashSet<string>();

        /// <summary>Until when a requested sleep counts as under way, if the shop never leaves CLOSED.</summary>
        private float sleepUntil;

        private McpServer mcpServer;

        /// <summary>
        /// The game saves the night at the end of a half-second fade, with nothing locked and the shop still
        /// CLOSED. Sleeping again would run a second night; leaving could lose this one.
        /// </summary>
        private bool IsSleeping(PlayerStore store)
        {
            if (sleepUntil > 0f && (Time.unscaledTime >= sleepUntil || store.storeState.ToString() != "CLOSED")) sleepUntil = 0f;
            return sleepUntil > 0f;
        }

        private void OnEnable()
        {
            ModHook.OnGameLoadedLate += BeginShopSession;
            ModHelper.WriteModDataFileText(ModId, "bridge-version.txt", BridgeVersion.ToString());
            CleanUpStaleFiles();
            StartMcpServer();
        }

        /// <summary>Prototype: answers AI apps directly on 127.0.0.1. The file bridge keeps working if this cannot start.</summary>
        private void StartMcpServer()
        {
            try
            {
                var starting = new McpServer(McpServer.DefaultPort, "0." + N(BridgeVersion) + ".0", McpTools.Definitions, CallMcpTool,
                    error => { if (Log != null) Log.Error(error); });
                starting.Start();
                mcpServer = starting;
            }
            catch (Exception error)
            {
                // Usually another program, or a second copy of the game, holds the port.
                if (Log != null) Log.Error(error);
            }
        }

        private McpToolReply CallMcpTool(string tool, Newtonsoft.Json.Linq.JObject arguments)
        {
            string command, query;
            int limit, offset;
            string problem = McpTools.Read(tool, arguments, out command, out query, out limit, out offset);
            if (problem != null) return new McpToolReply { Text = problem, IsError = true };
            var reply = Execute(new BridgeRequest
            {
                version = ReadProtocolVersion, id = Guid.NewGuid().ToString("N"), command = command, query = query, limit = limit, offset = offset,
            });
            return new McpToolReply { Text = SerializeReply(reply), IsError = !reply.ok };
        }

        private void OnDisable()
        {
            if (mcpServer != null) mcpServer.Stop();
            mcpServer = null;
            ModHook.OnGameLoadedLate -= BeginShopSession;
            statusOverlay.Clear();
        }

        private void BeginShopSession()
        {
            shopSession = Guid.NewGuid().ToString("N");
            sessionStore = PlayerStore.IsInstanceExist() ? PlayerStore.Instance : null;
            mainMenu.LoadFinished();
            ResetSessionState();
        }

        private void EndShopSession()
        {
            shopSession = "";
            sessionStore = null;
            ResetSessionState();
        }

        private void ResetSessionState()
        {
            previousCustomer = null;
            customerToken = "";
            sleepUntil = 0f;
            inventory.Invalidate();
            afterhours.Reset();
            statusOverlay.Clear();
            security.Reset();
            dialogue.Reset();
            DealBridge.Reset();
            offers.Reset();
            trades.Reset();
        }

        private System.Collections.IEnumerator QuitAfterReply()
        {
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
        }

        private void Update()
        {
            statusOverlay.Tick();
            if (mcpServer != null) mcpServer.Tick();
            if (Time.unscaledTime < nextPoll) return;
            nextPoll = Time.unscaledTime + 0.02f; // about once a frame; a request waits at most ~20 ms
            if (Time.unscaledTime >= nextCleanup) CleanUpStaleFiles();

            var files = ModHelper.ListModDataFiles(ModId);
            if (files == null) return;
            foreach (var file in files)
            {
                if (!file.StartsWith("request-", StringComparison.Ordinal) ||
                    !file.EndsWith(".json", StringComparison.Ordinal)) continue;
                string id = file.Substring(8, file.Length - 13);
                Guid ignored;
                if (!Guid.TryParseExact(id, "N", out ignored)) continue;
                // A file that cannot be read or deleted yet (a scanner may hold it) must not block
                // the requests behind it; it is retried on the next poll.
                if (ProcessRequest(file, id)) break;
            }
        }

        /// <summary>Handles one request file. Returns false when the file could not be read and deleted yet.</summary>
        private bool ProcessRequest(string file, string id)
        {
            string content;
            try
            {
                content = ModHelper.ReadModDataFileText(ModId, file);
                // Deleting before acting means a request can never run twice.
                if (!ModHelper.DeleteModDataFile(ModId, file)) return false;
            }
            catch (Exception error)
            {
                if (unreadableRequests.Add(file) && Log != null) Log.Error(error);
                return false;
            }

            BridgeRequest accepted = null;
            try
            {
                if (string.IsNullOrEmpty(content) || content.Length > MaxReadableRequestLength) return true;

                var request = JsonUtility.FromJson<BridgeRequest>(content);
                long now = (long)(DateTime.UtcNow - Epoch).TotalMilliseconds;
                if (request == null || request.id != id || request.expiresAtMs <= now || request.expiresAtMs > now + 15000) return true;

                accepted = request;
                BridgeReply reply;
                if (request.version != ReadProtocolVersion && request.version != ActionProtocolVersion)
                {
                    // Answer instead of letting the caller time out. The reply carries the caller's
                    // version, so a newer server can read it and report this bridge's version.
                    reply = NewReply(request);
                    reply.message = "This bridge (version " + N(BridgeVersion) + ") does not understand protocol version " +
                        N(request.version) + ". Close the game and run npx -y probably-stolen-mcp@latest install.";
                }
                else if (content.Length > MaxRequestLength)
                {
                    // Refused before running, so the caller hears why instead of timing out.
                    reply = NewReply(request);
                    reply.message = "The request is too large (" + content.Length + " characters; the limit is " + MaxRequestLength + ").";
                }
                else if (request.command == "bridge_info")
                {
                    reply = NewReply(request);
                    reply.ok = true;
                    reply.bridgeInstance = bridgeInstance;
                }
                else if (request.version == ReadProtocolVersion && !IsReadCommand(request.command))
                {
                    reply = NewReply(request);
                    reply.message = "Update the Probably Stolen MCP server to send gameplay actions to this bridge.";
                }
                else if (request.version == ActionProtocolVersion && request.bridgeInstance != bridgeInstance)
                {
                    reply = NewReply(request);
                    reply.message = "The bridge restarted. Read the live shop before sending another action.";
                }
                else reply = Execute(request);
                ModHelper.WriteModDataFileText(ModId, "response-" + id + ".json", SerializeReply(reply));
            }
            catch (Exception error)
            {
                if (Log != null) Log.Error(error);
                if (accepted != null) WriteErrorReply(accepted, error);
            }
            return true;
        }

        private static bool IsReadCommand(string command)
        {
            switch (command)
            {
                case "status":
                case "inventory":
                case "list_saves":
                case "new_game_options":
                case "list_commissary":
                case "report":
                case "capture_screen":
                case "list_phone_contacts":
                case "list_wild_upgrades":
                    return true;
                default:
                    return false;
            }
        }

        private static BridgeReply NewReply(BridgeRequest request)
        {
            return new BridgeReply
            {
                version = request.version, id = request.id, bridgeVersion = BridgeVersion, bridgeWarnings = GameApiCheck.Warnings,
            };
        }

        /// <summary>Tells the caller a command failed inside the game instead of leaving it to time out.</summary>
        private void WriteErrorReply(BridgeRequest request, Exception error)
        {
            try
            {
                var reply = NewReply(request);
                reply.actionMayHaveRun = request.version == ActionProtocolVersion;
                reply.message = "The game hit an error while handling '" + request.command + "' (" + error.GetType().Name + ": " +
                    error.Message + "). It may have partly happened; read the live shop before trying again.";
                ModHelper.WriteModDataFileText(ModId, "response-" + request.id + ".json", JsonUtility.ToJson(reply));
            }
            catch (Exception secondError)
            {
                if (Log != null) Log.Error(secondError);
            }
        }

        /// <summary>
        /// Deletes request and reply files left behind when a caller stopped waiting (a timeout, a
        /// cancelled call, or a server that exited). Live exchanges finish within 15 seconds.
        /// </summary>
        private void CleanUpStaleFiles()
        {
            nextCleanup = Time.unscaledTime + CleanupIntervalSeconds;
            unreadableRequests.Clear();
            try
            {
                string folder = ModHelper.GetModDataFolder(ModId);
                DateTime cutoff = DateTime.UtcNow - StaleFileAge;
                foreach (string path in System.IO.Directory.GetFiles(folder))
                {
                    string name = Path.GetFileName(path);
                    bool exchange = (name.StartsWith("request-", StringComparison.Ordinal) || name.StartsWith("response-", StringComparison.Ordinal)) &&
                        (name.EndsWith(".json", StringComparison.Ordinal) || name.EndsWith(".json.tmp", StringComparison.Ordinal));
                    bool screenshot = name.StartsWith("screenshot-", StringComparison.Ordinal) &&
                        (name.EndsWith(".jpg", StringComparison.Ordinal) || name.EndsWith(".jpg.tmp", StringComparison.Ordinal));
                    if (!exchange && !screenshot) continue;
                    if (File.GetLastWriteTimeUtc(path) >= cutoff) continue;
                    try { File.Delete(path); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (Exception error)
            {
                if (Log != null) Log.Error(error);
            }
        }

        private static string Quote(string value)
        {
            if (value == null) return "null";
            var b = new System.Text.StringBuilder("\"");
            foreach (char c in value)
            {
                if (c == '"' || c == '\\') { b.Append('\\'); b.Append(c); }
                else if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            return b.Append('"').ToString();
        }

        /// <summary>
        /// JsonUtility writes the reply's plain fields but, in the game, leaves out the arrays of row
        /// classes from this mod's assembly even though they are [Serializable] (checked in game on
        /// bridge 22: saveSlots, scenarios and perks vanished without this). So each row array is
        /// appended by hand, unless JsonUtility did write it.
        /// </summary>
        private static string SerializeReply(BridgeReply reply)
        {
            string basic = JsonUtility.ToJson(reply);
            var b = new System.Text.StringBuilder(basic.Substring(0, basic.Length - 1));
            AppendRows(b, basic, "inventoryItems", reply.inventoryItems, (builder, x) => builder
                 .Append("{\"itemId\":").Append(N(x.itemId)).Append(",\"containerId\":").Append(N(x.containerId))
                 .Append(",\"name\":").Append(Quote(x.name)).Append(",\"identifier\":").Append(Quote(x.identifier))
                 .Append(",\"quantity\":").Append(N(x.quantity)).Append(",\"canMove\":").Append(x.canMove ? "true" : "false")
                 .Append(",\"canBeOutingBackpack\":").Append(x.canBeOutingBackpack ? "true" : "false")
                .Append(",\"details\":").Append(Quote(x.details ?? ""))
                .Append(",\"inspectable\":").Append(x.inspectable ? "true" : "false")
                .Append(",\"important\":").Append(x.important ? "true" : "false")
                .Append(",\"nightEatingTarget\":").Append(x.nightEatingTarget ? "true" : "false")
                .Append(",\"machinePart\":").Append(Quote(x.machinePart ?? "")).Append('}'));
            AppendRows(b, basic, "gunOrderRequirements", reply.gunOrderRequirements, (builder, x) => builder
                .Append("{\"kind\":").Append(Quote(x.kind)).Append(",\"stat\":").Append(Quote(x.stat))
                .Append(",\"comparison\":").Append(Quote(x.comparison)).Append(",\"value\":").Append(N(x.value))
                .Append(",\"current\":").Append(N(x.current)).Append(",\"reward\":").Append(N(x.reward))
                .Append(",\"met\":").Append(x.met ? "true" : "false").Append('}'));
            AppendRows(b, basic, "inventoryContainers", reply.inventoryContainers, (builder, x) => builder
                .Append("{\"containerId\":").Append(N(x.containerId)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"acceptsItems\":").Append(x.acceptsItems ? "true" : "false").Append('}'));
            AppendRows(b, basic, "dialogueChoices", reply.dialogueChoices, (builder, x) => builder
                .Append("{\"choiceId\":").Append(N(x.choiceId)).Append(",\"label\":").Append(Quote(x.label))
                .Append(",\"actionName\":").Append(Quote(x.actionName)).Append(",\"enabled\":").Append(x.enabled ? "true" : "false")
                .Append(",\"price\":").Append(N(x.price)).Append(",\"priceEffect\":").Append(Quote(x.priceEffect ?? "")).Append('}'));
            AppendRows(b, basic, "customerOffers", reply.customerOffers, (builder, x) => builder
                .Append("{\"offerId\":").Append(N(x.offerId)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"quantity\":").Append(N(x.quantity)).Append(",\"location\":").Append(Quote(x.location))
                .Append(",\"selected\":").Append(x.selected ? "true" : "false")
                .Append(",\"canSelect\":").Append(x.canSelect ? "true" : "false")
                .Append(",\"price\":").Append(N(x.price)).Append(",\"rewardValue\":").Append(N(x.rewardValue))
                .Append(",\"inspectable\":").Append(x.inspectable ? "true" : "false")
                .Append(",\"details\":").Append(Quote(x.details ?? "")).Append('}'));
            AppendRows(b, basic, "negotiatedItemFeatures", reply.negotiatedItemFeatures, (builder, x) => builder
                .Append("{\"featureId\":").Append(N(x.featureId)).Append(",\"section\":").Append(Quote(x.section))
                .Append(",\"claim\":").Append(Quote(x.claim)).Append(",\"exposed\":").Append(x.exposed ? "true" : "false")
                .Append(",\"discovered\":").Append(x.discovered ? "true" : "false")
                .Append(",\"notebook\":").Append(Quote(x.notebook)).Append('}'));
            AppendRows(b, basic, "requests", reply.requests, (builder, x) => builder
                .Append("{\"requestId\":").Append(Quote(x.requestId)).Append(",\"title\":").Append(Quote(x.title))
                .Append(",\"description\":").Append(Quote(x.description)).Append(",\"requester\":").Append(Quote(x.requester))
                .Append(",\"faction\":").Append(Quote(x.faction)).Append(",\"item\":").Append(Quote(x.item))
                .Append(",\"itemId\":").Append(Quote(x.itemId)).Append(",\"count\":").Append(N(x.count)).Append(",\"owned\":").Append(N(x.owned))
                .Append(",\"daysLeft\":").Append(N(x.daysLeft)).Append(",\"creditReward\":").Append(N(x.creditReward))
                .Append(",\"reputationReward\":").Append(N(x.reputationReward))
                .Append(",\"canFill\":").Append(x.canFill ? "true" : "false").Append('}'));
            AppendRows(b, basic, "exchangeOffers", reply.exchangeOffers, (builder, x) => builder
                .Append("{\"exchangeId\":").Append(Quote(x.exchangeId)).Append(",\"requires\":").Append(Quote(x.requires))
                .Append(",\"promotional\":").Append(x.promotional ? "true" : "false")
                .Append(",\"readyTonight\":").Append(x.readyTonight ? "true" : "false").Append('}'));
            AppendRows(b, basic, "labels", reply.labels, (builder, x) => builder
                .Append("{\"category\":").Append(Quote(x.category)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"current\":").Append(Quote(x.current)).Append(",\"options\":").Append(Quote(x.options)).Append('}'));
            AppendRows(b, basic, "confrontOptions", reply.confrontOptions, (builder, x) => builder
                .Append("{\"optionId\":").Append(N(x.optionId)).Append(",\"label\":").Append(Quote(x.label)).Append('}'));
            AppendRows(b, basic, "phoneContacts", reply.phoneContacts, (builder, x) => builder
                .Append("{\"number\":").Append(N(x.number)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"state\":").Append(Quote(x.state)).Append(",\"willAnswer\":").Append(x.willAnswer ? "true" : "false").Append('}'));
            AppendRows(b, basic, "wildUpgrades", reply.wildUpgrades, (builder, x) => builder
                .Append("{\"upgradeId\":").Append(Quote(x.upgradeId)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"description\":").Append(Quote(x.description)).Append(",\"price\":").Append(N(x.price))
                .Append(",\"unlocked\":").Append(x.unlocked ? "true" : "false")
                .Append(",\"canPurchase\":").Append(x.canPurchase ? "true" : "false").Append('}'));
            AppendRows(b, basic, "saveSlots", reply.saveSlots, (builder, x) => builder
                .Append("{\"slot\":").Append(N(x.slot)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"scenarioId\":").Append(Quote(x.scenarioId)).Append(",\"day\":").Append(N(x.day))
                .Append(",\"credits\":").Append(N(x.credits)).Append(",\"lastSaved\":").Append(Quote(x.lastSaved))
                .Append(",\"version\":").Append(Quote(x.version)).Append(",\"fileExists\":").Append(x.fileExists ? "true" : "false").Append('}'));
            AppendRows(b, basic, "scenarios", reply.scenarios, (builder, x) => builder
                .Append("{\"scenarioId\":").Append(Quote(x.scenarioId)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"tag\":").Append(Quote(x.tag)).Append(",\"canStart\":").Append(x.canStart ? "true" : "false")
                .Append(",\"skipsIntro\":").Append(x.skipsIntro ? "true" : "false")
                .Append(",\"modded\":").Append(x.modded ? "true" : "false").Append('}'));
            AppendRows(b, basic, "difficulties", reply.difficulties, (builder, x) => builder
                .Append("{\"difficultyId\":").Append(Quote(x.difficultyId)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"summary\":").Append(Quote(x.summary)).Append(",\"canStart\":").Append(x.canStart ? "true" : "false").Append('}'));
            AppendRows(b, basic, "perks", reply.perks, (builder, x) => builder
                .Append("{\"perkId\":").Append(Quote(x.perkId)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"description\":").Append(Quote(x.description)).Append(",\"cost\":").Append(N(x.cost))
                .Append(",\"extraSlots\":").Append(N(x.extraSlots))
                .Append(",\"incompatibleWith\":").Append(Quote(x.incompatibleWith)).Append('}'));
            AppendRows(b, basic, "bargainOptions", reply.bargainOptions, (builder, x) => builder
                .Append("{\"type\":").Append(Quote(x.type)).Append(",\"percents\":").Append(Ints(x.percents))
                .Append(",\"successChance\":").Append(Ints(x.successChance)).Append(",\"leaveChance\":").Append(Ints(x.leaveChance))
                .Append(",\"canOffer\":").Append(x.canOffer ? "true" : "false")
                .Append(",\"offered\":").Append(x.offered ? "true" : "false").Append('}'));
            AppendRows(b, basic, "commissaryItems", reply.commissaryItems, (builder, x) => builder
                .Append("{\"itemId\":").Append(Quote(x.itemId)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"price\":").Append(N(x.price)).Append(",\"stock\":").Append(N(x.stock))
                .Append(",\"canBuy\":").Append(x.canBuy ? "true" : "false").Append('}'));
            AppendRows(b, basic, "reportEvents", reply.reportEvents, (builder, x) => builder
                .Append("{\"name\":").Append(Quote(x.name)).Append(",\"eventId\":").Append(Quote(x.eventId))
                .Append(",\"kind\":").Append(Quote(x.kind)).Append(",\"description\":").Append(Quote(x.description))
                .Append(",\"priceEffects\":").Append(Quote(x.priceEffects))
                .Append(",\"firstDay\":").Append(N(x.firstDay)).Append(",\"lastDay\":").Append(N(x.lastDay)).Append('}'));
            AppendRows(b, basic, "nightlyServices", reply.nightlyServices, (builder, x) => builder
                .Append("{\"serviceId\":").Append(Quote(x.serviceId)).Append(",\"name\":").Append(Quote(x.name))
                .Append(",\"cost\":").Append(N(x.cost)).Append(",\"mandatory\":").Append(x.mandatory ? "true" : "false")
                .Append(",\"selected\":").Append(x.selected ? "true" : "false")
                .Append(",\"cooldownDays\":").Append(N(x.cooldownDays)).Append('}'));
            return b.Append('}').ToString();
        }

        private static string Ints(int[] values)
        {
            return values == null ? "[]" : "[" + string.Join(",", Array.ConvertAll(values, v => N(v))) + "]";
        }

        /// <summary>
        /// A number as JSON. The game's culture can write a minus sign as U+2212 (Swedish, Finnish,
        /// Norwegian and others), which is not valid JSON, so always use the invariant culture.
        /// </summary>
        internal static string N(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static void AppendRows<T>(System.Text.StringBuilder builder, string basic, string field, T[] rows,
            Action<System.Text.StringBuilder, T> appendRow)
        {
            if (rows == null || basic.Contains("\"" + field + "\":")) return;
            builder.Append(",\"").Append(field).Append("\":[");
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0) builder.Append(',');
                appendRow(builder, rows[i]);
            }
            builder.Append(']');
        }

        private BridgeReply Execute(BridgeRequest request)
        {
            var menu = MainMenuUIController.Instance;
            bool atMainMenu = menu != null && menu.isActiveAndEnabled;
            PlayerStore store = !atMainMenu && EmporiumEntry.Instance != null && PlayerStore.IsInstanceExist() ? PlayerStore.Instance : null;
            var reply = NewReply(request);
            reply.atMainMenu = atMainMenu;
            if (request.command == "status")
            {
                reply.gameVersion = CreditQuote.RunningGameVersion;
                reply.dialoguePricesVerified = CreditQuote.NamesVerified;
            }
            // A session belongs to one PlayerStore. The main menu ends it, and a different store
            // (a game started or loaded from the game's own menus, or a brand-new game, which does
            // not raise OnGameLoadedLate) starts a fresh one.
            if (atMainMenu) { if (shopSession.Length > 0) EndShopSession(); }
            else if (store != null && !ReferenceEquals(store, sessionStore)) BeginShopSession();
            reply.gameLoading = store == null && mainMenu.IsLoading(menu, atMainMenu);
            if (request.command == "capture_screen")
            {
                reply.screenshotFile = "screenshot-" + request.id + ".jpg";
                StartCoroutine(ShopToolsBridge.Capture(ModId, reply.screenshotFile));
                reply.ok = true;
                reply.message = "Capturing the screen.";
                return reply;
            }
#if BRIDGE_FAULT_TEST
            if (request.command == "debug_culture")
            {
                // Only in builds made with -Define BRIDGE_FAULT_TEST: sets the culture the game formats
                // numbers with, to test replies in other locales. An empty query restores the invariant culture.
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    string.IsNullOrEmpty(request.query) ? CultureInfo.InvariantCulture : new CultureInfo(request.query);
                reply.ok = true;
                reply.message = "Culture '" + System.Threading.Thread.CurrentThread.CurrentCulture.Name + "': -12 formats as " + (-12).ToString() + ".";
                return reply;
            }
#endif
            // At the main menu there is no shop session, but quitting is still allowed (#93).
            if (request.command == "quit_game" && atMainMenu)
            {
                StartCoroutine(QuitAfterReply());
                reply.ok = true;
                reply.message = "Game exit requested from the main menu.";
                return reply;
            }
            if (MenuBridge.Handles(request.command))
            {
                if (mainMenu.Act(request, reply, menu, atMainMenu)) EndShopSession();
                return reply;
            }
            if (store == null || shopSession.Length == 0)
            {
                reply.ok = request.command == "status";
                reply.message = reply.gameLoading ? "The game is loading. Read the live shop again in a few seconds."
                    : "Load a shop in Probably Stolen before sending game actions.";
                return reply;
            }

            FillShopState(reply, store);
            if (request.command == "status")
            {
                reply.ok = true;
                return reply;
            }
            if (request.command == "report")
            {
                ReportBridge.Fill(reply, store);
                return reply;
            }
            if (request.command == "inventory")
            {
                if (reply.outingInTransit) { reply.message = "Wait for the outing transition to finish."; return reply; }
                inventory.List(request, reply);
                return reply;
            }

            if (request.shopSession != shopSession)
            {
                reply.message = "The active shop changed. Read the live shop before sending another action.";
                return reply;
            }

            if (reply.outingInTransit && request.command != "quit_game" && request.command != "set_game_status")
            { reply.message = "Wait for the outing transition to finish."; return reply; }
            if (IsSleeping(store) && request.command != "set_game_status")
            { reply.message = "The night is being saved. Read the live shop until shopState is no longer CLOSED."; return reply; }
            if (reply.runEnded && request.command != "quit_game" && request.command != "set_game_status" &&
                request.command != "return_to_menu" && request.command != "continue_playing" && request.command != "exit_to_menu")
            { reply.message = "The run has ended (" + reply.endingId + "). Use continue_playing or return_to_main_menu."; return reply; }

            switch (request.command)
            {
                case "set_game_status":
                    string status = (request.statusText ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
                    if (status.Length > 180 || request.statusSeconds < 5 || request.statusSeconds > 120)
                    { reply.message = "Enter up to 180 characters and a duration of 5 to 120 seconds."; return reply; }
                    if (!statusOverlay.Show(transform, status, request.statusSeconds))
                    { reply.message = "The game could not display the status box."; return reply; }
                    reply.message = status.Length == 0 ? "Cleared the in-game status box." : "Updated the in-game status box.";
                    break;

                case "quit_game":
                    StartCoroutine(QuitAfterReply());
                    reply.message = "Game exit requested; unsaved changes will be lost.";
                    break;
                case "return_to_menu":
                    reply.ok = RunEndBridge.ReturnToMenu(reply);
                    return reply;

                case "exit_to_menu":
                {
                    // The pause menu's Main Menu button. Progress since the last save (sleeping saves) is dropped.
                    var ui = StoreUIManager.Instance;
                    if (ui == null || ui.escapeUIManager == null)
                    { reply.message = "The pause menu is unavailable."; return reply; }
                    ui.escapeUIManager.OnMainMenu();
                    reply.ok = true;
                    reply.message = "Leaving for the main menu; anything since the last save is discarded. Read the live shop until atMainMenu is true.";
                    return reply;
                }

                case "continue_playing":
                    if (!RunEndBridge.ContinuePlaying(reply)) return reply;
                    break;

                case "bargain":
                    if (!DealBridge.Bargain(request, reply, store, customerToken)) return reply;
                    inventory.Invalidate();
                    break;

                case "accept_wholesale":
                    if (!TradeBridge.CheckQuote(request, reply, reply.wholesaleTradeToken)) return reply;
                    if (!DealBridge.AcceptWholesale(request, reply, store, customerToken)) return reply;
                    inventory.Invalidate();
                    break;

                case "next_barter_set":
                case "previous_barter_set":
                case "accept_barter":
                    if (!DealBridge.BarterAction(request, reply, customerToken)) return reply;
                    inventory.Invalidate();
                    break;

                case "buy_information":
                    if (!DealBridge.BuyInformation(request, reply, customerToken)) return reply;
                    break;

#if BRIDGE_FAULT_TEST
                case "debug_throw":
                    // Only in builds made with -Define BRIDGE_FAULT_TEST, to test error replies.
                    throw new InvalidOperationException("fault injection test");
#endif
                case "fill_request":
                    if (!ShopToolsBridge.FillRequest(request, reply, store)) return reply;
                    inventory.Invalidate();
                    break;

                case "set_service":
                    if (!ShopToolsBridge.SetService(request, reply, store)) return reply;
                    break;

                case "tester_confront":
                case "tester_match":
                case "tester_close":
                    if (!ShopToolsBridge.TesterAction(request, reply)) return reply;
                    break;

                case "magnifier_enter":
                case "magnifier_zoom":
                case "magnifier_exit":
                    if (!ShopToolsBridge.Magnifier(request, reply)) return reply;
                    break;

                case "use_item":
                case "label_item":
                case "rename_item":
                {
                    GameItem owned = inventory.Find(request);
                    bool used = request.command == "use_item" ? ShopToolsBridge.UseItem(owned, reply, store)
                        : request.command == "label_item" ? ShopToolsBridge.Label(owned, request, reply)
                        : ShopToolsBridge.Rename(owned, request, reply);
                    if (!used) return reply;
                    if (request.command != "label_item" || !string.IsNullOrEmpty(request.labelCategory)) inventory.Invalidate();
                    break;
                }

                case "weigh_item":
                    if (!ItemKnowledgeBridge.Weigh(reply, store)) return reply;
                    break;

                case "expose_feature":
                    if (!ItemKnowledgeBridge.Expose(request, reply, store)) return reply;
                    break;

                case "inspect_item":
                case "appraise_item":
                {
                    bool fromOffer = !string.IsNullOrEmpty(request.offerToken);
                    if (fromOffer && request.customerToken != customerToken)
                    { reply.message = "That customer is no longer at the counter. Read the live shop again."; return reply; }
                    GameItem target = fromOffer ? offers.Find(request, reply) : inventory.Find(request);
                    if (target == null)
                    {
                        reply.message = fromOffer ? "The customer's offer changed. Read the live shop again."
                            : "Read the live inventory again and choose an item from it.";
                        return reply;
                    }
                    bool done = request.command == "inspect_item"
                        ? ItemKnowledgeBridge.Inspect(target, reply)
                        : ItemKnowledgeBridge.Appraise(target, request, reply, store);
                    if (!done) return reply;
                    inventory.Invalidate();
                    break;
                }

                case "confront_item":
                    if (!ItemKnowledgeBridge.Confront(request, reply)) return reply;
                    break;

                case "close_inspection":
                    if (!ItemKnowledgeBridge.CloseInspection(reply)) return reply;
                    break;

                case "list_commissary":
                case "buy_commissary":
                case "redeem_food_stamps":
                case "redeem_lottery":
                    if (!CommissaryBridge.Act(request, reply, store)) return reply;
                    if (request.command != "list_commissary") inventory.Invalidate();
                    break;
                case "close_report":
                    if (AdvCalendarUIManager.Instance == null) { reply.message = "Calendar is not available."; return reply; }
                    AdvCalendarUIManager.Instance.CloseUI();
                    reply.message = "Closed the calendar report.";
                    break;

                case "open_shop":
                    if (store.storeState.ToString() != "MORNING" || !store.CanStartDay() || StoreShutterButton.Instance == null || store.lockShutterButtonFlag > 0)
                    { reply.message = "The shop is not ready to open."; return reply; }
                    StoreShutterButton.Instance.OnClick();
                    reply.message = "Requested opening the shop.";
                    break;

                case "close_shop":
                    if (!reply.canCloseShop || StoreShutterButton.Instance == null)
                    { reply.message = "Serve or dismiss all customers before closing the shop."; return reply; }
                    StoreShutterButton.Instance.OnClick();
                    reply.message = "Requested closing the shop.";
                    break;

                case "sleep":
                    if (!reply.canSleep)
                    { reply.message = "The shop is not ready for sleep."; return reply; }
                    // The game disables End Day when tonight's services cost more than your cash.
                    if (reply.nightlyServicesCost > store.playerCash)
                    {
                        reply.message = "Tonight's services cost " + reply.nightlyServicesCost + " but you have " + store.playerCash +
                            ". Switch some off with set_nightly_service first.";
                        return reply;
                    }
                    // PlayerStore.EndNight destroys everything left on the front counter (EmporiumEntry.ClearFrontInv),
                    // and the game gives no warning. Worthless paperwork the game leaves there (the daily newspaper, an Incident Slip) does not block sleep. Seen in game 1.0.1.5: a Recycler left there was lost overnight.
                    var entry = EmporiumEntry.Instance;
                    var counter = entry == null ? null : entry.frontInvinvElement;
                    if (counter != null && entry.invElement != null)
                    {
                        // Move what is worth keeping into the shop inventory first, the way a player would.
                        var stuck = new List<string>();
                        foreach (var item in new List<GameItem>(counter.childItems))
                        {
                            if (item == null || item.unitCount <= 0 || !GeneralHelper.IsItemOwned(item) ||
                                item.IsID("newspaper") || item.GetNegociatedValue() <= 0) continue;
                            var slot = entry.invElement.TryFindOneValidInventorySlot(item);
                            int quantity = item.unitCount;
                            if (slot == null || slot.targetItem != null || !ReferenceEquals(slot.inventory, entry.invElement) ||
                                slot.numTransfer < quantity || slot.TryAcceptOnce(quantity) != quantity)
                                stuck.Add(item.GetDisplayName(true));
                        }
                        if (stuck.Count > 0)
                        {
                            reply.message = "The game destroys everything left on the front counter overnight, and the shop inventory has no room for " +
                                string.Join(", ", stuck.ToArray()) + ". Move it somewhere with move_item first.";
                            return reply;
                        }
                    }
                    var bed = UnityEngine.Object.FindObjectOfType<StoreBedroll>();
                    if (bed == null || EndOfDayUIManager.Instance == null) { reply.message = "Bed or end-of-day interface is unavailable."; return reply; }
                    bed.OnClick();
                    if (!EndOfDayUIManager.Instance.IsOpen) { reply.message = "The end-of-day screen did not open."; return reply; }
                    // Opening the screen prices some services again (a Current Converter changed after closing).
                    int servicesCost = ShopToolsBridge.ServicesTotal(store);
                    if (servicesCost > store.playerCash)
                    {
                        EndOfDayUIManager.Instance.CloseUI(true);
                        reply.message = "Tonight's services now cost " + servicesCost + " but you have " + store.playerCash +
                            ". Switch some off with set_nightly_service first.";
                        return reply;
                    }
                    sleepUntil = Time.unscaledTime + 10f;
                    EndOfDayUIManager.Instance.OnEndDayButtonClick();
                    reply.message = "Requested sleep and the nightly save.";
                    break;

                case "sell_negotiated":
                case "buy_negotiated":
                    if (!reply.hasCustomer || customerToken != request.customerToken || store.currentNegociatedItem == null ||
                        store.currentNegociatedItem.GetNegociatedValue() != request.expectedPrice)
                    { reply.message = "The customer, item, or price changed. Read the live shop again."; return reply; }
                    if (!TradeBridge.CheckQuote(request, reply, reply.negotiatedTradeToken)) return reply;
                    if (request.command == "sell_negotiated")
                    {
                        if (!reply.canSell) { reply.message = "The game does not allow this sale."; return reply; }
                        store.SellItemFromTable();
                    }
                    else
                    {
                        if (!reply.canBuy) { reply.message = "The game does not allow this purchase."; return reply; }
                        store.BuyItemFromTable();
                    }
                    reply.message = "Requested the transaction; inspect the shop to verify its outcome.";
                    break;

                case "buy_property":
                case "pay_rent":
                case "advance_dialogue":
                case "choose_dialogue":
                    if (!dialogue.Act(request, reply, store)) return reply;
                    break;

                case "take_gun_reward":
                    if (!offers.TakeGunReward(request, reply, store)) return reply;
                    break;
                case "select_customer_offer":
                    if (!offers.Select(request, reply, store)) return reply;
                    inventory.Invalidate();
                    break;

                case "list_phone_contacts":
                case "dial_phone":
                case "hang_up_phone":
                case "list_wild_upgrades":
                case "buy_wild_upgrade":
                case "close_wild_network":
                    if (!PhoneBridge.Act(request, reply, store)) return reply;
                    break;

                case "move_item":
                    inventory.Move(request, reply, store);
                    return reply;

                case "use_item_on_item":
                    inventory.UseOn(request, reply, store, offers);
                    if (reply.ok) FillShopState(reply, store);
                    return reply;

                case "fit_gun_mod":
                    inventory.FitGunMod(request, reply, store);
                    if (reply.ok) FillShopState(reply, store);
                    return reply;

                case "sell_all":
                    if (!TradeBridge.SellAll(request, reply, customerToken)) return reply;
                    inventory.Invalidate();
                    break;

                case "buy_all":
                    bool bought = TradeBridge.BuyAll(request, reply, store, customerToken);
                    inventory.Invalidate();
                    if (!bought) { FillShopState(reply, store); return reply; }
                    break;

                case "deliver_gun_order":
                    if (!GunBridge.Deliver(request, reply, customerToken)) return reply;
                    inventory.Invalidate();
                    break;

                case "scratch_ticket":
                    inventory.Scratch(request, reply, store);
                    if (reply.ok) FillShopState(reply, store);
                    return reply;

                case "select_outing_backpack":
                    inventory.SelectBackpack(request, reply, store);
                    if (reply.ok) FillShopState(reply, store);
                    return reply;

                case "inspect_fish_tank":
                case "open_fish_tank":
                case "close_fish_tank":
                    inventory.FishTankAction(request, reply, store);
                    return reply;

                case "inspect_machine":
                case "open_machine":
                case "close_machine":
                    inventory.MachineAction(request, reply, store);
                    return reply;

                case "dismantle_machine":
                    inventory.DismantleMachine(request, reply, store);
                    return reply;

                case "report_customer":
                case "equip_shotgun":
                case "fire_shotgun":
                case "holster_shotgun":
                    if (!security.Act(request, reply, store)) return reply;
                    break;

                case "visit_dumping_ground":
                case "visit_commissary":
                case "visit_dr_jackson":
                case "search_dumping_ground":
                case "return_to_shop":
                    if (!afterhours.Act(request, reply)) return reply;
                    inventory.Invalidate();
                    break;

                case "call_next":
                    if (!reply.canCallNext)
                    {
                        reply.message = "The game is not ready to call another customer.";
                        return reply;
                    }
                    store.TryCallNextClient();
                    reply.message = "Requested the next customer.";
                    break;

                case "dismiss":
                    if (!reply.canDismiss || request.customerToken != customerToken)
                    {
                        reply.message = "That customer is no longer at the counter or cannot be dismissed now.";
                        return reply;
                    }
                    store.TryPlayerDismissCurrentClient(false);
                    reply.message = "Requested dismissal of the current customer.";
                    break;

                default:
                    reply.message = "Unknown game action.";
                    return reply;
            }

            reply.ok = true;
            FillShopState(reply, store);
            return reply;
        }

        private void FillShopState(BridgeReply reply, PlayerStore store)
        {
            // Dr. Jackson sells over the shop counters during an outing, like a customer at an open shop.
            bool atDoctor = ModHelper.IsOutsideStore() && ModHelper.GetCurrentAfterhourLocationId() == AfterhoursBridge.Doctor;
            bool atOpenShop = (store.storeState.ToString() == "OPEN" && !ModHelper.IsOutsideStore()) || atDoctor;
            bool present = store.IsClientPresent();
            var customer = present ? store.currentClientInstance : null;
            if (!ReferenceEquals(customer, previousCustomer))
            {
                previousCustomer = customer;
                customerToken = customer == null ? "" : Guid.NewGuid().ToString("N");
            }

            var blueprint = customer == null ? null : customer.GetClientBlueprint();
            reply.loaded = true;
            reply.shopSession = shopSession;
            reply.day = StoreStation.Instance == null ? 0 : StoreStation.GetDayCounter();
            reply.credits = store.GetCash();
            reply.nightEatingActive = StartingPerk.IsNightEating();
            reply.nightEatingChance = reply.nightEatingActive ? StartingPerkContent.GetNightEatingChance(store.nightEatingBalance) : 0;
            reply.shopState = store.storeState.ToString();
            reply.queuedCustomers = store.GetClientInQueueCount();
            reply.hasCustomer = present;
            reply.customerName = blueprint == null ? "" : blueprint.displayName;
            reply.customerIntent = blueprint == null ? "" : store.GetCurrentClientIntent().ToString();
            reply.customerToken = customerToken;
            security.FillStatus(reply, store, blueprint, atOpenShop);
            bool counterReady = atOpenShop && !reply.shotgunEquipped && !reply.shotgunTransitioning && !reply.securityResponding;
            reply.canCallNext = counterReady && !present && store.CanNextClient();
            reply.canDismiss = counterReady && !atDoctor && customer != null && store.CanDismissCurrentClient();
            reply.atDrJackson = atDoctor;
            reply.canOpenShop = store.storeState.ToString() == "MORNING" && store.CanStartDay() && store.lockShutterButtonFlag <= 0;
            reply.canCloseShop = counterReady && !present && store.GetClientInQueueCount() == 0 && store.CanEndDay() && store.lockShutterButtonFlag <= 0;
            reply.propertyPaid = store.IsPropertyPaid;
            reply.propertyPrice = store.GetStoreBuyPrice(false);
            var item = customer == null ? null : store.currentNegociatedItem;
            reply.negotiatedItem = item == null ? "" : item.GetDisplayName(true);
            reply.negotiatedPrice = item == null ? 0 : item.GetNegociatedValue();
            reply.canSell = counterReady && item != null && blueprint.IsClientBuying() && store.CanSellItemFromTable(false);
            reply.canBuy = counterReady && item != null && blueprint.IsClientSelling() && store.CanBuyItemFromTable();
            afterhours.FillStatus(reply, store);
            dialogue.FillStatus(reply, store, blueprint);
            offers.FillStatus(reply, store, blueprint, counterReady && !reply.outingInTransit);
            GunBridge.FillStatus(reply, store, blueprint, counterReady && !reply.outingInTransit);
            TradeBridge.FillStatus(reply, store, blueprint, counterReady && !reply.outingInTransit);
            PhoneBridge.FillStatus(reply, store);
            DealBridge.FillStatus(reply, store, blueprint, counterReady && !reply.outingInTransit);
            trades.FillQuotes(reply, store);
            ItemKnowledgeBridge.FillStatus(reply, store, counterReady && !reply.outingInTransit);
            ShopToolsBridge.FillStatus(reply, store);
            CommissaryBridge.FillStatus(reply, store);
            RunEndBridge.FillStatus(reply);
            var calendar = AdvCalendarUIManager.Instance;
            reply.reportOpen = calendar != null && calendar.UIPanel != null && calendar.UIPanel.activeSelf;
            if (reply.runEnded)
            {
                // Nothing at the counter can be used on the ending screen.
                reply.bargainAvailable = false;
                reply.bargainBlockReason = "The run has ended.";
                reply.bargainOptions = new BargainRow[0];
                reply.canMagnify = false;
                reply.canDismiss = false;
                reply.canBuyProperty = false;
                reply.canPayRentNow = false;
            }
            reply.statusText = statusOverlay.Message;
            reply.statusVisible = statusOverlay.IsVisible;
            reply.canSleep = reply.shopState == "CLOSED" && reply.outingLocation.Length == 0 &&
                !reply.outingInTransit && store.lockAllFlag <= 0 && EndOfDayUIManager.Instance != null && !IsSleeping(store);
        }
    }

    [Serializable]
    internal sealed class BridgeRequest
    {
        public int version;
        public string id;
        public long expiresAtMs;
        public string bridgeInstance;
        public string command;
        public string shopSession;
        public string customerToken;
        public string barterToken;
        public string tradeToken;
        public string query;
        public int limit;
        public int offset;
        public string inventorySnapshot;
        public int itemId;
        public int destinationId;
        public int targetItemId;
        public bool redeem;
        public int quantity;
        public long expectedPrice;
        public int slot;
        public int leaveGroundCount;
        public string statusText;
        public int statusSeconds;
        public string reportReason;
        public string dialogueToken;
        public int choiceId;
        public string offerToken;
        public int offerId;
        public int[] offerIds;
        public bool acceptLoss;
        public long phoneNumber;
        public string upgradeId;
        public string scenarioId;
        public string difficultyId;
        public bool skipIntro;
        public bool endless;
        public string[] perkIds;
        public string bargainType;
        public int bargainPercent;
        public string commissaryItemId;
        public int featureItemId;
        public int featureId;
        public string exposeTool;
        public int estimate;
        public string requestId;
        public string serviceId;
        public bool enabled;
        public string labelCategory;
        public string labelCondition;
        public string newName;
    }

    [Serializable]
    internal sealed class BridgeReply
    {
        public int version;
        public int bridgeVersion;
        public string bridgeWarnings;
        /// <summary>The running game's Application.version, on status replies.</summary>
        public string gameVersion;
        /// <summary>On status replies: the dialogue price table was checked on this game version.</summary>
        public bool dialoguePricesVerified;
        public string bridgeInstance;
        public bool actionMayHaveRun;
        public string id;
        public bool ok;
        public string message;
        public bool loaded;
        public string shopSession;
        public int day;
        public int credits;
        public string shopState;
        public int queuedCustomers;
        public bool hasCustomer;
        public string customerName;
        public string customerIntent;
        public string customerToken;
        public bool canCallNext;
        public bool canDismiss;
        public string inventorySnapshot;
        public InventoryItem[] inventoryItems;
        public InventoryContainer[] inventoryContainers;
        public int matchingItems;
        public bool hasMoreItems;
        public bool hasMoreContainers;
        public string itemName;
        public string machineKind;
        public bool machineWindowOpen;
        public string machineStatus;
        public string destinationName;
        public int requestedQuantity;
        public int movedQuantity;
        public bool canOpenShop;
        public bool canCloseShop;
        public bool propertyPaid;
        public int propertyPrice;
        public bool canBuyProperty;
        public string negotiatedItem;
        public long negotiatedPrice;
        public bool canSell;
        public bool canBuy;
        public int customerBudget;
        public string notBuyingReason;
        public int sellAllValue;
        public string negotiatedTradeToken;
        public string sellAllTradeToken;
        public string buyAllTradeToken;
        public string wholesaleTradeToken;
        public bool canSellAll;
        public int buyAllTotal;
        public int buyAllValue;
        public bool canBuyAll;
        public string buyAllBlockReason;
        public bool canSleep;
        public string outingLocation;
        public string outingBackpack;
        public string outingBlockReason;
        public bool outingInTransit;
        public int outingsLeft;
        public int lastOutingDay;
        public bool canVisitDumpingGround;
        public bool canVisitCommissary;
        public bool canVisitDoctor;
        public string commissaryBlockReason;
        public string doctorBlockReason;
        public bool canSearchDumpingGround;
        public bool canReturnToShop;
        public int searchesLeft;
        public int groundStacks;
        public float minorWoundChancePercent;
        public float majorWoundChancePercent;
        public bool tankWindowOpen;
        public int tankContainerId;
        public int waterSlotContainerId;
        public int dispenserContainerId;
        public bool tankHasWaterContainer;
        public int tankWaterMl;
        public int tankRequiredWaterMl;
        public float tankWastePercent;
        public bool tankHasLiveStock;
        public bool tankHasPower;
        public string statusText;
        public bool statusVisible;
        public bool securityAlarmAvailable;
        public bool securityResponding;
        public bool canReportCustomer;
        public string offerStolenItem;
        public string offerSeriousContrabandItem;
        public bool shotgunUnlocked;
        public bool shotgunEquipped;
        public bool shotgunTransitioning;
        public bool canEquipShotgun;
        public bool canFireShotgun;
        public bool canHolsterShotgun;
        public string dialogueToken;
        public string dialogueSpeaker;
        public string dialogueChannel;
        public string dialogueLine;
        public DialogueChoiceRow[] dialogueChoices;
        public bool canAdvanceDialogue;
        public bool rentIsActive;
        public int daysUntilRent;
        public int rentAmount;
        public bool canPayRentNow;
        public bool mortgageActive;
        public int mortgagePaymentsLeft;
        public int mortgagePayment;
        public int mortgagePayoffAmount;
        public bool nightEatingActive;
        public int nightEatingChance;
        public string offerToken;
        public CustomerOfferRow[] customerOffers;
        public bool gunOrderActive;
        public int gunOrderTier;
        public string gunOrderKind;
        public string gunOrderRequest;
        public int gunOrderBaseReward;
        public string gunOrderGun;
        public string gunOrderGunStats;
        public bool gunOrderAccepted;
        public int gunOrderReward;
        public string gunOrderTradeToken;
        public string gunOrderRewardKind;
        public int gunOrderCreditValue;
        public int gunOrderRewardAllowance;
        public bool gunOrderFactionDeal;
        public string gunOrderFaction;
        public bool gunRewardPickOpen;
        public int gunRewardLeft;
        public bool canDeliverGunOrder;
        public GunOrderRow[] gunOrderRequirements;
        public bool canReturnToMenu;
        public bool phoneOpen;
        public bool phoneInCall;
        public long phoneNumber;
        public bool canDialPhone;
        public PhoneContactRow[] phoneContacts;
        public bool wildNetworkOpen;
        public int wildFavor;
        public WildUpgradeRow[] wildUpgrades;
        public bool atMainMenu;
        public SaveSlotRow[] saveSlots;
        public ScenarioRow[] scenarios;
        public DifficultyRow[] difficulties;
        public PerkRow[] perks;
        public bool perksAllowed;
        public int maxPerkPoints;
        public int basePerkCount;
        public bool gameLoading;
        public string screenshotFile;
        public bool atDrJackson;
        public string testerOpen;
        public string testerText;
        public bool canTesterConfront;
        public bool canTesterMatch;
        public bool magnifying;
        public bool canMagnify;
        public int nightlyServicesCost;
        public bool marketplaceRequestsUnlocked;
        public RequestRow[] requests;
        public string wantedPosters;
        public string clientele;
        public bool exchangeUnlocked;
        public ExchangeRow[] exchangeOffers;
        public LabelRow[] labels;
        public int negotiatedItemId;
        public string negotiatedItemDetails;
        public FeatureRow[] negotiatedItemFeatures;
        public bool canWeighItem;
        public bool inspectionOpen;
        public string inspectingItem;
        public string inspectionCloseUp;
        public ConfrontOptionRow[] confrontOptions;
        public bool canConfront;
        public bool reportOpen;
        public string nightlyReport;
        public long totalWealth;
        public int storeAttractiveness;
        public int trashAttractivenessPenalty;
        public string landlordNotice;
        public string propertyNotice;
        public string activePerks;
        public ReportEventRow[] reportEvents;
        public ReportServiceRow[] nightlyServices;
        public string customerWants;
        public string customerRefuses;
        public string customerRestrictions;
        public string customerAttractedBy;
        public bool bargainAvailable;
        public string bargainBlockReason;
        public BargainRow[] bargainOptions;
        public string bargainOutcome;
        public bool wholesaleAvailable;
        public int wholesalePrice;
        public int wholesaleDiscount;
        public bool canAcceptWholesale;
        public bool barterActive;
        public string barterToken;
        public string barterText;
        public string barterWants;
        public string barterItemPlacedResponse;
        public string barterItems;
        public int barterSet;
        public int barterSetCount;
        public bool barterAcceptable;
        public bool canCycleBarter;
        public bool canAcceptBarter;
        public bool infoDealerActive;
        public int infoPrice;
        public bool canBuyInformation;
        public int commissaryTokens;
        public CommissaryItemRow[] commissaryItems;
        public bool runEnded;
        public string endingId;
        public string endingReason;
        public string endingDescription;
        public bool canContinuePlaying;
    }
}
