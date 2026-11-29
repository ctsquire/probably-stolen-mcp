using System.Collections.Generic;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// Multi-item trades through the negotiation panel's Sell All and Buy All buttons, plus the
    /// customer's remaining budget and the game's reason for refusing an item on the scale.
    /// </summary>
    internal static class TradeBridge
    {
        internal static void FillStatus(BridgeReply reply, PlayerStore store, StoreClient customer, bool counterReady)
        {
            reply.customerBudget = -1;
            reply.notBuyingReason = "";
            reply.sellAllValue = 0;
            reply.canSellAll = false;
            reply.buyAllValue = 0;
            reply.canBuyAll = false;
            reply.buyAllBlockReason = "";
            var ui = NegociationUIManager.Instance;
            if (customer == null || ui == null) return;
            if (customer.useClientBudget) reply.customerBudget = customer.GetBudget();

            if (customer.IsClientBuying())
            {
                reply.sellAllValue = ui.GetMultiSellValue();
                reply.canSellAll = counterReady && !customer.isBusinessComplete && reply.sellAllValue > 0 &&
                    ui.IsClientHaveEnoughToBuy() && !NegociationUIManager.IsTradeLocked();
                var item = store.currentNegociatedItem;
                if (item != null && GeneralHelper.IsItemOwned(item)) reply.notBuyingReason = ui.GetNotBuyingReason(item) ?? "";
            }
            else if (customer.IsClientSelling())
            {
                int count;
                reply.buyAllValue = BuyAllTotal(out count);
                reply.buyAllBlockReason = BuyAllBlocker(store, customer, counterReady, reply.buyAllValue, count);
                reply.canBuyAll = reply.buyAllBlockReason.Length == 0;
            }
        }

        /// <summary>
        /// The seller's items that Buy All would take: those already on the scale and those on the
        /// front counter that can be moved there.
        /// </summary>
        private static List<GameItem> BuyAllItems()
        {
            var items = new List<GameItem>();
            var entry = EmporiumEntry.Instance;
            if (entry == null || entry.backInvinvElement == null || entry.frontInvinvElement == null) return items;
            foreach (var item in entry.GetAllNonOwnedItem())
            {
                if (item == null || item.unitCount <= 0) continue;
                if (ReferenceEquals(item.parentInventory, entry.backInvinvElement) || item.MayRemove()) items.Add(item);
            }
            return items;
        }

        private static int BuyAllTotal(out int count)
        {
            var items = BuyAllItems();
            int total = 0;
            foreach (var item in items) total += (int)item.GetNegociatedValue();
            count = items.Count;
            return total;
        }

        private static string BuyAllBlocker(PlayerStore store, StoreClient customer, bool counterReady, int total, int count)
        {
            if (!counterReady) return "The counter is busy.";
            if (customer.isBusinessComplete || customer.isRegularSellDisable) return "This customer is not selling right now.";
            if (NegociationUIManager.IsTradeLocked() || store.lockAllFlag > 0 || store.lockAllInventoryFlag > 0)
                return "Trading is locked right now.";
            if (count == 0) return "The customer has nothing to sell.";
            if (customer.isMultiBuyDisabled && count > 1)
                return "This customer only sells one item at a time. Use select_customer_offer and complete_trade.";
            if (total > store.playerCash) return "Everything on offer costs " + total + ", more than your cash.";
            return "";
        }

        internal static bool SellAll(BridgeRequest request, BridgeReply reply, string customerToken)
        {
            if (!reply.hasCustomer || request.customerToken != customerToken)
            { reply.message = "That customer is no longer at the counter. Read the live shop again."; return false; }
            if (!reply.canSellAll)
            {
                reply.message = reply.sellAllValue > 0 && reply.customerBudget >= 0 && reply.sellAllValue > reply.customerBudget
                    ? "The items on the scale cost " + reply.sellAllValue + " but the customer only has " + reply.customerBudget + ". Take some off the scale."
                    : "Nothing on the scale is something this customer will buy.";
                return false;
            }
            if (request.expectedPrice != reply.sellAllValue)
            { reply.message = "The total changed. Read the live shop again."; return false; }
            NegociationUIManager.Instance.OnSellAllClick();
            reply.message = "Requested selling everything the customer wants from the scale.";
            return true;
        }

        /// <summary>
        /// Checks the whole purchase first (customer, price, cash, the one-item rule), and only then
        /// moves every offered item onto the scale and presses Buy All. A refusal changes nothing.
        /// </summary>
        internal static bool BuyAll(BridgeRequest request, BridgeReply reply, PlayerStore store, string customerToken)
        {
            var entry = EmporiumEntry.Instance;
            var ui = NegociationUIManager.Instance;
            var customer = store.currentClientInstance == null ? null : store.currentClientInstance.GetClientBlueprint();
            if (!reply.hasCustomer || request.customerToken != customerToken || customer == null || ui == null || entry == null)
            { reply.message = "That customer is no longer at the counter. Read the live shop again."; return false; }
            if (!customer.IsClientSelling()) { reply.message = "This customer is not selling."; return false; }
            reply.buyAllTotal = reply.buyAllValue;
            if (!reply.canBuyAll) { reply.message = reply.buyAllBlockReason; return false; }
            if (request.expectedPrice != reply.buyAllValue)
            { reply.message = "Everything on offer costs " + reply.buyAllValue + ", not " + request.expectedPrice + ". Read the live shop again."; return false; }

            var scale = entry.backInvinvElement;
            foreach (var item in BuyAllItems())
            {
                if (ReferenceEquals(item.parentInventory, scale)) continue;
                var slot = scale.TryFindOneValidInventorySlot(item);
                if (scale.IsInsertLocked() || slot == null || slot.targetItem != null || !ReferenceEquals(slot.inventory, scale) ||
                    slot.numTransfer < item.unitCount || slot.TryAcceptOnce(item.unitCount) != item.unitCount)
                {
                    reply.actionMayHaveRun = true;
                    reply.message = "The scale has no room for " + item.GetDisplayName(true) +
                        ". Some offered items may already be on the scale; read the live shop before trying again.";
                    return false;
                }
            }

            int total = 0, count = 0;
            foreach (var item in entry.GetBackInvItems())
                if (item != null && !GeneralHelper.IsItemOwned(item)) { total += (int)item.GetNegociatedValue(); count++; }
            reply.buyAllTotal = total;
            if (total != request.expectedPrice || total > store.playerCash)
            {
                reply.actionMayHaveRun = true;
                reply.message = "On the scale the offer costs " + total + " instead of " + request.expectedPrice +
                    ", so nothing was bought. The items are now on the scale; read the live shop again.";
                return false;
            }
            int before = store.playerCash;
            ui.OnBuyAllClick();
            reply.message = "Bought " + count + " item(s) for " + (before - store.playerCash) + " credits.";
            return true;
        }
    }
}
