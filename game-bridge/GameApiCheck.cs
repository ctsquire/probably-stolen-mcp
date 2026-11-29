using System;
using System.Collections.Generic;
using System.Reflection;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// The bridge reads a few private game members by name. A game update can rename them, and the
    /// readers then fall back quietly (a bargain reported as refused, no ending ID, a plain tooltip).
    /// This check finds them once and every reply reports any that are missing in bridgeWarnings.
    /// </summary>
    internal static class GameApiCheck
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private static readonly KeyValuePair<Type, string>[] Fields =
        {
            new KeyValuePair<Type, string>(typeof(BargainUIManager), "markupApplied"),
            new KeyValuePair<Type, string>(typeof(BargainUIManager), "buyingDiscountApplied"),
            new KeyValuePair<Type, string>(typeof(BargainUIManager), "blackmailApplied"),
            new KeyValuePair<Type, string>(typeof(BargainUIManager), "threatenApplied"),
            new KeyValuePair<Type, string>(typeof(GameOverUIManager), "endingId"),
            new KeyValuePair<Type, string>(typeof(GameOverUIManager), "canKeepPlaying"),
        };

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
            foreach (var pair in Fields)
                if (pair.Key.GetField(pair.Value, Private) == null) missing.Add(pair.Key.Name + "." + pair.Value);
            if (typeof(GameItemElement).GetMethod("GetTooltipBasic", Private) == null) missing.Add("GameItemElement.GetTooltipBasic()");
            return missing.Count == 0 ? "" :
                "This game version lacks " + string.Join(", ", missing.ToArray()) +
                ", which the bridge reads; bargain outcomes, ending details, or item tooltips may be wrong. Update the bridge for this game version.";
        }
    }
}
