using System;
using System.Collections.Generic;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// The Commissary: lists its stock, buys with redeemed food-stamp tokens (purchases land on the
    /// after-hours ground, like the game's Buy buttons), redeems food stamps, and cashes in winning
    /// lottery tickets.
    /// </summary>
    internal static class CommissaryBridge
    {
        internal const string LocationId = "commissary";

        internal static void FillStatus(BridgeReply reply, PlayerStore store)
        {
            reply.commissaryTokens = 0;
            if (reply.outingLocation != LocationId || store.commissaryData == null) return;
            reply.commissaryTokens = store.commissaryData.redeemedCredit;
        }

        internal static bool Act(BridgeRequest request, BridgeReply reply, PlayerStore store)
        {
            if (reply.outingLocation != LocationId || store.commissaryData == null)
            { reply.message = "Visit the Commissary first."; return false; }
            if (reply.outingInTransit || store.lockAllFlag > 0 ||
                (ItemMouseDragHandler.current != null && ItemMouseDragHandler.current.IsDraggingItem))
            { reply.message = "Wait for the current interaction to finish."; return false; }

            var data = store.commissaryData;
            switch (request.command)
            {
                case "list_commissary":
                    reply.commissaryItems = Rows(data);
                    reply.message = "Prices are in Commissary tokens; you have " + data.redeemedCredit + ".";
                    return true;

                case "buy_commissary":
                    var item = data.GetItemData(request.commissaryItemId ?? "");
                    if (item == null) { reply.message = "Unknown Commissary item. List the Commissary for IDs."; return false; }
                    if (item.price != request.expectedPrice) { reply.message = "The price changed. List the Commissary again."; return false; }
                    if (!CommissaryUIManager.CanBuy(item.identifier))
                    {
                        reply.message = item.StockCount <= 0 ? "That item is out of stock."
                            : "That costs " + item.price + " tokens; you have " + data.redeemedCredit + ". Redeem food stamps first.";
                        return false;
                    }
                    int stock = item.StockCount;
                    int unitsOnGround = GroundUnits();
                    data.BuyItem(item.identifier);
                    if (CommissaryUIManager.Instance != null) CommissaryUIManager.Instance.RefreshUI();
                    if (item.StockCount != stock - 1) { reply.message = "The game did not complete the purchase."; return false; }
                    reply.commissaryItems = Rows(data);
                    // The game takes the tokens before it looks for room, and drops the item without a word if there is none.
                    if (GroundUnits() <= unitsOnGround)
                    {
                        reply.actionMayHaveRun = true;
                        reply.message = "The game charged " + item.price + " tokens for " + NameOf(item.identifier) +
                            " but had no room for it on the after-hours ground, so it was lost. Pack the ground items before buying anything else.";
                        return false;
                    }
                    reply.message = "Bought " + NameOf(item.identifier) + ". It is on the after-hours ground: pack it into a pocket or backpack before returning.";
                    return true;

                case "redeem_food_stamps":
                    int tokens = data.redeemedCredit;
                    CommissaryData.RedeemAllStampInInventory();
                    if (CommissaryUIManager.Instance != null) CommissaryUIManager.Instance.RefreshUI();
                    reply.commissaryItems = Rows(data);
                    reply.message = data.redeemedCredit == tokens ? "You have no food stamps to redeem."
                        : "Redeemed food stamps for " + (data.redeemedCredit - tokens) + " tokens; you now have " + data.redeemedCredit + ".";
                    return true;

                default: // redeem_lottery
                    if (CommissaryUIManager.Instance == null) { reply.message = "The Commissary counter is unavailable."; return false; }
                    int cash = store.playerCash;
                    CommissaryUIManager.Instance.OnRedeemAllLottery();
                    reply.message = store.playerCash == cash ? "You have no winning lottery tickets."
                        : "Cashed in winning lottery tickets for " + (store.playerCash - cash) + " credits.";
                    return true;
            }
        }

        private static int GroundUnits()
        {
            var entry = EmporiumEntry.Instance;
            int units = 0;
            if (entry == null || entry.afterhourInventory == null) return 0;
            foreach (var item in entry.afterhourInventory.childItems)
                if (item != null) units += item.unitCount;
            return units;
        }

        private static CommissaryItemRow[] Rows(CommissaryData data)
        {
            var rows = new List<CommissaryItemRow>();
            if (data.commissaryItemDatas != null)
            {
                foreach (var item in data.commissaryItemDatas)
                {
                    if (item == null) continue;
                    rows.Add(new CommissaryItemRow
                    {
                        itemId = item.identifier,
                        name = NameOf(item.identifier),
                        price = item.price,
                        stock = item.StockCount,
                        canBuy = CommissaryUIManager.CanBuy(item.identifier),
                    });
                }
            }
            return rows.ToArray();
        }

        private static string NameOf(string identifier)
        {
            try { return GeneralHelper.GetDisplayNameFromID(identifier) ?? identifier; }
            catch (Exception) { return identifier; }
        }
    }

    [Serializable]
    internal sealed class CommissaryItemRow
    {
        public string itemId;
        public string name;
        public int price;
        public int stock;
        public bool canBuy;
    }
}
