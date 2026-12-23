using System;
using System.Collections.Generic;

namespace ProbablyStolenMcpBridge
{
    internal sealed class OfferBridge
    {
        private List<Offer> previous = new List<Offer>();
        private string previousCustomer;
        private string token;

        internal void Reset()
        {
            previous.Clear();
            previousCustomer = null;
            token = "";
        }

        internal void FillStatus(BridgeReply reply, PlayerStore store, StoreClient customer, bool counterReady)
        {
            var entry = EmporiumEntry.Instance;
            var offers = new List<Offer>();
            bool rewardGoods = IsRewardGoods(customer);
            bool offering = customer != null &&
                (customer.IsClientSelling() || customer.clientIntent == StoreClient.ClientIntent.APPRAISAL_SERVICE || rewardGoods);
            if (counterReady && offering && entry != null &&
                entry.frontInvinvElement != null && entry.backInvinvElement != null)
            {
                foreach (var item in entry.GetAllNonOwnedItem())
                    if (item != null && item.unitCount > 0) offers.Add(new Offer(item));
            }

            if (reply.customerToken != previousCustomer || !SameItems(previous, offers))
            {
                previous = offers;
                previousCustomer = reply.customerToken;
                token = offers.Count == 0 ? "" : Guid.NewGuid().ToString("N");
            }

            reply.offerToken = token;
            reply.customerOffers = new CustomerOfferRow[offers.Count];
            bool canSelect = store.lockAllFlag <= 0 && store.lockAllInventoryFlag <= 0 &&
                (ItemMouseDragHandler.current == null || !ItemMouseDragHandler.current.IsDraggingItem);
            for (int i = 0; i < offers.Count; i++)
            {
                var offer = offers[i];
                bool onScale = ReferenceEquals(offer.Source, entry.backInvinvElement);
                bool selected = ReferenceEquals(offer.Item, store.currentNegociatedItem);
                reply.customerOffers[i] = new CustomerOfferRow
                {
                    offerId = i + 1,
                    name = offer.Item.GetDisplayName(true),
                    quantity = offer.Quantity,
                    location = onScale ? "scale" : "front_counter",
                    selected = selected,
                    // Reward goods are only taken with take_gun_reward once the pick is open; moving them onto
                    // the scale beside the gun before delivery is not something the game offers.
                    canSelect = canSelect && !rewardGoods && (onScale || offer.Item.MayRemove()),
                    price = offer.Item.GetNegociatedValue(),
                    rewardValue = rewardGoods ? GunOrderItemReward.GetGoodsValue(offer.Item) : 0,
                    inspectable = ItemKnowledgeBridge.IsInspectable(offer.Item),
                    details = ItemKnowledgeBridge.Tooltip(offer.Item)
                };
            }
        }

        /// <summary>The offered item named by the request's offerToken and offerId, if still current.</summary>
        internal GameItem Find(BridgeRequest request, BridgeReply reply)
        {
            if (reply.offerToken.Length == 0 || request.offerToken != reply.offerToken || request.customerToken != reply.customerToken ||
                request.offerId < 1 || request.offerId > previous.Count) return null;
            return previous[request.offerId - 1].Item;
        }

