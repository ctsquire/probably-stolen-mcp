using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// The rest of the shop's tools: faction requests on the PC, nightly services, the testing panels
    /// (water scanner, chemical scanner, water test strip, plant analyser), the magnifying glass and a
    /// screen capture to look through it, the labelers, using an item on its own, the wanted posters,
    /// the clientele board, and the Exchange.
    /// </summary>
    internal static class ShopToolsBridge
    {
        // ---- Faction requests (the shop PC) -----------------------------------------------------

        internal static RequestRow[] Requests(PlayerStore store)
        {
            var rows = new List<RequestRow>();
            if (store.storeRequests == null) return rows.ToArray();
            var owned = EmporiumEntry.Instance == null ? new List<GameItem>() : EmporiumEntry.Instance.GetAllOwnedItems();
            foreach (var request in store.storeRequests)
            {
                if (request == null) continue;
                int have = 0;
                foreach (var item in owned) if (item != null && request.CanThisItemFillRequest(item)) have++;
                rows.Add(new RequestRow
                {
                    requestId = request.id ?? "",
                    title = request.title ?? "",
                    description = ItemKnowledgeBridge.Plain(request.description),
                    requester = request.requesterName ?? "",
                    faction = request.GetFactionDisplayName() ?? "",
                    item = request.useCustomItemName ? request.requestedItem ?? "" : GeneralHelper.GetDisplayNameFromID(request.requiredItem) ?? request.requiredItem,
                    itemId = request.requiredItem ?? "",
                    count = request.requiredItemCount,
                    owned = have,
                    daysLeft = request.duration,
                    creditReward = request.creditReward,
                    reputationReward = request.reputationReward,
                    canFill = request.CanFillRequest(),
                });
            }
            return rows.ToArray();
        }

        internal static bool FillRequest(BridgeRequest request, BridgeReply reply, PlayerStore store)
        {
            if (ModHelper.IsOutsideStore() || store.lockAllFlag > 0) { reply.message = "Use the shop PC from inside the shop."; return false; }
            var target = store.storeRequests == null ? null : store.storeRequests.Find(r => r != null && r.id == request.requestId);
            if (target == null) { reply.message = "That request is not on the PC. Read get_shop_report for request IDs."; return false; }
            if (store.IsClientPresent())
            { reply.message = "Serve or dismiss the customer first: filling a request could hand over items on the counter."; return false; }
            if (request.expectedPrice != target.creditReward)
            { reply.message = "That request pays " + target.creditReward + " credits, not " + request.expectedPrice + ". Read get_shop_report again."; return false; }
            if (!target.CanFillRequest())
            { reply.message = "You do not own " + target.requiredItemCount + " of the requested item (locked containers do not count)."; return false; }
            int cash = store.playerCash;
            target.FillRequest();
            if (PCUIManager.Instance != null)
            {
                PCUIManager.Instance.OnChange();
                if (PCUIManager.Instance.storePC != null) PCUIManager.Instance.storePC.RefreshState();
            }
            reply.message = "Delivered \"" + target.title + "\" for " + (store.playerCash - cash) + " credits and " + target.reputationReward + " reputation.";
            return true;
        }

        // ---- Nightly services ------------------------------------------------------------------

        internal static int ServicesTotal(PlayerStore store)
        {
            int total = 0;
            if (store.storeService == null) return 0;
            foreach (var service in store.storeService)
            {
                if (service == null || !service.unlocked || service.IsOnCooldown()) continue;
                if (service.isMandatory || service.isUsing) total += service.cost;
            }
            return total;
        }

        internal static bool SetService(BridgeRequest request, BridgeReply reply, PlayerStore store)
        {
            var service = store.storeService == null ? null : store.storeService.Find(s => s != null && s.unlocked && s.id == request.serviceId);
            if (service == null) { reply.message = "Unknown service. Read nightlyServices in get_shop_report."; return false; }
            if (service.isMandatory) { reply.message = service.displayName + " is mandatory."; return false; }
            if (service.IsOnCooldown()) { reply.message = service.displayName + " is on cooldown for " + service.currentCooldown + " more day(s)."; return false; }
            service.isUsing = request.enabled;
            if (EndOfDayUIManager.Instance != null && EndOfDayUIManager.Instance.IsOpen) EndOfDayUIManager.Instance.InitUI();
            reply.message = service.displayName + (request.enabled ? " will run tonight." : " is switched off for tonight.") +
                " Tonight's services cost " + ServicesTotal(store) + " credits.";
            return true;
        }

        // ---- Testing panels ----------------------------------------------------------------------

        private sealed class Tester
        {
            internal string Name;
            internal GameObject Panel;
            internal Button Confront;
            internal Button Match;
            internal Action OnConfront;
            internal Action OnMatch;
            internal Action Close;
        }

        private static Tester OpenTester()
        {
            var water = WaterScannerUIManager.Instance;
            if (water != null && water.panel != null && water.panel.activeSelf)
                return new Tester { Name = "water_scanner", Panel = water.panel, Confront = water.confrontButton, Match = water.matchButton, OnConfront = water.OnConfront, OnMatch = water.OnMatch, Close = water.Close };
            var chem = ChemScannerUIManager.Instance;
            if (chem != null && chem.panel != null && chem.panel.activeSelf)
                return new Tester { Name = "chem_scanner", Panel = chem.panel, Confront = chem.confrontButton, Match = chem.matchButton, OnConfront = chem.OnConfront, OnMatch = chem.OnMatch, Close = chem.Close };
            var strip = WaterStripUIManager.Instance;
            if (strip != null && strip.panel != null && strip.panel.activeSelf)
                return new Tester { Name = "water_test_strip", Panel = strip.panel, Confront = strip.confrontButton, Match = strip.matchButton, OnConfront = strip.OnConfront, OnMatch = strip.OnMatch, Close = strip.Close };
            var plant = PlantAnalyserUIManager.Instance;
            if (plant != null && plant.UIPanel != null && plant.UIPanel.activeSelf)
                return new Tester { Name = "plant_analyser", Panel = plant.UIPanel, Close = plant.HideUI };
            return null;
        }

        private static bool Usable(Button button)
        {
            return button != null && button.gameObject.activeInHierarchy && button.interactable;
        }

        internal static void FillStatus(BridgeReply reply, PlayerStore store)
        {
            var tester = OpenTester();
            reply.testerOpen = tester == null ? "" : tester.Name;
            reply.testerText = tester == null ? "" : PanelText(tester.Panel);
            reply.canTesterConfront = tester != null && Usable(tester.Confront);
            reply.canTesterMatch = tester != null && Usable(tester.Match);
            var ui = StoreUIManager.Instance;
            reply.magnifying = ui != null && ui.isMagnifyingMode;
            reply.canMagnify = ui != null && !reply.magnifying && !ui.isShootingMode && store.currentClientInstance != null &&
                !store.isClientBeingArrested && !store.isHandlingShootout && !ModHelper.IsOutsideStore();
            reply.nightlyServicesCost = ServicesTotal(store);
        }

        internal static bool TesterAction(BridgeRequest request, BridgeReply reply)
        {
            var tester = OpenTester();
            if (tester == null) { reply.message = "No testing panel is open. Use a scanner, test strip, or analyser on an item first."; return false; }
            switch (request.command)
            {
                case "tester_confront":
                    if (!reply.canTesterConfront) { reply.message = "The " + tester.Name + " offers no confront button for this item."; return false; }
                    tester.OnConfront();
                    reply.message = "Confronted the customer with the test result. Advance the dialogue.";
                    return true;
                case "tester_match":
                    if (!reply.canTesterMatch) { reply.message = "The " + tester.Name + " offers no match-label button for this item."; return false; }
                    tester.OnMatch();
                    reply.message = "Relabelled the item to match the test result.";
                    return true;
                default:
                    tester.Close();
                    reply.message = "Closed the " + tester.Name + ".";
                    return true;
            }
        }

        /// <summary>Every visible text in a panel, top to bottom, as plain lines.</summary>
        internal static string PanelText(GameObject panel)
        {
            var lines = new List<string>();
            if (panel == null) return "";
            foreach (var text in panel.GetComponentsInChildren<TMPro.TextMeshProUGUI>(false))
            {
                string plain = ItemKnowledgeBridge.Plain(text == null ? null : text.text);
                if (plain.Length > 0) lines.Add(plain.Replace("\n", " / "));
            }
            return string.Join("\n", lines.ToArray());
        }

        // ---- Using an item on its own ------------------------------------------------------------

        internal static bool UseItem(GameItem item, BridgeReply reply, PlayerStore store)
        {
            var behaviours = ItemBehaviourManager.current;
            if (item == null) { reply.message = "Read the live inventory again and choose an item from it."; return false; }
            if (store.lockAllFlag > 0 || store.lockAllInventoryFlag > 0)
            { reply.message = "The game is not ready to use items right now."; return false; }
            if (ConfirmationGuard.Blocks(reply)) return false;
            string name = item.GetDisplayName(true);
            // Same order as double-clicking an item (ItemMouseDoubleClickHandler.ClickAction): activate,
            // otherwise a use behaviour, otherwise toggle. Like the game, do not activate a machine whose
            // activation would cancel the job it is running.
            if (!MachineHelper.HasCancelAction(item) && item.MayActivateSlotItem() && item.CanActivateSlotItem()) item.ActivateSlotItem();
            else if (behaviours != null && behaviours.MayUse(item) && behaviours.CanUse(item)) behaviours.Use(item);
            else if (item.MayToggleSlotItem() && item.CanToggleSlotItem()) item.ToggleSlotItem();
            else { reply.message = name + " cannot be used on its own right now."; return false; }
            if (ConfirmationGuard.Decline(reply, name)) return false;
            reply.message = "Used " + name + ". Read the live shop (testerOpen, dialogue) and inventory for the result.";
            return true;
        }

        // ---- Magnifying glass and screen capture ---------------------------------------------------

        internal static bool Magnifier(BridgeRequest request, BridgeReply reply)
        {
            var ui = StoreUIManager.Instance;
            switch (request.command)
            {
                case "magnifier_enter":
                    if (!reply.canMagnify) { reply.message = "The magnifying glass needs a customer at the counter."; return false; }
                    ui.EnterMagnifyingMode();
                    reply.message = "Looking at the customer through the magnifying glass. Use capture_screen to see them.";
                    return true;
                case "magnifier_zoom":
                    if (!reply.magnifying) { reply.message = "Enter the magnifying glass first."; return false; }
                    ui.ToggleMagnifyZoom();
                    reply.message = "Toggled the magnifier zoom.";
                    return true;
                default:
                    if (!reply.magnifying) { reply.message = "The magnifying glass is not in use."; return false; }
                    ui.ExitMagnifyingMode();
                    reply.message = "Put the magnifying glass down.";
                    return true;
            }
        }

        /// <summary>Captures the game screen at the end of the frame into the mod data folder as a JPEG.</summary>
        internal static IEnumerator Capture(string modId, string fileName)
        {
            yield return new WaitForEndOfFrame();
            Texture2D shot = null;
            try
            {
                shot = ScreenCapture.CaptureScreenshotAsTexture();
                ModHelper.WriteModDataFileBytes(modId, fileName + ".tmp", ImageConversion.EncodeToJPG(shot, 75));
                System.IO.File.Move(System.IO.Path.Combine(ModHelper.GetModDataFolder(modId), fileName + ".tmp"),
                    System.IO.Path.Combine(ModHelper.GetModDataFolder(modId), fileName));
            }
            finally
            {
                if (shot != null) UnityEngine.Object.Destroy(shot);
            }
        }

        // ---- Labelers ----------------------------------------------------------------------------

        private static bool Owns(string tag)
        {
            var entry = EmporiumEntry.Instance;
            if (entry == null) return false;
            foreach (var item in entry.GetAllOwnedItems()) if (item != null && item.IsTag(tag)) return true;
            return false;
        }

        internal static bool Label(GameItem item, BridgeRequest request, BridgeReply reply)
        {
            if (item == null) { reply.message = "Read the live inventory again and choose an item from it."; return false; }
            if (!Owns(LabelerHelper.LABELER_TAG)) { reply.message = "You need a Labeler to relabel items."; return false; }
            var rows = new List<LabelRow>();
            ItemFeature chosen = null;
            foreach (var feature in item.itemFeatures)
            {
                if (feature == null || !LabelerHelper.IsEditableLabelFeature(feature)) continue;
                var options = ItemConditionList.conditionLookup[feature.category];
                var labels = new List<string>();
                foreach (var option in options) labels.Add(option.identifier + " = " + ItemKnowledgeBridge.Plain(option.display) + " (" + option.GetModValueFormated() + ")");
                string name;
                if (!ItemFeatureList.CategoryNames.TryGetValue(feature.category, out name)) name = feature.category;
                rows.Add(new LabelRow
                {
                    category = feature.category,
                    name = name,
                    current = feature.GetCurrentItemCondition().identifier,
                    options = string.Join("; ", labels.ToArray()),
                });
                if (feature.category == request.labelCategory) chosen = feature;
            }
            reply.labels = rows.ToArray();
            if (string.IsNullOrEmpty(request.labelCategory))
            {
                reply.message = rows.Count == 0 ? "This item has no label the Labeler can change." : "Listed the item's editable labels.";
                return true;
            }
            if (chosen == null) { reply.message = "That label category is not editable on this item."; return false; }
            var list = ItemConditionList.conditionLookup[chosen.category];
            int index = list.FindIndex(c => c.identifier == request.labelCondition);
            if (index < 0) { reply.message = "Choose a condition identifier from the label's options."; return false; }
            chosen.fakeCondition = list[index];
            chosen.SetExposed(false);
            WaterFeatureHelper.OnWaterLabelUpdated(chosen, index);
            rows.Find(row => row.category == chosen.category).current = chosen.GetCurrentItemCondition().identifier;
            reply.message = "Relabelled " + item.GetDisplayName(true) + ": " + ItemKnowledgeBridge.Plain(list[index].display) + ".";
            return true;
        }

        internal static bool Rename(GameItem item, BridgeRequest request, BridgeReply reply)
        {
            if (item == null) { reply.message = "Read the live inventory again and choose an item from it."; return false; }
            if (!Owns("LABELER_BLUE")) { reply.message = "You need a Blue Labeler to rename items."; return false; }
            if (item.identifier == "dossier") { reply.message = "The Blue Labeler cannot rename that."; return false; }
            string name = (request.newName ?? "").Trim();
            if (name.Length > 40) { reply.message = "Keep the name to 40 characters."; return false; }
            if (name.Length == 0) GeneralHelper.RemoveCustomName(item);
            else GeneralHelper.SetCustomName(item, name);
            if (item.contentWindow != null && item.contentWindow.IsVisible()) item.contentWindow.SetTitle(item.GetDisplayName(true));
            reply.message = name.Length == 0 ? "Cleared the custom name." : "Renamed the item to \"" + name + "\".";
            return true;
        }

        // ---- Wanted posters, clientele board, Exchange --------------------------------------------

        internal static string WantedPosters(PlayerStore store)
        {
            var lines = new List<string>();
            var seen = new HashSet<string>();
            // The posters live on a board whose objects stay inactive until it is shown, so include
            // inactive ones, but only those in the loaded scene (not prefab assets).
            foreach (var poster in Resources.FindObjectsOfTypeAll<WantedElement>())
            {
                if (poster == null || !poster.gameObject.scene.IsValid() || string.IsNullOrEmpty(poster.identifier) || !seen.Add(poster.identifier)) continue;
                int status;
                bool caught = store.wantedStatus != null && store.wantedStatus.TryGetValue(poster.identifier, out status) && status == 1;
                lines.Add(StoreClientListDict.GetClientDisplayName(poster.identifier) + (caught ? " (crossed out: arrested)" : ""));
            }
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>The clientele board's text: who the display case and the day's traffic will bring.</summary>
        internal static string Clientele()
        {
            var board = ClienteleUIManager.Instance;
            if (board == null || board.panel == null) return "";
            bool wasOpen = board.panel.activeSelf;
            if (!wasOpen) board.panel.SetActive(true);
            try
            {
                board.RefreshUI();
                var lines = new List<string>();
                foreach (var text in new[] { board.merchandiseCustomerTMP, board.normalCustomerTitleTMP, board.normalCustomerTMP })
                {
                    string plain = ItemKnowledgeBridge.Plain(text == null ? null : text.text);
                    if (plain.Length > 0) lines.Add(plain);
                }
                return string.Join("\n", lines.ToArray());
            }
            finally
            {
                if (!wasOpen) board.panel.SetActive(false);
            }
        }

        internal static ExchangeRow[] Exchange(PlayerStore store)
        {
            var rows = new List<ExchangeRow>();
            var manager = store.exchangeManager;
            if (manager == null || !manager.isExchangeUnlocked) return rows.ToArray();
            var offers = new List<ExchangeBarter>();
            if (manager.activeBarter != null) offers.AddRange(manager.activeBarter);
            if (manager.promotionalBarter != null)
                foreach (var barter in manager.promotionalBarter)
                    if (barter != null && manager.activePromotionalBarterIds.Contains(barter.identifier)) offers.Add(barter);
            foreach (var barter in offers)
            {
                if (barter == null) continue;
                var needs = new List<string>();
                foreach (var condition in barter.conditions)
                {
                    if (condition == null) continue;
                    if (!string.IsNullOrEmpty(condition.requiredDisplay)) needs.Add(condition.requiredDisplay);
                    else if (!string.IsNullOrEmpty(condition.requiredItemId)) needs.Add(GeneralHelper.GetDisplayNameFromID(condition.requiredItemId) ?? condition.requiredItemId);
                    else if (!string.IsNullOrEmpty(condition.requiredItemTag)) needs.Add(condition.requiredItemTag);
                }
                rows.Add(new ExchangeRow
                {
                    exchangeId = barter.identifier ?? "",
                    requires = string.Join(", ", needs.ToArray()),
                    promotional = barter.isPromotional || manager.activePromotionalBarterIds.Contains(barter.identifier),
                    readyTonight = barter.IsRequiredItemPresent(),
                });
            }
            return rows.ToArray();
        }
    }

    [Serializable]
    internal sealed class RequestRow
    {
        public string requestId;
        public string title;
        public string description;
        public string requester;
        public string faction;
        public string item;
        public string itemId;
        public int count;
        public int owned;
        public int daysLeft;
        public int creditReward;
        public int reputationReward;
        public bool canFill;
    }

    [Serializable]
    internal sealed class LabelRow
    {
        public string category;
        public string name;
        public string current;
        public string options;
    }

    [Serializable]
    internal sealed class ExchangeRow
    {
        public string exchangeId;
        public string requires;
        public bool promotional;
        public bool readyTonight;
    }
}
