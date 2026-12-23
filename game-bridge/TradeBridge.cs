using System;
using System.Collections.Generic;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// Multi-item trades through the negotiation panel's Sell All and Buy All buttons, plus the
    /// customer's remaining budget and the game's reason for refusing an item on the scale.
    /// </summary>
    internal sealed class TradeBridge
    {
        private Quote negotiated, bulkBuy, bulkSell, wholesale, gunOrder;

        internal void Reset() { negotiated = bulkBuy = bulkSell = wholesale = gunOrder = null; }

        internal void FillQuotes(BridgeReply reply, PlayerStore store)
        {
            var counter = EmporiumEntry.Instance;
            var item = store.currentNegociatedItem;
            reply.negotiatedTradeToken = UpdateQuote(ref negotiated, reply,
                reply.canBuy ? "buy" : "sell", (reply.canBuy || reply.canSell) && item != null ? new[] { item } : null);
            reply.buyAllTradeToken = UpdateQuote(ref bulkBuy, reply, "buy_all", reply.canBuyAll ? BuyAllItems() : null);
            reply.sellAllTradeToken = UpdateQuote(ref bulkSell, reply, "sell_all", reply.canSellAll ? counter.GetBackInvItems() : null);
            reply.wholesaleTradeToken = UpdateQuote(ref wholesale, reply, "wholesale",
                reply.canAcceptWholesale ? counter.GetAllNonOwnedItem() : null);
            // Delivering destroys the gun. The reward alone cannot tell two guns apart: an order paid in goods
            // always quotes 0. The stats are part of the quote because changing a mod keeps the same gun.
            var gun = reply.canDeliverGunOrder ? GunOrderData.ResolveOrderGun() : null;
            reply.gunOrderTradeToken = UpdateQuote(ref gunOrder, reply,
                "gun_order " + reply.gunOrderReward + " " + reply.gunOrderRewardAllowance + " " + reply.gunOrderGunStats,
                gun == null ? null : new[] { gun });
        }

        internal static bool CheckQuote(BridgeRequest request, BridgeReply reply, string token)
        {
            if (!string.IsNullOrEmpty(token) && request.tradeToken == token) return true;
            reply.message = "The trade quote changed or is missing. Read the live shop again.";
            return false;
        }

        private static string UpdateQuote(ref Quote previous, BridgeReply reply, string action, IEnumerable<GameItem> items)
        {
            if (items == null) { previous = null; return ""; }
            var current = new Quote(reply.customerToken, action, items);
            if (previous == null || !previous.Matches(current))
            {
                current.Token = Guid.NewGuid().ToString("N");
                previous = current;
            }
            return previous.Token;
        }

        private sealed class Quote
        {
            internal string Token;
            private readonly string customer, action;
            private readonly List<GameItem> items = new List<GameItem>();
            private readonly List<int> quantities = new List<int>();
            private readonly List<long> prices = new List<long>();

            internal Quote(string customer, string action, IEnumerable<GameItem> source)
            {
                this.customer = customer;
                this.action = action;
                foreach (var item in source)
                {
                    if (item == null) continue;
                    items.Add(item);
                    quantities.Add(item.unitCount);
                    prices.Add(item.GetNegociatedValue());
                }
            }

            internal bool Matches(Quote current)
            {
                if (customer != current.customer || action != current.action || items.Count != current.items.Count) return false;
                for (int i = 0; i < items.Count; i++)
                    if (!ReferenceEquals(items[i], current.items[i]) || quantities[i] != current.quantities[i] || prices[i] != current.prices[i])
                        return false;
                return true;
            }
        }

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
            if (!CheckQuote(request, reply, reply.sellAllTradeToken)) return false;
            NegociationUIManager.Instance.OnSellAllClick();
            reply.message = "Requested selling everything the customer wants from the scale.";
            return true;
        }

        /// <summary>
        /// Checks the whole purchase first (customer, price, cash, the one-item rule), and only then
        /// moves the items onto the scale and reports any partial moves before returning.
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
            if (!CheckQuote(request, reply, reply.buyAllTradeToken)) return false;

            var scale = entry.backInvinvElement;
            var offered = BuyAllItems();
            var moved = new List<string>();
            foreach (var item in offered)
            {
                if (ReferenceEquals(item.parentInventory, scale)) continue;
                string name = item.GetDisplayName(true);
                int quantity = item.unitCount;
                var slot = scale.TryFindOneValidInventorySlot(item);
                int transferred = scale.IsInsertLocked() || slot == null || slot.targetItem != null || !ReferenceEquals(slot.inventory, scale) ||
                    slot.numTransfer < quantity ? 0 : slot.TryAcceptOnce(quantity);
                if (transferred > 0) moved.Add(N(transferred) + " × " + name);
                if (transferred != quantity)
                {
                    reply.actionMayHaveRun = moved.Count > 0;
                    reply.message = "Could not move all of " + name + " onto the scale." + MovedMessage(moved);
                    return false;
                }
            }

            int total = 0, count = 0;
            foreach (var item in entry.GetBackInvItems())
                if (item != null && !GeneralHelper.IsItemOwned(item)) { total += (int)item.GetNegociatedValue(); count++; }
            reply.buyAllTotal = total;
            if (count != offered.Count || !offered.TrueForAll(item => ReferenceEquals(item.parentInventory, scale) && !GeneralHelper.IsItemOwned(item)) ||
                total != request.expectedPrice || total > store.playerCash)
            {
                reply.actionMayHaveRun = moved.Count > 0;
                reply.message = "The items or total on the scale changed. The purchase was not submitted." + MovedMessage(moved);
                return false;
            }
            int before = store.playerCash;
            ui.OnBuyAllClick();
            int owned = offered.FindAll(item => item != null && GeneralHelper.IsItemOwned(item)).Count;
            long spent = (long)before - store.playerCash;
            if (owned != count || spent != total)
            {
                reply.actionMayHaveRun = true;
                reply.message = "Purchase unconfirmed. " + N(owned) + " of " + N(count) + " offered stacks are owned and " +
                    N(spent) + " credits were spent. Read the live shop and inventory before retrying." + MovedMessage(moved);
                return false;
            }
            reply.message = "Bought " + N(owned) + " stack(s) for " + N(spent) + " credits.";
            return true;
        }

        private static string MovedMessage(List<string> moved)
        {
            return moved.Count == 0 ? "" : " Moved to the scale: " + string.Join(", ", moved.ToArray()) + ".";
        }

        private static string N(long value) { return value.ToString(System.Globalization.CultureInfo.InvariantCulture); }
    }
}
