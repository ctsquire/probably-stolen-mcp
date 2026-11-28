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
        /// Moves every item the customer is offering onto the scale, then presses Buy All if the
        /// total is within expectedPrice (the most the caller agreed to pay) and the player's cash.
        /// </summary>
        internal static bool BuyAll(BridgeRequest request, BridgeReply reply, PlayerStore store, string customerToken)
        {
            var entry = EmporiumEntry.Instance;
            var ui = NegociationUIManager.Instance;
            var customer = store.currentClientInstance == null ? null : store.currentClientInstance.GetClientBlueprint();
            if (!reply.hasCustomer || request.customerToken != customerToken || customer == null || ui == null || entry == null)
            { reply.message = "That customer is no longer at the counter. Read the live shop again."; return false; }
            if (!customer.IsClientSelling() || customer.isBusinessComplete || customer.isRegularSellDisable ||
                NegociationUIManager.IsTradeLocked() || store.lockAllFlag > 0 || store.lockAllInventoryFlag > 0)
            { reply.message = "This customer is not selling right now."; return false; }

            var scale = entry.backInvinvElement;
            var front = new List<GameItem>();
            foreach (var item in entry.frontInvinvElement.childItems)
                if (item != null && !GeneralHelper.IsItemOwned(item)) front.Add(item);
            foreach (var item in front)
            {
                if (!item.MayRemove()) continue;
                var slot = scale.TryFindOneValidInventorySlot(item);
                if (scale.IsInsertLocked() || slot == null || slot.targetItem != null || !ReferenceEquals(slot.inventory, scale) ||
                    slot.numTransfer < item.unitCount) continue;
                slot.TryAcceptOnce(item.unitCount);
            }

            int total = 0, count = 0;
            foreach (var item in entry.GetBackInvItems())
                if (item != null && !GeneralHelper.IsItemOwned(item)) { total += (int)item.GetNegociatedValue(); count++; }
            reply.buyAllTotal = total;
            if (count == 0) { reply.message = "The customer has nothing on the scale to buy."; return false; }
            if (customer.isMultiBuyDisabled && count > 1)
            { reply.message = "This customer only sells one item at a time. Use select_customer_offer and complete_trade."; return false; }
            if (total > request.expectedPrice)
            { reply.message = "Everything on the scale costs " + total + ", more than the " + request.expectedPrice + " you allowed."; return false; }
            if (total > store.playerCash)
            { reply.message = "Everything on the scale costs " + total + ", more than your cash."; return false; }
            int before = store.playerCash;
            ui.OnBuyAllClick();
            reply.message = "Bought " + count + " item(s) for " + (before - store.playerCash) + " credits.";
            return true;
        }
    }
}