        internal bool Select(BridgeRequest request, BridgeReply reply, PlayerStore store)
        {
            if (reply.offerToken.Length == 0 || request.offerToken != reply.offerToken || request.customerToken != reply.customerToken ||
                request.offerId < 1 || request.offerId > previous.Count)
            { reply.message = "The customer or their offer changed. Read the live shop again."; return false; }
            int index = request.offerId - 1;
            var offer = previous[index];
            if (!reply.customerOffers[index].canSelect)
            { reply.message = "The game does not allow selecting this offer right now."; return false; }
            if (ReferenceEquals(offer.Item, store.currentNegociatedItem))
            { reply.message = "The offered item is already selected."; return true; }

            var scale = EmporiumEntry.Instance.backInvinvElement;
            if (ReferenceEquals(offer.Source, scale)) store.AddedItemToWeightedArea(offer.Item);
            else
            {
                var slot = scale.TryFindOneValidInventorySlot(offer.Item);
                if (scale.IsInsertLocked() || slot == null || slot.targetItem != null ||
                    !ReferenceEquals(slot.inventory, scale) || slot.numTransfer < offer.Quantity ||
                    offer.Item.MaxNumRemove() < offer.Quantity)
                { reply.message = "The scale has no legal slot for this offer."; return false; }
                reply.movedQuantity = slot.TryAcceptOnce(offer.Quantity);
                if (reply.movedQuantity != offer.Quantity)
                { reply.message = "The game did not move the full offer. Read the live shop again."; return false; }
            }
            bool selected = ReferenceEquals(store.currentNegociatedItem, offer.Item);
            reply.message = selected ? "Selected the offer on the scale." : "The game did not select the offer. Read the live shop again.";
            return selected;
        }

        /// <summary>
        /// Game 1.0.1: a gun customer whose order pays in goods lays them out on the counter. They are listed
        /// as offers so the player can see them before delivering and pick them afterwards.
        /// </summary>
        private static bool IsRewardGoods(StoreClient customer)
        {
            var order = customer == null ? null : customer.gunOrderData;
            return order != null && customer.clientIntent == StoreClient.ClientIntent.GUNSMITH && order.isItemReward &&
                (order.isRewardStockPlaced || order.isRewardPickOpen);
        }

        /// <summary>
        /// Takes the chosen goods of an open gun-order reward pick the way a player does: moves them onto the
        /// scale, then presses the panel's Take button, which takes every goods item on the scale.
        /// </summary>
        internal bool TakeGunReward(BridgeRequest request, BridgeReply reply, PlayerStore store)
        {
            var entry = EmporiumEntry.Instance;
            var customer = store.currentClientInstance == null ? null : store.currentClientInstance.GetClientBlueprint();
            var order = customer == null ? null : customer.gunOrderData;
            if (!reply.gunRewardPickOpen || order == null || NegociationUIManager.Instance == null)
            { reply.message = "No gun-order reward pick is open. Deliver an order that pays in goods first."; return false; }
            if (NegociationUIManager.IsTradeLocked())
            { reply.message = "The counter is busy. Read the live shop again."; return false; }
            if (reply.offerToken.Length == 0 || request.offerToken != reply.offerToken || request.customerToken != reply.customerToken)
            { reply.message = "The customer or their goods changed. Read the live shop again."; return false; }
            var ids = request.offerIds ?? new int[0];
            if (ids.Length == 0) { reply.message = "Choose at least one offer to take."; return false; }

            var chosen = new List<Offer>();
            long total = 0;
            foreach (int id in ids)
            {
                if (id < 1 || id > previous.Count) { reply.message = "Offer " + id + " is not listed. Read the live shop again."; return false; }
                var offer = previous[id - 1];
                if (chosen.Contains(offer)) { reply.message = "Offer " + id + " is listed twice."; return false; }
                chosen.Add(offer);
                total += GunOrderItemReward.GetGoodsValue(offer.Item);
            }
            if (request.expectedPrice != total)
            { reply.message = "The chosen goods are worth " + total + " credits, not " + request.expectedPrice + ". Read the live shop again."; return false; }
            if (total > order.rewardAllowance)
            { reply.message = "The chosen goods are worth " + total + " credits, but only " + order.rewardAllowance + " credits of reward are left."; return false; }

            var scale = entry.backInvinvElement;
            foreach (var item in entry.GetAllNonOwnedItem())
            {
                if (item == null || !ReferenceEquals(item.parentInventory, scale)) continue;
                bool wanted = false;
                foreach (var offer in chosen) if (ReferenceEquals(offer.Item, item)) wanted = true;
                if (!wanted)
                { reply.message = "Other goods are already on the scale and would be taken too. Include them or move them back first."; return false; }
            }
            var moved = new List<Offer>();
            foreach (var offer in chosen)
            {
                if (ReferenceEquals(offer.Item.parentInventory, scale)) continue;
                var slot = scale.TryFindOneValidInventorySlot(offer.Item);
                if (scale.IsInsertLocked() || slot == null || slot.targetItem != null || !ReferenceEquals(slot.inventory, scale) ||
                    slot.numTransfer < offer.Quantity || offer.Item.MaxNumRemove() < offer.Quantity)
                {
                    reply.message = "The scale has no room for " + offer.Item.GetDisplayName(true) + ". Take fewer goods at a time." + PutBack(moved, scale, reply);
                    return false;
                }
                if (slot.TryAcceptOnce(offer.Quantity) != offer.Quantity)
                {
                    // Part of it may be on the scale as a separate stack, which cannot be told apart here.
                    reply.actionMayHaveRun = true;
                    reply.message = "The game did not move all of " + offer.Item.GetDisplayName(true) + " onto the scale; some of it may be there. Read the live shop again." + PutBack(moved, scale, reply);
                    return false;
                }
                moved.Add(offer);
            }

            int before = order.rewardAllowance;
            NegociationUIManager.Instance.OnRewardTakeClick();
            int taken = before - order.rewardAllowance;
            int units = 0;
            foreach (var offer in chosen) units += offer.Quantity;
            reply.movedQuantity = units;
            if (taken != total)
            { reply.actionMayHaveRun = true; reply.message = "The game took " + taken + " credits of reward, not " + total + ". Read the live shop and inventory again."; return false; }
            reply.message = "Took " + chosen.Count + " goods worth " + total + " credits; " + order.rewardAllowance +
                " credits of reward left. Dismiss the customer when done; anything not taken is lost.";
            return true;
        }

