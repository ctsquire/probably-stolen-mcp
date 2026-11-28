using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine.UI;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// What a player can learn about an item: the game's own hover tooltip, the claims listed on the
    /// negotiation tablet and the notebook's discoveries, the close-up inspection of cigarettes, food
    /// stamps and injectors, and the actions that use that knowledge (weighing on the scale, exposing a
    /// claim, confronting a customer, quoting an appraisal). Nothing here reveals hidden state the
    /// game does not show; the game decides every outcome.
    /// </summary>
    internal static class ItemKnowledgeBridge
    {
        private static readonly MethodInfo TooltipBasic =
            typeof(GameItemElement).GetMethod("GetTooltipBasic", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly Regex Tags = new Regex("<[^>]+>");

        // ---- Tooltips ---------------------------------------------------------------------

        /// <summary>The item's hover tooltip as plain text, one fact per line.</summary>
        internal static string Tooltip(GameItem item)
        {
            var element = item as GameItemElement;
            if (element == null || TooltipBasic == null) return GunBridge.Describe(item);
            try
            {
                var builder = (RichTextBuilder)TooltipBasic.Invoke(element, null);
                builder.maxCharWidth = 400; // one line per fact instead of the tooltip's 40-column wrap
                var lines = new List<string>();
                foreach (string line in builder.Build().nakedText.Split('\n'))
                {
                    string plain = Plain(line);
                    if (plain.Length > 0) lines.Add(plain);
                }
                return string.Join("\n", lines.ToArray());
            }
            catch (Exception)
            {
                return GunBridge.Describe(item);
            }
        }

        internal static string Plain(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return Tags.Replace(text, "").Replace(' ', ' ').Trim();
        }

        internal static bool IsInspectable(GameItem item)
        {
            return item != null && (item.IsTag("CIGARETTE_TAG") || item.IsTag("FOOD_STAMP_TAG") || item.IsTag("INS_INJECTOR_TAG") ||
                item.IsTag("PLASMA_CELL_TAG") || item.IsTag("RIBWICH_TAG") || item.IsTag("HAND_TAG") || item.IsTag("BERRY_TAG") ||
                item.IsTag("APPRAISAL_ITEM"));
        }

        // ---- Status ------------------------------------------------------------------------

        internal static void FillStatus(BridgeReply reply, PlayerStore store, bool counterReady)
        {
            reply.negotiatedItemId = 0;
            reply.negotiatedItemDetails = "";
            reply.negotiatedItemFeatures = new FeatureRow[0];
            reply.canWeighItem = false;
            var item = reply.hasCustomer ? store.currentNegociatedItem : null;
            if (item != null)
            {
                reply.negotiatedItemId = item.uniqueId;
                reply.negotiatedItemDetails = Tooltip(item);
                reply.negotiatedItemFeatures = Features(item);
                var entry = EmporiumEntry.Instance;
                var weight = item.FindItemFeatureByCategory("weight");
                reply.canWeighItem = counterReady && entry != null && entry.backInvinvElement != null &&
                    entry.backInvinvElement.childItems.Count == 1 && ReferenceEquals(entry.backInvinvElement.childItems[0], item) &&
                    weight != null && !weight.IsFeatureDiscovered();
            }

            var inspection = InspectionUIManager.Instance;
            reply.inspectionOpen = inspection != null && inspection.panel != null && inspection.panel.activeSelf &&
                inspection.currentInspectingItem != null;
            reply.inspectingItem = "";
            reply.inspectionCloseUp = "";
            reply.confrontOptions = new ConfrontOptionRow[0];
            reply.canConfront = false;
            if (!reply.inspectionOpen) return;
            var inspected = inspection.currentInspectingItem;
            reply.inspectingItem = inspected.GetDisplayName(true);
            reply.inspectionCloseUp = CloseUp(inspected);
            reply.confrontOptions = ConfrontOptions(inspection);
            reply.canConfront = reply.confrontOptions.Length > 0 && reply.hasCustomer && !InspectionUIManager.IsConfrontLocked();
        }

        /// <summary>The claims the negotiation tablet lists for the item, plus the notebook's discoveries.</summary>
        private static FeatureRow[] Features(GameItem item)
        {
            var rows = new List<FeatureRow>();
            for (int i = 0; i < item.itemFeatures.Count; i++)
            {
                var feature = item.itemFeatures[i];
                if (feature == null || feature.isDisabled) continue;
                bool onTablet = feature.IsInitiallyShown() && (!feature.GetPublicHidden() || feature.IsExposed());
                bool discovered = feature.IsFeatureDiscovered();
                if (!onTablet && !discovered) continue;
                rows.Add(new FeatureRow
                {
                    featureId = i + 1,
                    section = !onTablet ? "notebook_only" : Section(feature.GetValueStage()),
                    claim = onTablet ? Plain(feature.IsExposed() ? feature.GetExposedString() : feature.GetPublicDisplay()).TrimStart('-').Trim() : "",
                    exposed = feature.IsExposed(),
                    discovered = discovered,
                    notebook = discovered ? Plain(feature.GetActualDisplay()).TrimStart('-').Trim() : "",
                });
            }
            return rows.ToArray();
        }

        private static string Section(ItemFeature.ValueStage stage)
        {
            switch (stage)
            {
                case ItemFeature.ValueStage.Innate: return "condition";
                case ItemFeature.ValueStage.Market: return "market";
                case ItemFeature.ValueStage.Final: return "bargain";
                default: return stage.ToString().ToLowerInvariant();
            }
        }

        // ---- Weigh and expose ------------------------------------------------------------------

        internal static bool Weigh(BridgeReply reply, PlayerStore store)
        {
            if (!reply.canWeighItem)
            { reply.message = "Put exactly one item that has a weight claim on the scale (Back counter) first."; return false; }
            var weight = store.currentNegociatedItem.FindItemFeatureByCategory("weight");
            // Some shop scenes have a working Back counter without a StoreScale component.
            // DiscoverFeature is the game's own action inside StoreScale.OnClick.
            try
            {
                if (StoreScale.Instance != null) StoreScale.Instance.OnClick();
                else weight.DiscoverFeature();
            }
            catch (NullReferenceException)
            {
                // The game records the discovery before notifying the optional notebook UI.
                if (!weight.IsFeatureDiscovered()) throw;
            }
            reply.message = weight.IsFeatureDiscovered()
                ? "Weighed the item; the notebook now has its real weight: " + Plain(weight.GetActualDisplay()).TrimStart('-').Trim()
                : "The game did not record a weight.";
            return weight.IsFeatureDiscovered();
        }

        /// <summary>
        /// Uses a notebook discovery, the newspaper, or the scale on one of the tablet's claims, the way
        /// selecting it and then clicking the claim does. A wrong tool only plays the "no match" sound.
        /// </summary>
        internal static bool Expose(BridgeRequest request, BridgeReply reply, PlayerStore store)
        {
            var item = reply.hasCustomer ? store.currentNegociatedItem : null;
            if (item == null || item.uniqueId != request.featureItemId)
            { reply.message = "The item on the scale changed. Read the live shop again."; return false; }
            if (InspectionUIManager.IsConfrontLocked() || NegociationUIManager.Instance == null)
            { reply.message = "Trading is locked right now."; return false; }
            int index = request.featureId - 1;
            if (index < 0 || index >= item.itemFeatures.Count || Array.Find(reply.negotiatedItemFeatures, row => row.featureId == request.featureId) == null)
            { reply.message = "Choose a featureId from negotiatedItemFeatures."; return false; }
            var feature = item.itemFeatures[index];
            if (feature.IsExposed()) { reply.message = "That claim is already exposed."; return false; }
            if (!feature.CanExposeFeature()) { reply.message = "There is no customer to confront."; return false; }

            bool match;
            switch (request.exposeTool)
            {
                case "notebook":
                    if (!feature.IsFeatureDiscovered())
                    { reply.message = "The notebook has nothing on that claim yet. Inspect, weigh, or test the item first."; return false; }
                    match = true;
                    break;
                case "newspaper": match = feature.GetToolNeeded() == "NEWS"; break;
                case "scale": match = feature.GetToolNeeded() == ItemFeature.NEGO_TOOL_SCALE; break;
                default: reply.message = "Use the notebook, newspaper, or scale."; return false;
            }
            if (!match)
            {
                if (EmporiumAudioPlayer.Instance != null) EmporiumAudioPlayer.Instance.PlayUnMatched();
                reply.message = "That does not disprove this claim. Nothing changed.";
                return true;
            }

            long before = item.GetNegociatedValue();
            if (EmporiumAudioPlayer.Instance != null) EmporiumAudioPlayer.Instance.PlayMatched();
            // A claim on the tablet goes through ItemFeatureUI.ExposeFeature (some categories open a
            // confrontation dialogue); a hidden one found in the notebook is exposed directly.
            bool shownOnTablet = feature.IsInitiallyShown() && !feature.GetPublicHidden();
            Dialogue dialog = shownOnTablet && HasExposeDialog(feature.category) ? feature.GetExposeDialog() : null;
            if (dialog != null) DialogUIManager.Instance.StartDialogue(dialog);
            else feature.ExposeFeature();
            NegociationUIManager.Instance.RefreshUI();
            long after = item.GetNegociatedValue();
            reply.message = dialog != null
                ? "Confronted the customer about that claim. Advance the dialogue to see how they respond."
                : "Exposed the claim" + (after != before ? ": the price went from " + before + " to " + after + "." : ".");
            return true;
        }

        private static bool HasExposeDialog(string category)
        {
            return category == "DURABILITY_TAG" || category == "CATEGORY_WATER_PURITY" || category == "CATEGORY_CHEMICAL_PURITY";
        }

        // ---- Close-up inspection and confronting --------------------------------------------

        internal static bool Inspect(GameItem item, BridgeReply reply)
        {
            var inspection = InspectionUIManager.Instance;
            if (inspection == null) { reply.message = "The inspection view is unavailable."; return false; }
            if (!IsInspectable(item))
            { reply.message = "That item has no close-up. Its tooltip (details) shows what the game shows."; return false; }
            inspection.OnInspectItem(item);
            reply.message = "Opened the close-up. Read inspectionCloseUp and confrontOptions in the reply.";
            return true;
        }

        internal static bool Confront(BridgeRequest request, BridgeReply reply)
        {
            var inspection = InspectionUIManager.Instance;
            if (!reply.inspectionOpen) { reply.message = "Inspect a customer's item first."; return false; }
            if (!reply.canConfront) { reply.message = "You cannot confront the customer about this item right now."; return false; }
            var toggles = Toggles(inspection);
            int index = request.choiceId - 1;
            if (index < 0 || index >= toggles.Length || toggles[index] == null || !toggles[index].gameObject.activeSelf)
            { reply.message = "Choose an optionId from confrontOptions."; return false; }
            inspection.ResetAllConfrontToggle();
            toggles[index].isOn = true;
            inspection.OnConfront();
            reply.message = "Confronted the customer. Advance the dialogue to see whether you were right.";
            return true;
        }

        internal static bool CloseInspection(BridgeReply reply)
        {
            if (!reply.inspectionOpen) { reply.message = "The close-up is not open."; return false; }
            InspectionUIManager.Instance.CloseUI();
            reply.message = "Closed the close-up.";
            return true;
        }

        /// <summary>
        /// The customer is paying for an appraisal of their item: quote a value. The game judges how
        /// close it is to the true value; a quote that is far off is refused and tries their patience.
        /// </summary>
        internal static bool Appraise(GameItem item, BridgeRequest request, BridgeReply reply, PlayerStore store)
        {
            var customer = store.currentClientInstance == null ? null : store.currentClientInstance.GetClientBlueprint();
            var inspection = InspectionUIManager.Instance;
            if (customer == null || customer.clientIntent != StoreClient.ClientIntent.APPRAISAL_SERVICE || inspection == null)
            { reply.message = "The current customer is not asking for an appraisal."; return false; }
            if (item == null || !item.IsTag("APPRAISAL_ITEM")) { reply.message = "Choose the item the customer wants appraised."; return false; }
            if (request.estimate < 1) { reply.message = "Quote a positive value."; return false; }
            int cash = store.playerCash;
            inspection.OnInspectItem(item);
            int estimate = request.estimate;
            item.ModifyTag("APPRAISAL_DEFAULT_VALUE", delegate(TagState state) { state.Enable().SetInt(estimate); }, false);
            inspection.apprisalServiceInputField.text = estimate.ToString();
            inspection.OnAppraisalServiceEstimated();
            reply.message = store.playerCash > cash
                ? "The customer accepted the appraisal and paid " + (store.playerCash - cash) + " credits. A slip with the true value is on the counter."
                : "The customer did not accept that value. Advance the dialogue: they say whether it was too high or too low.";
            return true;
        }

        private static Toggle[] Toggles(InspectionUIManager inspection)
        {
            return new[] { inspection.toggle1, inspection.toggle2, inspection.toggle3, inspection.toggle4, inspection.toggle5 };
        }

        private static ConfrontOptionRow[] ConfrontOptions(InspectionUIManager inspection)
        {
            var rows = new List<ConfrontOptionRow>();
            if (inspection.confrontPanel == null || !inspection.confrontPanel.activeSelf) return rows.ToArray();
            var toggles = Toggles(inspection);
            for (int i = 0; i < toggles.Length; i++)
            {
                var toggle = toggles[i];
                if (toggle == null || !toggle.gameObject.activeSelf) continue;
                var label = toggle.transform.childCount > 1 ? toggle.transform.GetChild(1).GetComponent<TMPro.TextMeshProUGUI>() : null;
                rows.Add(new ConfrontOptionRow { optionId = i + 1, label = label == null ? "" : Plain(label.text) });
            }
            return rows.ToArray();
        }

        /// <summary>
        /// What the close-up shows, part by part, compared with the standard (genuine) design a player
        /// learns to recognise. It does not say whether the item is counterfeit.
        /// </summary>
        internal static string CloseUp(GameItem item)
        {
            var parts = new List<string>();
            if (item.IsTag("CIGARETTE_TAG"))
            {
                parts.Add(Part("Seal", Int(item, "CIGARETTE_SEAL")));
                parts.Add(Part("Lettering", Int(item, "CIGARETTE_LETTERING")));
                parts.Add(Part("Logo", Int(item, "CIGARETTE_LOGO")));
                parts.Add(Part("Box colour", Int(item, "CIGARETTE_BOX")));
            }
            if (item.IsTag("FOOD_STAMP_TAG"))
            {
                parts.Add("Printed amount: " + Int(item, "STAMP_AMOUNT") + " credits");
                parts.Add(Part("Seal", Int(item, "STAMP_SEAL")));
                parts.Add(Part("Lettering", Int(item, "STAMP_LETTERING")));
                parts.Add(Part("Logo", Int(item, "STAMP_LOGO")));
                parts.Add(Part("Chip", Int(item, "STAMP_CHIP")));
            }
            if (item.IsTag("INS_INJECTOR_TAG"))
            {
                parts.Add(Part("Indicator display", Int(item, "INJECTOR_INDICATOR")));
                int body = Int(item, "INJECTOR_BODY");
                parts.Add(body == 0 ? "Body: intact" : body == -1 ? "Body: not shown" : "Body: damaged (variant " + body + ")");
                int colour = Int(item, "INJECTOR_COLOR");
                parts.Add(colour == -1 ? "Colour: standard" : "Colour: variant " + colour + " (differs from the standard colour)");
                parts.Add("Company: " + Str(item, "INJECTOR_COMPANY"));
                parts.Add("Model: " + Str(item, "INJECTOR_MODEL"));
                parts.Add("Serial: " + Str(item, "INJECTOR_SERIAL"));
            }
            if (item.IsTag("PLASMA_CELL_TAG"))
            {
                parts.Add("Colour: " + Words(Str(item, "PLASMA_COLOR")));
                var casing = new List<string>();
                foreach (string tag in new[] { "PLASMA_CASING_CONDITION_CRACK", "PLASMA_CASING_CONDITION_WEAR", "PLASMA_CASING_CONDITION_UNCOVERED", "PLASMA_CASING_CONDITION_REINFORCED" })
                {
                    string value = Words(Str(item, tag));
                    if (value.Length > 0 && value != "none") casing.Add(value);
                }
                parts.Add("Casing: " + (casing.Count == 0 ? "no marks" : string.Join(", ", casing.ToArray())));
                parts.Add("Seal: " + Words(Str(item, "PLASMA_SEAL")));
            }
            if (item.IsTag("HAND_TAG"))
            {
                parts.Add("Material: " + Words(Str(item, "HAND_MATERIAL")));
                parts.Add("Condition: " + Words(Str(item, "HAND_CONDITION")));
                string marking = Str(item, "HAND_INTERFACE_MARKING") == "SYMBOL" ? " (symbol marking)" : " (full marking)";
                parts.Add("Interface: " + Words(Str(item, "HAND_INTERFACE")) + marking);
                var addons = new List<string>();
                if (Str(item, "HAND_ADDON_ARMORED") == "ARMORED") addons.Add("armoured");
                if (Str(item, "HAND_ADDON_BLADED") == "BLADED") addons.Add("bladed");
                parts.Add("Add-ons: " + (addons.Count == 0 ? "none" : string.Join(", ", addons.ToArray())));
            }
            if (item.IsTag("BERRY_TAG"))
            {
                int condition = Int(item, "BERRY_CONDITION_INT");
                int variant = Int(item, "BERRY_VISUAL_VARIANT_INT");
                string look = condition == -2 ? "moldy" : condition == -1 ? (variant == 2 ? "overripe" : "underripe") : condition == 2 ? "small" : "normal";
                parts.Add("Berry: " + look);
            }
            if (item.IsTag("RIBWICH_TAG"))
            {
                parts.Add("Meat: " + (Int(item, "RIBWICH_MEAT_TAG") == 1 ? "double (no top bun or pickles)" : "single"));
                parts.Add(Part("Bun", Int(item, "RIBWICH_BUN_TAG")));
                parts.Add(Part("Wrap", Int(item, "RIBWICH_WRAP_TAG")));
                parts.Add(Part("Pickles", Int(item, "RIBWICH_PICKLES_TAG")));
                parts.Add(Part("Davre logo", Int(item, "RIBWICH_DAVRE_LOGO_TAG")));
                parts.Add(Part("Ribwich logo", Int(item, "RIBWICH_RIBWICH_LOGO_TAG")));
                parts.Add("Barcode: " + (Int(item, "RIBWICH_PRODUCTION_TAG") == 0 ? "printed, " : "not printed, ") +
                    "production " + Int(item, "RIBWICH_PRODUCTION_MONTH_TAG") + "/" + Int(item, "RIBWICH_PRODUCTION_YEAR_TAG"));
                parts.Add("Facility stamp: " + (Int(item, "RIBWICH_FACILITY_TAG") == 0 ? "shown" : "missing") + ", #" + Int(item, "RIBWICH_FACILITY_NUMBER_TAG"));
            }
            if (parts.Count == 0) parts.Add("See the item's details; this close-up has nothing to compare.");
            return string.Join("\n", parts.ToArray());
        }

        private static string Part(string name, int variant)
        {
            if (variant == -1) return name + ": none";
            if (variant == 0) return name + ": standard design";
            return name + ": variant " + variant + " (differs from the standard design)";
        }

        /// <summary>A tag's visual descriptor in plain words: GOLD_PLATED becomes "gold plated", empty becomes "none".</summary>
        private static string Words(string value)
        {
            return string.IsNullOrEmpty(value) ? "none" : value.Replace('_', ' ').ToLowerInvariant();
        }

        private static int Int(GameItem item, string tag)
        {
            return item.IsTag(tag) ? item.GetTagReadonly(tag).GetInt() : -1;
        }

        private static string Str(GameItem item, string tag)
        {
            return item.IsTag(tag) ? item.GetTagReadonly(tag).GetString() ?? "" : "";
        }
    }

    [Serializable]
    internal sealed class FeatureRow
    {
        public int featureId;
        public string section;
        public string claim;
        public bool exposed;
        public bool discovered;
        public string notebook;
    }

    [Serializable]
    internal sealed class ConfrontOptionRow
    {
        public int optionId;
        public string label;
    }
}
