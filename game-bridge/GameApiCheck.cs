using System.Collections.Generic;
using System.Reflection;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// The bridge reads a few private game members by name. A game update can rename them, and the
    /// readers then fall back quietly (a bargain reported as refused, no ending ID, a plain tooltip).
    /// This check finds them once and every reply reports any that are missing in bridgeWarnings.
    /// Each lookup is a literal type and a literal name, which the game's mod scanner can follow.
    /// </summary>
    internal static class GameApiCheck
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private static string warnings;

        /// <summary>Empty when every member is present; otherwise a sentence naming what is missing.</summary>
        internal static string Warnings
        {
            get
            {
                if (warnings == null) warnings = Check();
                return warnings;
            }
        }

        private static string Check()
        {
            var missing = new List<string>();
            if (typeof(BargainUIManager).GetField("markupApplied", Private) == null) missing.Add("BargainUIManager.markupApplied");
            if (typeof(BargainUIManager).GetField("buyingDiscountApplied", Private) == null) missing.Add("BargainUIManager.buyingDiscountApplied");
            if (typeof(BargainUIManager).GetField("blackmailApplied", Private) == null) missing.Add("BargainUIManager.blackmailApplied");
            if (typeof(BargainUIManager).GetField("threatenApplied", Private) == null) missing.Add("BargainUIManager.threatenApplied");
            if (typeof(GameOverUIManager).GetField("endingId", Private) == null) missing.Add("GameOverUIManager.endingId");
            if (typeof(GameOverUIManager).GetField("canKeepPlaying", Private) == null) missing.Add("GameOverUIManager.canKeepPlaying");
            if (typeof(GameItemElement).GetMethod("GetTooltipBasic", Private) == null) missing.Add("GameItemElement.GetTooltipBasic()");
            return missing.Count == 0 ? "" :
                "This game version lacks " + string.Join(", ", missing.ToArray()) +
                ", which the bridge reads; bargain outcomes, ending details, or item tooltips may be wrong. Update the bridge for this game version.";
        }
    }
}
