using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// The bridge reads a few private game members by name. A game update can rename them, and the
    /// readers then fall back quietly (a bargain reported as refused, no ending ID, a plain tooltip).
    /// This check finds them once and every reply reports any that are missing in bridgeWarnings,
    /// together with a note when the dialogue price table was not checked on the running game version.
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
                if (warnings != null) return warnings;
                // Every reply carries this text, error replies included. A type or overload changed by a game
                // update makes Check itself throw, which would otherwise leave every request unanswered.
                try { warnings = Check(); }
                catch (Exception error)
                {
                    warnings = "The bridge could not check this game version (" + error.GetType().Name +
                        "), so some replies may be wrong. Update the bridge for this game version.";
                }
                return warnings;
            }
        }

        // Not inlined, so a missing game type fails inside the caller's try block.
        [MethodImpl(MethodImplOptions.NoInlining)]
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
            string members = missing.Count == 0 ? "" :
                "This game version lacks " + string.Join(", ", missing.ToArray()) +
                ", which the bridge reads; bargain outcomes, ending details, or item tooltips may be wrong. Update the bridge for this game version.";
            string prices = DialoguePriceWarning();
            if (members.Length == 0) return prices;
            return prices.Length == 0 ? members : members + " " + prices;
        }

        /// <summary>Empty on the game version the dialogue price table was checked against.</summary>
        private static string DialoguePriceWarning()
        {
            if (CreditQuote.NamesVerified) return "";
            string running = CreditQuote.RunningGameVersion.Length == 0 ? "an unreported version" : CreditQuote.RunningGameVersion;
            return "The game is version " + running + ", but the bridge's dialogue prices were checked on game " +
                CreditQuote.VerifiedGameRelease + " (version " + CreditQuote.VerifiedGameVersion + "); dialogue choices it cannot price without that check report priceEffect unknown, " +
                "and dialogue_action refuses them. Rent and the property buyout are unaffected. Update the bridge for this game version.";
        }
    }
}
