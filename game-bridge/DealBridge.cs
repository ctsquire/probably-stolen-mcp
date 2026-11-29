using System;
using System.Collections.Generic;
using System.Reflection;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// Negotiation-panel deals beyond a plain buy or sell: the Bargain window (discount, markup,
    /// blackmail, threaten Aug), wholesale offers, barter offers, and information dealers. Every
    /// action calls the same game method as the matching button and applies the same gates.
    /// </summary>
    internal static class DealBridge
    {
        private static readonly int[] PricePercents = { 10, 25, 50, 75 };
        private const int CoercionPercent = 20;

        private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>What the current barterToken was issued for: the customer, the offer set, and both counters.</summary>
        private static readonly List<object> barterSignature = new List<object>();
        private static string barterToken = "";

        internal static void Reset()
        {
            barterSignature.Clear();
            barterToken = "";
        }

        internal static void FillStatus(BridgeReply reply, PlayerStore store, StoreClient customer, bool counterReady)
        {
            // The reply is refilled after an action, so clear everything first.
            reply.bargainOptions = new BargainRow[0];
            reply.bargainAvailable = false;
            reply.bargainBlockReason = "";
            reply.wholesaleAvailable = false;
            reply.wholesalePrice = 0;
            reply.wholesaleDiscount = 0;
            reply.canAcceptWholesale = false;
            reply.barterActive = false;
            reply.barterToken = "";
            reply.barterText = "";
            reply.barterWants = "";
            reply.barterItemPlacedResponse = "";
            reply.barterItems = "";
            reply.barterSet = 0;
            reply.barterSetCount = 0;
            reply.barterAcceptable = false;
            reply.canCycleBarter = false;
            reply.canAcceptBarter = false;
            reply.infoDealerActive = false;
            reply.infoPrice = 0;
            reply.canBuyInformation = false;
            reply.customerWants = "";
            reply.customerRefuses = "";
            reply.customerRestrictions = "";
            reply.customerAttractedBy = "";
            if (customer == null) return;

            FillInterests(reply, customer);
            FillBargain(reply, store, customer, counterReady);
            FillWholesale(reply, store, customer, counterReady);
            FillBarter(reply, customer, counterReady);
            if (customer.clientIntent == StoreClient.ClientIntent.INFORMATION_DEALER && !customer.isBusinessComplete)
            {
                reply.infoDealerActive = true;
                reply.infoPrice = customer.serviceCost;
                reply.canBuyInformation = counterReady && customer.isIntroduced && store.CanPay(customer.serviceCost) &&
                    !NegociationUIManager.IsTradeLocked() && NegociationUIManager.Instance != null;
            }
        }

        // ---- What the customer wants (the panel's Interests and Restrictions rows) ----------

        private static void FillInterests(BridgeReply reply, StoreClient customer)
        {
            if (customer.IsClientBuying())
            {
                reply.customerWants = TypeList(customer.clientBuyingTagList, true);
                reply.customerRefuses = TypeList(customer.clientBlackTagList, false);
            }
            var notes = new List<string>();
            if (customer.isRequireVariety) notes.Add(LocHelper.GetLocalizedUI("ui_nego_tag_variety") + " (" + LocHelper.GetLocalizedUI("ui_nego_no_variety") + ")");
            if (customer.noAcceptingContraband) notes.Add(LocHelper.GetLocalizedUI("ui_nego_tag_no_contraband"));
            if (customer.isSecurity) notes.Add(LocHelper.GetLocalizedUI("ui_nego_tag_security"));
            reply.customerRestrictions = string.Join("; ", notes.ToArray());
            if (!string.IsNullOrEmpty(customer.attractedItemId))
                reply.customerAttractedBy = GeneralHelper.GetDisplayNameFromID(customer.attractedItemId) ?? customer.attractedItemId;
            else if (!string.IsNullOrEmpty(customer.attractedType))
                reply.customerAttractedBy = TypeHelper.GetTypeDisplayName(customer.attractedType) ?? customer.attractedType;
        }

        /// <summary>Display names of the item types in a tag list, filtered the way the negotiation panel does.</summary>
        private static string TypeList(List<string> tags, bool buying)
        {
            if (tags == null) return "";
            var names = new List<string>();
            foreach (string tag in tags)
            {
                if (tag == null || !TypeHelper.ALL_TYPES_LIST.Contains(tag)) continue;
                string type = buying && tag == "ALL_TYPE_EXCEPT_CONTRABAND" ? "ALL_TYPE" : tag;
                names.Add(TypeHelper.GetTypeDisplayName(type));
            }
            return string.Join(", ", names.ToArray());
        }

        // ---- Bargain window -------------------------------------------------------------

        private static string BargainBlocker(PlayerStore store, StoreClient customer, bool counterReady)
        {
            var bargain = BargainUIManager.Instance;
            if (bargain == null) return "The bargain window is unavailable.";
            if (!store.isBargainIntroduced) return "The game has not introduced bargaining yet.";
            if (StartingPerk.IsAwfulNegotiator()) return "The Awful Negotiator perk prevents bargaining.";
            if (!customer.isBargainAvailable) return "This customer does not bargain.";
            if (customer.isBusinessComplete) return "The deal with this customer is already done.";
            if (!counterReady || (MapUIManager.Instance != null && MapUIManager.Instance.isOutside)) return "The counter is busy.";
            var dialog = DialogUIManager.Instance;
            if (dialog != null && dialog.GetCurrentDialog() != null) return "Finish the current dialogue first.";
            if ((StoreClientMono.Instance != null && StoreClientMono.Instance.IsMoving()) ||
                (StoreUIManager.Instance != null && StoreUIManager.Instance.isAboutToStartMainDialog))
                return "Wait for the customer to settle at the counter.";
            if (NegociationUIManager.IsTradeLocked()) return "Trading is locked right now.";
            return "";
        }

        /// <summary>The bargain types the game's window shows for this customer, in the window's order.</summary>
        private static List<BargainType> ShownTypes(PlayerStore store, StoreClient customer)
        {
            var types = new List<BargainType>();
            if (customer.IsClientBuying()) { types.Add(BargainType.Discount); types.Add(BargainType.Markup); }
            if (customer.IsClientSelling()) { types.Add(BargainType.BuyingMarkup); types.Add(BargainType.BuyingDiscount); }
            types.Add(BargainType.Blackmail);
            if (store.isAugIntroduced) types.Add(BargainType.Threaten);
            return types;
        }

        private static void FillBargain(BridgeReply reply, PlayerStore store, StoreClient customer, bool counterReady)
        {
            string blocker = BargainBlocker(store, customer, counterReady);
            reply.bargainBlockReason = blocker;
            reply.bargainAvailable = blocker.Length == 0;
            var bargain = BargainUIManager.Instance;
            if (bargain == null || !store.isBargainIntroduced || !customer.isBargainAvailable || StartingPerk.IsAwfulNegotiator()) return;

            var rows = new List<BargainRow>();
            foreach (var type in ShownTypes(store, customer))
            {
                int[] percents = IsCoercion(type) ? new[] { CoercionPercent } : PricePercents;
                var row = new BargainRow
                {
                    type = TypeName(type),
                    percents = percents,
                    successChance = new int[percents.Length],
                    leaveChance = new int[percents.Length],
                    canOffer = reply.bargainAvailable && CanOffer(bargain, type),
                    offered = Offered(bargain, type),
                };
                for (int i = 0; i < percents.Length; i++)
                {
                    row.successChance[i] = bargain.GetBargainSuccessChance(type, percents[i]);
                    row.leaveChance[i] = bargain.GetBargainLeaveChance(type, percents[i]);
                }
                rows.Add(row);
            }
            reply.bargainOptions = rows.ToArray();
        }

        internal static bool Bargain(BridgeRequest request, BridgeReply reply, PlayerStore store, string customerToken)
        {
            var customer = Customer(store);
            if (!reply.hasCustomer || customer == null || request.customerToken != customerToken)
            { reply.message = "That customer is no longer at the counter. Read the live shop again."; return false; }
            BargainType type;
            if (!TryParseType(request.bargainType, out type))
            { reply.message = "Unknown bargain type."; return false; }
            int percent = IsCoercion(type) ? CoercionPercent : request.bargainPercent;
            if (!IsCoercion(type) && Array.IndexOf(PricePercents, percent) < 0)
            { reply.message = "Choose a percentage of 10, 25, 50, or 75."; return false; }
            if (!reply.bargainAvailable)
            { reply.message = reply.bargainBlockReason; return false; }
            var bargain = BargainUIManager.Instance;
            if (!ShownTypes(store, customer).Contains(type) || !CanOffer(bargain, type))
            { reply.message = "The game does not offer that bargain for this customer right now."; return false; }

            int success = bargain.GetBargainSuccessChance(type, percent);
            int leave = bargain.GetBargainLeaveChance(type, percent);
            var item = store.currentNegociatedItem;
            long before = item == null ? 0 : item.GetNegociatedValue();
            switch (type)
            {
                case BargainType.Discount: bargain.OfferDiscount(percent); break;
                case BargainType.Markup: bargain.OfferMarkup(percent); break;
                case BargainType.BuyingMarkup: bargain.OfferBuyingMarkup(percent); break;
                case BargainType.BuyingDiscount: bargain.DemandBuyingDiscount(percent); break;
                case BargainType.Blackmail: bargain.Blackmail(); break;
                case BargainType.Threaten: bargain.ThreatenAug(); break;
            }
            bargain.RefreshUI();
            if (NegociationUIManager.Instance != null) NegociationUIManager.Instance.RefreshUI();

            bool walkedOut = customer.clientIntent == StoreClient.ClientIntent.DIALOGUE;
            bool accepted = !walkedOut && Accepted(bargain, type);
            reply.bargainOutcome = walkedOut ? "walked_out" : accepted ? "accepted" : "refused";
            long after = item == null ? 0 : item.GetNegociatedValue();
            reply.message = "Tried " + TypeName(type) + (IsCoercion(type) ? "" : " " + percent + "%") +
                " (" + success + "% to accept, " + leave + "% to walk out): the customer " +
                (walkedOut ? "is walking out" : accepted ? "accepted" : "refused") + "." +
                (item != null && after != before ? " The negotiated price went from " + before + " to " + after + "." : "") +
                " Advance the customer's reply with dialogue_action.";
            return true;
        }

        private static bool IsCoercion(BargainType type)
        {
            return type == BargainType.Blackmail || type == BargainType.Threaten;
        }

        private static string TypeName(BargainType type)
        {
            switch (type)
            {
                case BargainType.Discount: return "discount";
                case BargainType.Markup: return "markup";
                case BargainType.BuyingMarkup: return "buying_markup";
                case BargainType.BuyingDiscount: return "buying_discount";
                case BargainType.Blackmail: return "blackmail";
                default: return "threaten";
            }
        }

        private static bool TryParseType(string name, out BargainType type)
        {
            foreach (BargainType candidate in Enum.GetValues(typeof(BargainType)))
            {
                if (TypeName(candidate) == name) { type = candidate; return true; }
            }
            type = BargainType.Discount;
            return false;
        }

        private static bool CanOffer(BargainUIManager bargain, BargainType type)
        {
            switch (type)
            {
                case BargainType.Discount: return bargain.CanOfferDiscount();
                case BargainType.Markup: return bargain.CanOfferMarkup();
                case BargainType.BuyingMarkup: return bargain.CanOfferBuyingMarkup();
                case BargainType.BuyingDiscount: return bargain.CanDemandBuyingDiscount();
                case BargainType.Blackmail: return bargain.CanBlackmail();
                default: return bargain.CanThreatenAug();
            }
        }

        private static bool Offered(BargainUIManager bargain, BargainType type)
        {
            switch (type)
            {
                case BargainType.Discount: return bargain.DiscountOffered;
                case BargainType.Markup: return bargain.MarkupOffered;
                case BargainType.BuyingMarkup: return bargain.BuyingMarkupOffered;
                case BargainType.BuyingDiscount: return bargain.BuyingDiscountOffered;
                case BargainType.Blackmail: return bargain.BlackmailOffered;
                default: return bargain.ThreatenOffered;
            }
        }

        /// <summary>Whether the last bargain of this type took effect. Discounts and buying markups always do.</summary>
        private static bool Accepted(BargainUIManager bargain, BargainType type)
        {
            FieldInfo info;
            switch (type)
            {
                case BargainType.Markup:
                    info = typeof(BargainUIManager).GetField("markupApplied", Private);
                    break;
                case BargainType.BuyingDiscount:
                    info = typeof(BargainUIManager).GetField("buyingDiscountApplied", Private);
                    break;
                case BargainType.Blackmail:
                    info = typeof(BargainUIManager).GetField("blackmailApplied", Private);
                    break;
                case BargainType.Threaten:
                    info = typeof(BargainUIManager).GetField("threatenApplied", Private);
                    break;
                default: return true;
            }
            return info != null && (bool)info.GetValue(bargain);
        }

        // ---- Wholesale -------------------------------------------------------------------

        private static void FillWholesale(BridgeReply reply, PlayerStore store, StoreClient customer, bool counterReady)
        {
            var entry = EmporiumEntry.Instance;
            if (entry == null || !customer.isOfferWholesale || !customer.IsClientSelling() ||
                customer.isBusinessComplete || entry.GetAllNonOwendItemCount() == 0) return;
            reply.wholesaleAvailable = true;
            reply.wholesalePrice = store.GetWholesalePrice();
            reply.wholesaleDiscount = Math.Abs(customer.wholesaleDiscount);
            reply.canAcceptWholesale = counterReady && store.playerCash >= reply.wholesalePrice &&
                !NegociationUIManager.IsTradeLocked() && NegociationUIManager.Instance != null;
        }

        internal static bool AcceptWholesale(BridgeRequest request, BridgeReply reply, PlayerStore store, string customerToken)
        {
            if (!reply.hasCustomer || request.customerToken != customerToken)
            { reply.message = "That customer is no longer at the counter. Read the live shop again."; return false; }
            if (!reply.wholesaleAvailable) { reply.message = "This customer is not offering a wholesale deal."; return false; }
            if (!reply.canAcceptWholesale)
            {
                reply.message = store.playerCash < reply.wholesalePrice
                    ? "The wholesale deal costs " + reply.wholesalePrice + ", more than your cash."
                    : "The counter is busy. Read the live shop again.";
                return false;
            }
            if (request.expectedPrice != reply.wholesalePrice) { reply.message = "The wholesale price changed. Read the live shop again."; return false; }
            int cash = store.playerCash;
            NegociationUIManager.Instance.OnWholesaleClick();
            reply.message = "Bought the customer's whole offer wholesale for " + (cash - store.playerCash) + " credits.";
            return true;
        }

        // ---- Barter and information dealers --------------------------------------------------

        private static bool MainDialogPlaying()
        {
            var dialog = DialogUIManager.Instance == null ? null : DialogUIManager.Instance.GetCurrentDialog();
            return dialog != null && dialog.isMainDialog;
        }

        private static void ReadBarterAssessment(BridgeReply reply, BarterOffer offer)
        {
            try
            {
                reply.barterAcceptable = offer.IsBarterAcceptable();
                reply.barterItemPlacedResponse = offer.GetItemPlacedResponse();
            }
            catch (NullReferenceException) { /* The offer can be initializing during the greeting. */ }
        }

        private static void FillBarter(BridgeReply reply, StoreClient customer, bool counterReady)
        {
            var offer = customer.barterOffer;
            if (customer.clientIntent != StoreClient.ClientIntent.BARTER || offer == null || customer.isBusinessComplete) return;
            bool ready = counterReady && customer.isIntroduced && !MainDialogPlaying() && !NegociationUIManager.IsTradeLocked() &&
                NegociationUIManager.Instance != null;
            reply.barterActive = true;
            reply.barterToken = BarterToken(reply.customerToken, offer);
            reply.barterText = offer.barterTextBody ?? "";
            reply.barterSet = offer.UseOfferSets() ? offer.currentSetIndex + 1 : 0;
            reply.barterSetCount = offer.OfferSetCount();
            ReadBarterAssessment(reply, offer);
            reply.canCycleBarter = ready && offer.OfferSetCount() > 1;
            reply.canAcceptBarter = ready && reply.barterAcceptable;

            var wants = new List<string>();
            if (offer.conditions != null)
                foreach (var condition in offer.conditions)
                    if (condition != null && !string.IsNullOrEmpty(condition.requiredDisplay)) wants.Add(condition.requiredDisplay);
            reply.barterWants = string.Join("; ", wants.ToArray());

            var items = new List<string>();
            var entry = EmporiumEntry.Instance;
            if (entry != null)
                foreach (var item in entry.GetAllNonOwnedItem())
                    if (item != null) items.Add(item.GetDisplayName(true) + (item.unitCount > 1 ? " x" + item.unitCount : ""));
            reply.barterItems = string.Join("; ", items.ToArray());
        }

        /// <summary>
        /// A token for exactly what accepting would trade: this customer, the offer set on show, the
        /// customer's items, and every item on the Back counter. It changes when any of them does.
        /// </summary>
        private static string BarterToken(string customerToken, BarterOffer offer)
        {
            var parts = new List<object> { customerToken, offer, offer.UseOfferSets() ? offer.currentSetIndex : -1 };
            var entry = EmporiumEntry.Instance;
            if (entry != null)
            {
                foreach (var item in entry.GetAllNonOwnedItem())
                    if (item != null) { parts.Add(item); parts.Add(item.unitCount); }
                parts.Add("back counter");
                foreach (var item in entry.GetBackInvItems())
                    if (item != null) { parts.Add(item); parts.Add(item.unitCount); }
            }
            bool same = barterToken.Length > 0 && parts.Count == barterSignature.Count;
            for (int i = 0; same && i < parts.Count; i++) same = Equals(parts[i], barterSignature[i]);
            if (!same)
            {
                barterSignature.Clear();
                barterSignature.AddRange(parts);
                barterToken = Guid.NewGuid().ToString("N");
            }
            return barterToken;
        }

        internal static bool BarterAction(BridgeRequest request, BridgeReply reply, string customerToken)
        {
            if (!reply.hasCustomer || request.customerToken != customerToken)
            { reply.message = "That customer is no longer at the counter. Read the live shop again."; return false; }
            if (!reply.barterActive) { reply.message = "The current customer is not bartering."; return false; }
            var ui = NegociationUIManager.Instance;
            switch (request.command)
            {
                case "next_barter_set":
                case "previous_barter_set":
                    if (!reply.canCycleBarter) { reply.message = "This customer has no other offer to show right now."; return false; }
                    if (request.command == "next_barter_set") ui.OnRightArrowButtonClick(); else ui.OnLeftArrowButtonClick();
                    reply.message = "Showing the customer's other offer. Read the live shop for its items.";
                    return true;
                default:
                    if (request.barterToken != reply.barterToken)
                    { reply.message = "The barter offer or the items on the counters changed. Read the live shop again."; return false; }
                    if (!reply.canAcceptBarter)
                    {
                        reply.message = reply.barterAcceptable
                            ? "Wait for the customer to finish talking, then try again."
                            : "Check barterText and barterItemPlacedResponse, then place the requested items on the Back counter.";
                        return false;
                    }
                    ui.OnOfferAcceptClick();
                    reply.message = "Accepted the barter. Read the live shop and inventory for the result.";
                    return true;
            }
        }

        internal static bool BuyInformation(BridgeRequest request, BridgeReply reply, string customerToken)
        {
            if (!reply.hasCustomer || request.customerToken != customerToken)
            { reply.message = "That customer is no longer at the counter. Read the live shop again."; return false; }
            if (!reply.infoDealerActive) { reply.message = "The current customer is not selling information."; return false; }
            if (!reply.canBuyInformation) { reply.message = "You cannot buy the information right now (price, cash, or an unfinished greeting)."; return false; }
            if (request.expectedPrice != reply.infoPrice) { reply.message = "The price changed. Read the live shop again."; return false; }
            NegociationUIManager.Instance.OnOfferAcceptClick();
            reply.message = "Paid " + reply.infoPrice + " credits for the information. Advance the dialogue to hear it.";
            return true;
        }

        private static StoreClient Customer(PlayerStore store)
        {
            return store.currentClientInstance == null ? null : store.currentClientInstance.GetClientBlueprint();
        }
    }

    [Serializable]
    internal sealed class BargainRow
    {
        public string type;
        public int[] percents;
        public int[] successChance;
        public int[] leaveChance;
        public bool canOffer;
        public bool offered;
    }
}