        /// <summary>
        /// Returns goods this request already moved onto the scale to the counter: nothing else can move
        /// them back, and they would block choosing other goods. Says what stayed, if anything did.
        /// </summary>
        private static string PutBack(List<Offer> moved, GameInventory scale, BridgeReply reply)
        {
            var left = new List<string>();
            foreach (var offer in moved)
            {
                if (!ReferenceEquals(offer.Item.parentInventory, scale)) continue;
                var slot = offer.Source.TryFindOneValidInventorySlot(offer.Item);
                if (slot == null || slot.targetItem != null || !ReferenceEquals(slot.inventory, offer.Source) ||
                    slot.numTransfer < offer.Quantity || slot.TryAcceptOnce(offer.Quantity) != offer.Quantity)
                    left.Add(offer.Item.GetDisplayName(true));
            }
            if (left.Count == 0) return moved.Count == 0 ? "" : " The other goods already moved were put back.";
            reply.actionMayHaveRun = true;
            return " Still on the scale: " + string.Join(", ", left.ToArray()) + ". Include them in the next pick.";
        }

        private static bool SameItems(List<Offer> left, List<Offer> right)
        {
            if (left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; i++)
                if (!ReferenceEquals(left[i].Item, right[i].Item) || !ReferenceEquals(left[i].Source, right[i].Source) ||
                    left[i].Quantity != right[i].Quantity) return false;
            return true;
        }

        private sealed class Offer
        {
            internal readonly GameItem Item;
            internal readonly GameInventory Source;
            internal readonly int Quantity;

            internal Offer(GameItem item)
            {
                Item = item;
                Source = item.parentInventory;
                Quantity = item.unitCount;
            }
        }
    }

    [Serializable]
    internal sealed class CustomerOfferRow
    {
        public int offerId;
        public string name;
        public int quantity;
        public string location;
        public bool selected;
        public bool canSelect;
        public long price;
        public long rewardValue;
        public bool inspectable;
        public string details;
    }
}
