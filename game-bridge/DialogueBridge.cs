using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProbablyStolenMcpBridge
{
    internal sealed class DialogueBridge
    {
        private const string RentChoice = "pay rent choice";
        private const string BuyoutChoice = "buyout choice";
        private Dialogue previousLine;
        private string previousCustomer;
        private string token;

        internal void Reset()
        {
            previousLine = null;
            previousCustomer = null;
            token = "";
        }

        internal void FillStatus(BridgeReply reply, PlayerStore store, StoreClient customer)
        {
            var ui = DialogUIManager.Instance;
            var phone = DialoguePhoneUIManager.Instance;
            var phoneLine = phone == null ? null : phone.GetCurrentDialog();
            var line = phoneLine ?? (ui == null ? null : ui.GetCurrentDialog());
            if (!ReferenceEquals(line, previousLine) || previousCustomer != reply.customerToken)
            {
                previousLine = line;
                previousCustomer = reply.customerToken;
                token = line == null ? "" : Guid.NewGuid().ToString("N");
            }
            reply.dialogueToken = line == null ? "" : token;
            reply.dialogueChannel = line == null ? "" : phoneLine != null ? "phone" : "counter";
            reply.dialogueSpeaker = line == null ? "" : line.title;
            reply.dialogueLine = line == null ? "" : line.plainText;
            reply.dialogueChoices = null;
            reply.canAdvanceDialogue = false;

            reply.rentIsActive = store.IsPayingRent();
            reply.daysUntilRent = store.IsPropertyPaid ? 0 : store.dayUntilRent;
            reply.rentAmount = reply.rentIsActive ? store.GetRentValue() : 0;
            reply.mortgageActive = store.isPayingMortgage;
            reply.mortgagePaymentsLeft = store.isPayingMortgage ? store.mortgageWeekLeft : 0;
            reply.mortgagePayment = store.isPayingMortgage ? store.mortgageWeeklyPayment : 0;
            // Game 1.0.1: the loan shark's weekly visit can settle every remaining week at once.
            reply.mortgagePayoffAmount = store.isPayingMortgage ? store.GetMortgagePayoffAmount() : 0;
            reply.canPayRentNow = false;
            reply.canBuyProperty = false;

            if (line == null || reply.outingInTransit) return;
            var choices = GetVisibleChoices(phoneLine != null ? phone.dialogChoiceBubbles : ui.dialogChoiceBubbles, line, store);
            reply.dialogueChoices = choices;
            reply.canAdvanceDialogue = choices.Length == 0;
            if (!IsLandlordAtCounter(reply, customer)) return;
            reply.canPayRentNow = store.CanPayRent() && FindEnabledChoice(choices, RentChoice) != null;
            reply.canBuyProperty = store.CanBuyOutStore() && FindEnabledChoice(choices, BuyoutChoice) != null;
        }

        internal bool Act(BridgeRequest request, BridgeReply reply, PlayerStore store)
        {
            var ui = DialogUIManager.Instance;
            var phone = DialoguePhoneUIManager.Instance;
            bool phoneDialogue = reply.dialogueChannel == "phone";
            if ((phoneDialogue ? phone == null : ui == null) || reply.dialogueToken.Length == 0 ||
                (request.command != "buy_property" && request.dialogueToken != reply.dialogueToken))
            { reply.message = "Read the current dialogue again before acting."; return false; }

            if (request.command == "advance_dialogue")
            {
                if (!reply.canAdvanceDialogue)
                { reply.message = "Choose one of the displayed responses to continue."; return false; }
                if (phoneDialogue) phone.OnAdvancePressed();
                else ui.OnAdvancePressed();
                reply.message = "Requested advancing the current dialogue.";
                return true;
            }

            DialogueChoiceRow choice;
            if (request.command == "pay_rent" || request.command == "buy_property")
            {
                bool payingRent = request.command == "pay_rent";
                bool available = payingRent ? reply.canPayRentNow : reply.canBuyProperty;
                long amount = payingRent ? reply.rentAmount : reply.propertyPrice;
                choice = available && request.expectedPrice == amount ?
                    FindEnabledChoice(reply.dialogueChoices, payingRent ? RentChoice : BuyoutChoice) : null;
                if (choice == null)
                { reply.message = "The Landlord is not offering that payment at the expected price."; return false; }
            }
            else
            {
                choice = Array.Find(reply.dialogueChoices, row => row.choiceId == request.choiceId && row.enabled);
                if (choice == null)
                { reply.message = "That response is no longer available."; return false; }
                if ((choice.actionName == RentChoice && !reply.canPayRentNow) ||
                    (choice.actionName == BuyoutChoice && !reply.canBuyProperty))
                { reply.message = "That property payment is no longer available."; return false; }
                if (!PriceConfirmed(choice, request, reply)) return false;
            }

            if (phoneDialogue) phone.SelectChoice(choice.choiceId - 1);
            else ui.SelectChoice(choice.choiceId - 1);
            reply.message = "Selected the game response: " + choice.label;
            return true;
        }

        private static bool PriceConfirmed(DialogueChoiceRow choice, BridgeRequest request, BridgeReply reply)
        {
            if (choice.priceEffect == "unknown")
            { reply.message = "The bridge could not verify the credit effect of that response. Choose it in the game after reading the dialogue."; return false; }
            if (choice.priceEffect != "pay" && choice.priceEffect != "receive")
            {
                if (request.expectedPrice > 0)
                { reply.message = "That response moves no credits, not " + request.expectedPrice + ". Read the dialogue again."; return false; }
                return true;
            }
            if (request.expectedPrice == choice.price) return true;
            string verb = choice.priceEffect == "pay" ? "costs" : "pays";
            reply.message = "That response " + verb + " " + choice.price + " credits, not " + request.expectedPrice + ". Read the dialogue again.";
            return false;
        }

        private static DialogueChoiceRow[] GetVisibleChoices(List<DialogChoiceBubble> bubbles, Dialogue line, PlayerStore store)
        {
            var rows = new List<DialogueChoiceRow>();
            for (int i = 0; i < line.choices.Count && i < bubbles.Count; i++)
            {
                var bubble = bubbles[i];
                if (bubble == null || !bubble.gameObject.activeInHierarchy) continue;
                var choice = line.choices[i];
                string action = choice.Item1 == null ? "" : choice.Item1.name;
                string label = bubble.TMP != null ? bubble.TMP.text : "";
                CreditQuote quote = CreditQuote.ForPath(choice.Item3, choice.Item2, store, action);
                rows.Add(new DialogueChoiceRow
                {
                    choiceId = i + 1,
                    label = string.IsNullOrWhiteSpace(label) ? action : label,
                    actionName = action,
                    enabled = bubble.IsInteractable() && line.IsChoiceEnabledAt(i),
                    price = quote.amount,
                    priceEffect = quote.effect
                });
            }
            return rows.ToArray();
        }

        private static bool IsLandlordAtCounter(BridgeReply reply, StoreClient customer)
        {
            return reply.dialogueChannel == "counter" && reply.shopState == "OPEN" && !ModHelper.IsOutsideStore() &&
                customer != null && customer.identifier == "landlord";
        }

        private static DialogueChoiceRow FindEnabledChoice(DialogueChoiceRow[] choices, string action)
        {
            return Array.Find(choices, choice => choice.enabled && choice.actionName == action);
        }
    }

    [Serializable]
    internal sealed class DialogueChoiceRow
    {
        public int choiceId;
        public string label;
        public string actionName;
        public bool enabled;
        /// <summary>Credits this response moves. Meaningful when <see cref="priceEffect"/> is pay or receive.</summary>
        public long price;
        /// <summary>Empty when the response does not move credits, otherwise pay, receive, or unknown.</summary>
        public string priceEffect;
    }

    /// <summary>
    /// Credit amount of a dialogue response. The method names are the compiler-generated names in
    /// the game build named by <see cref="VerifiedGameVersion"/>. Amounts follow the same calls those
    /// actions make (PlayerStore.ModCash, PayMoney, and the cash fields they write). Selecting a response commits its action and every
    /// start and end action along the line it leads to, up to the next choice, so an empty callback
    /// whose payment sits on a later line of that branch is quoted here too.
    /// </summary>
    internal struct CreditQuote
    {
        /// <summary>
        /// Application.version of the game build the compiler-generated names in <see cref="For"/> were
        /// last checked against: game 1.0.1 (Steam build 27316719), which reports "1.0.1.5". Game 1.0.0
        /// reported "0.46D". The numbers in those names usually change when the game is rebuilt, so a
        /// name can survive an update but belong to a different choice. On any other version every
        /// name-matched callback is quoted as unknown. The match is exact.
        /// </summary>
        internal const string VerifiedGameVersion = "1.0.1.5";

        /// <summary>The release name of <see cref="VerifiedGameVersion"/>, for warnings.</summary>
        internal const string VerifiedGameRelease = "1.0.1";

        private static string runningGameVersion;

        public long amount;
        public string effect;

        /// <summary>The running game's Application.version. It cannot change while the game runs.</summary>
        internal static string RunningGameVersion
        {
            get
            {
                if (runningGameVersion == null) runningGameVersion = Application.version ?? "";
                return runningGameVersion;
            }
        }

        /// <summary>True when the running game is the build the callback names were checked against.</summary>
        internal static bool NamesVerified
        {
            get { return RunningGameVersion == VerifiedGameVersion; }
        }

        internal static CreditQuote None()
        {
            return new CreditQuote { effect = "" };
        }

        internal static CreditQuote Pay(long credits)
        {
            return credits > 0 ? new CreditQuote { amount = credits, effect = "pay" } : None();
        }

        internal static CreditQuote Receive(long credits)
        {
            return credits > 0 ? new CreditQuote { amount = credits, effect = "receive" } : None();
        }

        internal static CreditQuote Unreadable()
        {
            return new CreditQuote { effect = "unknown" };
        }

        internal static CreditQuote ForPath(Action action, Dialogue next, PlayerStore store, string actionName)
        {
            // Refusing the rent calls OnRentNotPaid when the line is selected and builds the
            // following lines only then. Those lines do not charge the buyout price.
            if (actionName == "Don't pay the rent") return None();
            CreditQuote quote = For(action, store, actionName);
            var seen = new HashSet<Dialogue>();
            while (next != null && seen.Add(next))
            {
                if (next.startAction != null && !SameAction(next.startAction, action))
                    quote = Combine(quote, For(next.startAction, store, ""));
                if (next.endAction != null && !SameAction(next.endAction, action))
                    quote = Combine(quote, For(next.endAction, store, ""));
                if (next.choices != null && next.choices.Count > 0) break;
                next = next.nextDialogue;
            }
            return quote;
        }

        internal static CreditQuote For(Action action, PlayerStore store, string actionName)
        {
            if (actionName == "pay rent choice") return Pay(store.GetRentValue());
            if (actionName == "buyout choice") return Pay(store.GetStoreBuyPrice(false));
            if (action == null) return None();
            // The cases below match callbacks by method name, mostly compiler-generated. On an unchecked
            // game build a name may now belong to a different choice, so none of them is trusted there.
            // Each 1.0.1 name was checked by the game members its body calls: a choice's own callback
            // often builds the lines that follow and puts the payment on one of them, so both are listed.
            if (!NamesVerified) return Unreadable();
            object target = action.Target;
            switch (action.Method.Name)
            {
                case "<CreateLandlordClient>b__1": return Pay(store.GetRentValue()); // OnRentPaid
                case "<CreateLandlordClient>b__4": return Pay(store.GetStoreBuyPrice(false)); // BuyOutStore
                case "<CreateLoanShark2>b__2": // yes: builds the line that takes the mortgage
                case "<CreateLoanShark2>b__78_6": return Pay(store.GetMortgageDownPayment()); // TakeMortgage
                // Decline, come back later, and the client leaving move no credits (checked by the members they call).
                case "<CreateLoanShark2>b__1":
                case "<CreateLoanShark2>b__4":
                case "<CreateLoanShark2>b__5":
                case "<CreateLoanShark2>b__78_0":
                case "<CreateLoanShark2>b__78_7":
                case "<CreateLoanShark2>b__78_8":
                case "<CreateLoanShark2>b__78_9": return None();
                case "<CreateLoanSharkCollect>b__5": // pay this week: builds the payment line
                case "<CreateLoanSharkCollect>b__79_11": // PayWeeklyMortgage, last week
                case "<CreateLoanSharkCollect>b__79_12": return Pay(store.mortgageWeeklyPayment); // PayWeeklyMortgage
                case "<CreateLoanSharkCollect>b__7": // pay it all off: builds the payoff line
                case "<CreateLoanSharkCollect>b__79_14": return Pay(store.GetMortgagePayoffAmount()); // PayOffMortgage
                case "<CreateBusinessPermit>b__8": return Pay(PlayerStore.GetBusinessPermitPrice());
                case "<GraftFineDialogue>b__5_0": return store.secData == null ? Unreadable() : Pay(store.secData.GetFineValue());
                case "<GraftFineDialogue>b__5_1": return GraftRefusal(store);
                case "<CreateBlackmailer>b__45_0": return Pay(StoreClientListSpec.GetBlackmailCost());
                case "<CreateStoryAppraisalBoard>b__29_0":
                case "<CreateStoryAppraisalBoard2>b__30_0": return Pay(store.GetAppraisalJoinCost());
                case "<CreatePromotionOffer>b__0":
                    return Flag(target, "promoted") ? None() : PayOrUnreadable(target, "cost");
                case "<SecurityDialogInspectionFine>b__0":
                case "<SecurityDialogInspectionFine>b__2": return PayOrUnreadable(target, "fine");
                case "<SecurityDialogInspectionLastLine>b__4": return PayOrUnreadable(target, "bribeAmount");
                // The rest of the inspection dialogue moves no credits: b__0 builds the bribe offer, b__3 starts the
                // inspection (a fine comes later as its own priced dialogue), and the b__22_ lambdas are empty.
                case "<SecurityDialogInspectionLastLine>b__0":
                case "<SecurityDialogInspectionLastLine>b__3":
                case "<SecurityDialogInspectionLastLine>b__22_1":
                case "<SecurityDialogInspectionLastLine>b__22_2":
                case "<SecurityDialogInspectionLastLine>b__22_5": return None();
                case "<CreateRevealDialogue>b__3": return PayOrUnreadable(target, "remaining");
                case "<CreateChemicalFeedbackClient>b__0": return PayOrUnreadable(target, "refundAmount");
                case "<CreateEleanorBailOfficer>b__2":
                    return store.storeClientData != null && store.storeClientData.eleanorBailChoice != 0 ? None() : Pay(500);
                case "<Eleanor4>b__0":
                    return Flag(target, "isCreditsGiven") ? None() : Pay(50);
                case "<Eleanor8>b__61_2": return Receive(300);
                case "<CreateLouDemandCollect>b__4": return LouDemandCash(store);
                case "<CreateGeorgioAssistance>b__0":
                case "<CreateGeorgioAssistance>b__4": return PayOrUnreadable(target, "price");
                case "<CreateGeorgioLetter>b__1":
                case "<CreateGeorgioLetter>b__6": return PayOrUnreadable(target, "price");
                case "<CreateGeorgioLoan>b__2":
                case "<CreateGeorgioLoan>b__5": return PayOrUnreadable(target, "value25");
                case "<CreateGeorgioLoan>b__3":
                case "<CreateGeorgioLoan>b__7": return PayOrUnreadable(target, "value50");
                case "<CreateGeorgioLoanPayback>b__12_0": return Receive(store.loanOfferedToGeorgio * 4L);
                case "<CreateRadioactiveWasteCustomer>b__24_1": return NuclearWaste(store, 1);
                case "<CreateRadioactiveWasteCustomer>b__24_2": return NuclearWaste(store, 3);
                case "<CreateRadioactiveWasteCustomer>b__24_3": return NuclearWaste(store, 5);
                case "PayReward": return Receive(750);
                case "<CreateOperativeIntro>b__1": return Receive(750);
                case "<OnCustomerReported>b__0": return ReportReward(target);
                case "<OnCustomerReported>b__1": return store.playerCash >= 100 ? Pay(50) : None();
                case "<BuildNextWeekChain>g__PayOut|0": return Receive(CartelStipend());
                default: return Unreadable();
            }
        }

        private static bool SameAction(Action left, Action right)
        {
            return left != null && right != null && left.Method == right.Method && Equals(left.Target, right.Target);
        }

        private static CreditQuote Combine(CreditQuote left, CreditQuote right)
        {
            if (left.effect == "unknown" || right.effect == "unknown") return Unreadable();
            if (left.effect == "") return right;
            if (right.effect == "") return left;
            if (left.effect != right.effect) return Unreadable();
            return left.effect == "pay" ? Pay(left.amount + right.amount) : Receive(left.amount + right.amount);
        }

        /// <summary>
        /// The refuse line pays the fine only when the player can afford it. Otherwise it is an arrest.
        /// </summary>
        private static CreditQuote GraftRefusal(PlayerStore store)
        {
            if (store.secData == null) return Unreadable();
            int fine = store.secData.GetFineValue();
            return store.playerCash >= fine ? Pay(fine) : None();
        }

        /// <summary>
        /// TakeNuclearWaste pays 100 credits for each item it places on the front counter, and it
        /// clears not-owned items first. The quote is that count. A footprint other than one cell,
        /// or a counter whose placement rules this cannot read, is refused.
        /// </summary>
        private static CreditQuote NuclearWaste(PlayerStore store, int requested)
        {
            int placed = WasteThatFits(store, requested);
            return placed < 0 ? Unreadable() : Receive(100L * placed);
        }

        private static int WasteThatFits(PlayerStore store, int requested)
        {
            var entry = EmporiumEntry.Instance;
            var grid = entry == null ? null : entry.frontInvinvElement;
            object shape = ItemShape(grid, "inventoryShape");
            int width, height;
            if (grid == null || shape == null || requested <= 0 || !ShapeSize(shape, out width, out height)) return -1;
            if (!GameReflect.Has(shape, "Get") || !GameReflect.Has(shape, "Intersects")) return -1;
            if (grid.slotSearchPassthroughForItemFunc != null) return -1;

            var items = grid.childItems;
            GameItem sample = null;
            int stackRoom = 0;
            bool otherStack = false;
            if (items != null)
            {
                foreach (var item in items)
                {
                    if (item == null || item.identifier != "nuclear_waste")
                    {
                        if (item != null && GeneralHelper.IsItemOwned(item) && item.MaxNumAdd() > 0) otherStack = true;
                        continue;
                    }
                    if (sample == null) sample = item;
                    if (!GeneralHelper.IsItemOwned(item)) continue;
                    int extra = item.MaxNumAdd();
                    if (extra < 0 || extra == int.MaxValue) return -1;
                    stackRoom += extra;
                }
            }
            if (sample != null && WasteContrabandBlocked(store, sample)) return 0;

            int free = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (CellBlocked(shape, x, y)) continue;
                    if (!CellOccupied(items, x, y)) free++;
                }
            }
            if (sample == null) return free == 0 && stackRoom == 0 && !otherStack ? 0 : -1;
            object itemShape = ItemShape(sample, "modifiedShape");
            int footprint = 0;
            if (itemShape != null)
            {
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        if (!CellBlocked(shape, x, y) && CellIntersects(itemShape, x, y)) footprint++;
            }
            if (footprint != 1) return -1;
            int room = free + stackRoom;
            return room < 0 ? -1 : Math.Min(requested, room);
        }

        private static object ItemShape(object owner, string propertyName)
        {
            object shape;
            return GameReflect.TryGet(owner, propertyName, out shape) ? shape : null;
        }

        /// <summary>
        /// GridShape has method bodies, so this compiler cannot name the interface. ModReflect calls
        /// the cell members by name. Get returns a byte: nonzero means the cell is filled.
        /// </summary>
        private static bool ShapeSize(object shape, out int width, out int height)
        {
            width = 0;
            height = 0;
            int wide, high;
            if (!GridInt(shape, "width", out wide) || !GridInt(shape, "height", out high)) return false;
            if (wide <= 0 || high <= 0 || wide > 64 || high > 64) return false;
            width = wide;
            height = high;
            return true;
        }

        private static bool GridInt(object shape, string propertyName, out int value)
        {
            value = 0;
            object raw;
            if (!GameReflect.TryGet(shape, propertyName, out raw) || raw == null || !IsIntegral(raw)) return false;
            value = Convert.ToInt32(raw);
            return true;
        }

        private static bool CellBlocked(object shape, int x, int y)
        {
            object raw;
            if (!GameReflect.TryCall(shape, "Get", out raw, x, y)) return false;
            return raw != null && IsIntegral(raw) && Convert.ToInt32(raw) != 0;
        }

        private static bool CellIntersects(object shape, int x, int y)
        {
            object raw;
            if (!GameReflect.TryCall(shape, "Intersects", out raw, x, y)) return false;
            return raw is bool && (bool)raw;
        }

        private static bool CellOccupied(List<GameItem> items, int x, int y)
        {
            if (items == null) return false;
            foreach (var item in items)
            {
                object itemShape = item == null || !GeneralHelper.IsItemOwned(item) ? null : ItemShape(item, "modifiedShape");
                if (itemShape != null && CellIntersects(itemShape, x, y)) return true;
            }
            return false;
        }

        private static bool WasteContrabandBlocked(PlayerStore store, GameItem sample)
        {
            if (!ContrabandHelper.IsContraband(sample)) return false;
            var client = store.currentClientInstance;
            var blueprint = client == null ? null : client.GetClientBlueprint();
            if (blueprint == null) return false;
            if (blueprint.clientFaction == "FACTION_LOWER_LEVEL" && StoreReputation.IsPerkUnlocked("LLDISTRUSTED")) return true;
            return blueprint.clientFaction == "FACTION_BLACK_MARKET" && StoreReputation.IsPerkUnlocked("BM_DISTRUSTED");
        }

        private static CreditQuote PayOrUnreadable(object target, string fieldName)
        {
            int amount;
            return TryInt(target, fieldName, out amount) ? Pay(amount) : Unreadable();
        }

        private static CreditQuote LouDemandCash(PlayerStore store)
        {
            if (store.storeClientData == null) return Unreadable();
            int remaining = StoreClientData.GetLouDemandRemaining();
            int pay = Math.Min(Math.Max(remaining, 0), store.playerCash);
            if (pay > 0 && store.storeClientData.louDemandGiven + pay >= StoreClientData.GetLouDemandMinimum()) return Pay(pay);
            return None();
        }

        private static CreditQuote ReportReward(object target)
        {
            StoreClient client = ClientField(target, "storeClient");
            if (client == null) return Unreadable();
            int reward = client.reportReward;
            reward = StartingPerkContent.HandleReportRewardModelCitizen(reward);
            reward = StartingPerkContent.HandleReportRewardConvict(reward);
            return Receive(reward);
        }

        private static int CartelStipend()
        {
            int amount = 150;
            if (StoreReputation.IsPerkUnlocked("CARTEL_INCREASED_STIPEND")) amount += StoreReputation.GetCartelReputation() * 4;
            return amount;
        }

        private static bool Flag(object target, string fieldName)
        {
            int value;
            return TryInt(target, fieldName, out value) && value != 0;
        }

        private static bool TryInt(object target, string fieldName, out int value)
        {
            value = 0;
            object raw;
            if (!GameReflect.TryGet(target, fieldName, out raw) || raw == null || !IsIntegral(raw)) return false;
            value = Convert.ToInt32(raw);
            return true;
        }

        private static bool IsIntegral(object raw)
        {
            return raw is int || raw is long || raw is short || raw is byte || raw is bool;
        }

        private static StoreClient ClientField(object target, string fieldName)
        {
            object raw;
            return GameReflect.TryGet(target, fieldName, out raw) ? raw as StoreClient : null;
        }
    }
}
