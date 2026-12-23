using System;
using System.Collections.Generic;
using System.Text;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// Custom gun orders (GUNSMITH customers): reports what the customer asked for, how the gun on the
    /// counter measures up, and delivers the order through the negotiation panel's accept button.
    /// </summary>
    internal static class GunBridge
    {
        private static readonly string[][] CurrentStats =
        {
            new[] { "GUN_CURRENT_FIREPOWER_TAG", "Firepower" },
            new[] { "GUN_CURRENT_STYLE_TAG", "Style" },
            new[] { "GUN_CURRENT_RELIABILITY_TAG", "Reliability" },
            new[] { "GUN_CURRENT_RECOIL_TAG", "Recoil control" },
            new[] { "GUN_CURRENT_ERGONOMICS_TAG", "Ergonomics" },
            new[] { "GUN_CURRENT_ACCURACY_TAG", "Accuracy" },
            new[] { "GUN_SIZE_TAG", "Size" },
            new[] { "GUN_SUPPRESSED_TAG", "Suppressed" },
        };

        private static readonly string[][] ModStats =
        {
            new[] { "GUN_FIREPOWER_TAG", "Firepower" },
            new[] { "GUN_STYLE_TAG", "Style" },
            new[] { "GUN_RELIABILITY_TAG", "Reliability" },
            new[] { "GUN_RECOIL_TAG", "Recoil control" },
            new[] { "GUN_ERGONOMICS_TAG", "Ergonomics" },
            new[] { "GUN_ACCURACY_TAG", "Accuracy" },
        };

        private static readonly string[][] ModSlots =
        {
            new[] { "MOD_STOCK_TAG", "stock" },
            new[] { "MOD_RAIL_TAG", "rail" },
            new[] { "MOD_MAGAZINE_TAG", "magazine" },
            new[] { "MOD_UNDER_RAIL_TAG", "underbarrel" },
            new[] { "MOD_BARREL_TAG", "barrel" },
            new[] { "MOD_SPECIAL_TAG", "special" },
        };

        internal static string StatName(string tag)
        {
            foreach (var pair in CurrentStats) if (pair[0] == tag) return pair[1];
            foreach (var pair in ModStats) if (pair[0] == tag) return pair[1];
            return tag == "GUN_CALIBER_TAG" ? "Caliber" : tag;
        }

        /// <summary>Short description of a gun's current stats or a gun mod's effect, for inventory rows.</summary>
        internal static string Describe(GameItem item)
        {
            if (item == null) return "";
            var b = new StringBuilder();
            if (item.IsTag("ADV_GUN_TAG"))
            {
                foreach (var pair in CurrentStats)
                    if (item.IsTag(pair[0])) Append(b, pair[1] + " " + item.GetTagReadonly(pair[0]).GetInt());
                if (item.IsTag("GUN_CALIBER_TAG"))
                    Append(b, "Caliber " + GunHelper.GetCaliberName(item.GetTagReadonly("GUN_CALIBER_TAG").GetInt()));
                Append(b, "Condition " + GunFrameHelper.GetCondition(item));
                if (GunHelper.IsServiceGun(item)) Append(b, "customer's gun");
            }
            else if (item.IsTag("WEAPON_MOD_TAG"))
            {
                var slots = new List<string>();
                foreach (var pair in ModSlots) if (item.IsTag(pair[0])) slots.Add(pair[1]);
                if (item.IsTag("MOD_SUPPRESSOR_TAG")) slots.Add("suppressor");
                Append(b, "Gun mod (" + (slots.Count == 0 ? "any" : string.Join(", ", slots.ToArray())) + ")");
                foreach (var pair in ModStats)
                {
                    if (!item.IsTag(pair[0])) continue;
                    int value = item.GetTagReadonly(pair[0]).GetInt();
                    if (value != 0) Append(b, pair[1] + " " + (value > 0 ? "+" : "") + value);
                }
            }
            return b.ToString();
        }

        private static void Append(StringBuilder b, string part)
        {
            if (b.Length > 0) b.Append(", ");
            b.Append(part);
        }

        internal static void FillStatus(BridgeReply reply, PlayerStore store, StoreClient customer, bool counterReady)
        {
            reply.gunOrderRequirements = new GunOrderRow[0];
            reply.gunOrderActive = false;
            reply.gunOrderAccepted = false;
            reply.canDeliverGunOrder = false;
            reply.gunOrderReward = 0;
            reply.gunOrderTier = 0;
            reply.gunOrderKind = "";
            reply.gunOrderRequest = "";
            reply.gunOrderBaseReward = 0;
            reply.gunOrderGun = "";
            reply.gunOrderGunStats = "";
            reply.gunOrderRewardKind = "";
            reply.gunOrderCreditValue = 0;
            reply.gunOrderRewardAllowance = 0;
            reply.gunOrderFactionDeal = false;
            reply.gunOrderFaction = "";
            reply.gunRewardPickOpen = false;
            reply.gunRewardLeft = 0;
            var order = customer == null ? null : customer.gunOrderData;
            if (order == null || customer.clientIntent != StoreClient.ClientIntent.GUNSMITH) return;

            var gun = GunOrderData.ResolveOrderGun();
            bool accepted = order.IsAccepted();
            reply.gunOrderActive = true;
            reply.gunOrderTier = order.tier;
            reply.gunOrderKind = order.isBestOrder ? "best" : (order.isServiceOrder ? "service" : "spec");
            reply.gunOrderRequest = order.dialogText ?? "";
            reply.gunOrderBaseReward = order.isBestOrder ? 0 : order.GetBaseReward();
            reply.gunOrderGun = gun == null ? "" : gun.GetDisplayName(true);
            reply.gunOrderGunStats = Describe(gun);
            reply.gunOrderAccepted = accepted;
            reply.gunOrderReward = gun != null && accepted ? order.GetTotalReward(gun) : 0;
            // Game 1.0.1: an item-reward order pays in goods. GetTotalReward is then 0, GetCreditReward is
            // what it would have paid in credits, and GetItemRewardAllowance (115% of that) is how many
            // credits' worth of the customer's laid-out goods the player may take once the gun is handed
            // over. A faction order carries its faction ID; with its discount accepted the credit amounts
            // are already discounted.
            bool itemReward = order.isItemReward;
            reply.gunOrderRewardKind = itemReward ? "items" : "credits";
            reply.gunOrderCreditValue = itemReward && gun != null && accepted ? order.GetCreditReward(gun) : 0;
            reply.gunOrderRewardAllowance = itemReward && gun != null && accepted ? order.GetItemRewardAllowance(gun) : 0;
            reply.gunOrderFactionDeal = order.HasFactionDeal();
            reply.gunOrderFaction = order.IsFactionOrder() ? order.factionId : "";
            reply.gunRewardPickOpen = itemReward && order.isRewardPickOpen;
            reply.gunRewardLeft = reply.gunRewardPickOpen ? order.rewardAllowance : 0;
            reply.canDeliverGunOrder = counterReady && accepted && gun != null && !customer.isBusinessComplete && !reply.gunRewardPickOpen &&
                NegociationUIManager.Instance != null && !NegociationUIManager.IsTradeLocked();

            var rows = new List<GunOrderRow>();
            foreach (var requirement in order.mandatoryRequirements) rows.Add(Row("mandatory", requirement, gun));
            foreach (var requirement in order.bonusRequirements) rows.Add(Row("bonus", requirement, gun));
            reply.gunOrderRequirements = rows.ToArray();
        }

        private static GunOrderRow Row(string kind, GunOrderRequirement requirement, GameItem gun)
        {
            return new GunOrderRow
            {
                kind = kind,
                stat = StatName(requirement.id),
                comparison = requirement.isCaliber ? "=" : requirement.GetCompareSymbol(),
                value = requirement.value,
                reward = kind == "bonus" ? requirement.GetReward() : 0,
                current = gun == null ? 0 : gun.GetTagReadonly(requirement.id).GetInt(),
                met = gun != null && requirement.IsMet(gun),
            };
        }

        internal static bool Deliver(BridgeRequest request, BridgeReply reply, string customerToken)
        {
            if (!reply.hasCustomer || request.customerToken != customerToken)
            { reply.message = "That customer is no longer at the counter. Read the live shop again."; return false; }
            if (!reply.canDeliverGunOrder)
            {
                reply.message = reply.gunOrderActive
                    ? "The gun on the scale does not meet every mandatory requirement, or the counter is busy."
                    : "The current customer has no custom gun order.";
                return false;
            }
            if (request.expectedPrice != reply.gunOrderReward)
            { reply.message = "The order reward changed. Read the live shop again."; return false; }
            if (!TradeBridge.CheckQuote(request, reply, reply.gunOrderTradeToken)) return false;
            NegociationUIManager.Instance.OnOfferAcceptClick();
            reply.message = reply.gunOrderRewardKind == "items"
                ? "Delivered the gun order, which pays in goods: pick them with take_gun_reward, up to gunRewardLeft credits' worth, then dismiss the customer."
                : "Delivered the gun order; read the live shop for follow-up requests.";
            return true;
        }
    }

    [Serializable]
    internal sealed class GunOrderRow
    {
        public string kind;
        public string stat;
        public string comparison;
        public int value;
        public int reward;
        public int current;
        public bool met;
    }
}
