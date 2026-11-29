using System.Reflection;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// The ending screen: which ending was reached, its text, and whether the game offers to keep
    /// playing (it does after buying the shop). Returning to the menu or continuing closes the run
    /// summary the same way its buttons do.
    /// </summary>
    internal static class RunEndBridge
    {
        private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        internal static void FillStatus(BridgeReply reply)
        {
            var ending = GameOverUIManager.Instance;
            reply.runEnded = ending != null && ending.IsShowing;
            reply.canReturnToMenu = reply.runEnded;
            reply.endingId = "";
            reply.endingReason = "";
            reply.endingDescription = "";
            reply.canContinuePlaying = false;
            if (!reply.runEnded) return;
            reply.endingId = Field<string>(ending, typeof(GameOverUIManager).GetField("endingId", Private)) ?? "";
            reply.endingReason = ending.reason == null ? "" : ending.reason.text.Trim();
            reply.endingDescription = ending.description == null ? "" : ending.description.text.Trim();
            reply.canContinuePlaying = Field<bool>(ending, typeof(GameOverUIManager).GetField("canKeepPlaying", Private));
        }

        internal static bool ReturnToMenu(BridgeReply reply)
        {
            if (!reply.canReturnToMenu) { reply.message = "The game is not on its ending screen."; return false; }
            RunSummaryUI.Close();
            GameOverUIManager.Instance.GoToMainMenu();
            reply.message = "Requested returning to the main menu. Check the live shop before loading another save.";
            return true;
        }

        internal static bool ContinuePlaying(BridgeReply reply)
        {
            if (!reply.runEnded) { reply.message = "The game is not on its ending screen."; return false; }
            if (!reply.canContinuePlaying) { reply.message = "This ending does not let the run continue."; return false; }
            RunSummaryUI.Close();
            GameOverUIManager.Instance.ContinuePlayClick();
            reply.message = "Continuing the run after the ending.";
            return true;
        }

        private static T Field<T>(object target, FieldInfo field)
        {
            return field == null ? default(T) : (T)field.GetValue(target);
        }
    }
}
