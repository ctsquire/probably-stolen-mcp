using System;
using System.Collections.Generic;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// The shop report (the calendar tablet that opens each morning): upcoming events and their price
    /// effects, the Landlord and buyout notices, the Status page, and the nightly services the
    /// end-of-day screen charges for. Read-only; reads the same data the tablet's sections show.
    /// </summary>
    internal static class ReportBridge
    {
        private const int DaysShown = 14;

        internal static void Fill(BridgeReply reply, PlayerStore store)
        {
            var calendar = AdvCalendarUIManager.Instance;
            reply.reportOpen = calendar != null && calendar.UIPanel != null && calendar.UIPanel.activeSelf;
            reply.totalWealth = Convert.ToInt64(store.GetTotalEstimatedValue());
            reply.storeAttractiveness = store.GetCurrentStoreAttractiveness();
            reply.trashAttractivenessPenalty = Math.Abs(store.GetTrashAttPenalty());
            reply.commissaryTokens = store.commissaryData == null ? 0 : store.commissaryData.redeemedCredit;
            reply.landlordNotice = LandlordNotice(store);
            reply.propertyNotice = store.IsPropertyPaid ? "" : LocHelper.GetLocalizedMechanic("mech_rent_property_value", store.GetStoreBuyPrice());

            var perks = new List<string>();
            if (store.startingPerks != null)
                foreach (var perk in store.startingPerks)
                    if (perk != null) perks.Add(perk.GetLocalizedDisplayName());
            reply.activePerks = string.Join(", ", perks.ToArray());

            reply.nightlyReport = NightlyReport();
            reply.reportEvents = Events();
            reply.nightlyServices = Services(store);
            reply.nightlyServicesCost = ShopToolsBridge.ServicesTotal(store);
            reply.marketplaceRequestsUnlocked = NetworkUpgrade.IsMarketplaceRequestsUnlocked();
            reply.requests = ShopToolsBridge.Requests(store);
            reply.wantedPosters = ShopToolsBridge.WantedPosters(store);
            reply.clientele = ShopToolsBridge.Clientele();
            reply.exchangeUnlocked = store.exchangeManager != null && store.exchangeManager.isExchangeUnlocked;
            reply.exchangeOffers = ShopToolsBridge.Exchange(store);
            reply.ok = true;
            reply.message = reply.reportEvents.Length == 0 ? "No known events in the next two weeks." :
                "Listed " + reply.reportEvents.Length + " known event(s) for the next two weeks.";
        }

        /// <summary>
        /// The Nightly Report tab: what happened overnight, then the morning reminders. The game
        /// clears PlayerStore.nightLogs once it renders them, so read the rendered lines.
        /// </summary>
        private static string NightlyReport()
        {
            var lines = new List<string>();
            var morning = StartOfDayUIManager.Instance;
            if (morning == null) return "";
            if (morning.contentGroupObject != null)
                foreach (var text in morning.contentGroupObject.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true))
                    AddLine(lines, text == null ? null : text.text);
            if (morning.rentReminder != null && morning.rentReminder.activeSelf && morning.rentReminderTMP != null)
                AddLine(lines, morning.rentReminderTMP.text);
            if (morning.displayCaseReminder != null && morning.displayCaseReminder.activeSelf)
                foreach (var text in morning.displayCaseReminder.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true))
                    AddLine(lines, text == null ? null : text.text);
            return string.Join("\n", lines.ToArray());
        }

        private static void AddLine(List<string> lines, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            string plain = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", "").Trim().TrimStart('-').Trim();
            if (plain.Length > 0) lines.Add(plain);
        }

        private static string LandlordNotice(PlayerStore store)
        {
            if (store.IsPropertyPaid) return "";
            string due = AdvCalendarUIManager.GetFormattedDayDisplay(store.dayUntilRent);
            if (store.isPayingMortgage) return LocHelper.GetLocalizedMechanic("mech_rent_loan_shark", store.mortgageWeeklyPayment, due);
            if (store.temporaryRent == 0) return LocHelper.GetLocalizedMechanic("mech_rent_landlord", store.rentValue, due);
            return LocHelper.GetLocalizedMechanic("mech_rent_landlord_missed", store.rentValue, store.temporaryRent, due);
        }

        private static ReportEventRow[] Events()
        {
            var rows = new List<ReportEventRow>();
            var station = StoreStation.Instance;
            if (station == null || station.storeEventManager == null) return rows.ToArray();
            int today = station.dayCounter;
            var seen = new Dictionary<StoreEvent, ReportEventRow>();
            for (int day = today; day < today + DaysShown; day++)
            {
                foreach (var storeEvent in station.storeEventManager.GetActiveEventOnDay(day))
                {
                    if (storeEvent == null) continue;
                    ReportEventRow row;
                    if (seen.TryGetValue(storeEvent, out row)) { row.lastDay = day; continue; }
                    row = new ReportEventRow
                    {
                        name = storeEvent.GetDisplayName() ?? storeEvent.identifier ?? "",
                        eventId = storeEvent.identifier ?? "",
                        kind = storeEvent.eventType.ToString().ToLowerInvariant(),
                        description = Clean(storeEvent.newsDescription),
                        priceEffects = storeEvent.negociationDatas == null ? "" : Clean(storeEvent.GetEventPriceEffect()),
                        firstDay = day,
                        lastDay = day,
                    };
                    seen.Add(storeEvent, row);
                    rows.Add(row);
                }
            }
            return rows.ToArray();
        }

        private static ReportServiceRow[] Services(PlayerStore store)
        {
            var rows = new List<ReportServiceRow>();
            if (store.storeService == null) return rows.ToArray();
            foreach (var service in store.storeService)
            {
                if (service == null || !service.unlocked) continue;
                bool cooling = service.IsOnCooldown();
                rows.Add(new ReportServiceRow
                {
                    serviceId = service.id ?? "",
                    name = service.displayName ?? "",
                    cost = service.cost,
                    mandatory = service.isMandatory,
                    selected = service.isMandatory || (service.isUsing && !cooling),
                    cooldownDays = cooling ? service.currentCooldown : 0,
                });
            }
            return rows.ToArray();
        }

        private static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("\r", "").Trim().Replace("\n", "; ");
        }
    }

    [Serializable]
    internal sealed class ReportEventRow
    {
        public string name;
        public string eventId;
        public string kind;
        public string description;
        public string priceEffects;
        public int firstDay;
        public int lastDay;
    }

    [Serializable]
    internal sealed class ReportServiceRow
    {
        public string serviceId;
        public string name;
        public int cost;
        public bool mandatory;
        public bool selected;
        public int cooldownDays;
    }
}
