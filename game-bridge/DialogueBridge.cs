using System;
using System.Collections.Generic;
using System.Reflection;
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
            { reply.message = "That response moves credits, but the amount could not be read. Read the dialogue again."; return false; }
            if (choice.priceEffect != "pay" && choice.priceEffect != "receive") return true;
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
                CreditQuote quote = CreditQuote.For(choice.Item3, store, action);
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
    /// Credit amount of a dialogue response, from the game's choice action.
    /// The method names are the compiler-generated names in this game build. Amounts follow the
    /// same calls those actions make (PlayerStore.ModCash, PayMoney, and the cash fields they write).
    /// A choice that only schedules the payment as the next line's end action is quoted here too,
    /// because selecting it is what commits the credits.
    /// </summary>
    internal struct CreditQuote
    {
        public long amount;
        public string effect;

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

        internal static CreditQuote For(Action action, PlayerStore store, string actionName)
        {
            if (actionName == "pay rent choice") return Pay(store.GetRentValue());
            if (actionName == "buyout choice") return Pay(store.GetStoreBuyPrice(false));
            if (action == null) return None();
            object target = action.Target;
            switch (action.Method.Name)
            {
                case "<CreateLandlordClient>b__1": return Pay(store.GetRentValue());
                case "<CreateLandlordClient>b__3": return Pay(store.GetStoreBuyPrice(false));
                case "<CreateLoanShark2>b__70_6": return Pay(store.GetMortgageDownPayment());
                case "<CreateLoanSharkCollect>b__71_5":
                case "<CreateLoanSharkCollect>b__71_8": return Pay(store.mortgageWeeklyPayment);
                case "<CreateBusinessPermit>b__8": return Pay(PlayerStore.GetBusinessPermitPrice());
                case "<GraftFineDialogue>b__5_0":
                case "<GraftFineDialogue>b__5_1": return store.secData == null ? Unreadable() : Pay(store.secData.GetFineValue());
                case "<CreateBlackmailer>b__17_0": return Pay(StoreClientListSpec.GetBlackmailCost());
                case "<CreateStoryAppraisalBoard>b__29_0":
                case "<CreateStoryAppraisalBoard2>b__30_0": return Pay(store.GetAppraisalJoinCost());
                case "<CreatePromotionOffer>b__0":
                    return Flag(target, "promoted") ? None() : PayOrUnreadable(target, "cost");
                case "<SecurityDialogInspectionFine>b__0":
                case "<SecurityDialogInspectionFine>b__2": return PayOrUnreadable(target, "fine");
                case "<SecurityDialogInspectionLastLine>b__4": return PayOrUnreadable(target, "bribeAmount");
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
                case "<CreateRadioactiveWasteCustomer>b__24_1": return Receive(100);
                case "<CreateRadioactiveWasteCustomer>b__24_2": return Receive(300);
                case "<CreateRadioactiveWasteCustomer>b__24_3": return Receive(500);
                case "PayReward": return Receive(750);
                case "<OnCustomerReported>b__0": return ReportReward(target);
                case "<OnCustomerReported>b__1": return store.playerCash >= 100 ? Pay(50) : None();
                case "<BuildNextWeekChain>g__PayOut|0": return Receive(CartelStipend());
                default: return None();
            }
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
            if (target == null) return false;
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null) return false;
            object raw = field.GetValue(target);
            if (raw == null || !IsIntegral(raw)) return false;
            value = Convert.ToInt32(raw);
            return true;
        }

        private static bool IsIntegral(object raw)
        {
            return raw is int || raw is long || raw is short || raw is byte || raw is bool;
        }

        private static StoreClient ClientField(object target, string fieldName)
        {
            if (target == null) return null;
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return field == null ? null : field.GetValue(target) as StoreClient;
        }
    }
}
