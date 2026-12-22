namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// The game's shared Yes/No popup. It keeps the last popup's actions after it closes, so pressing a
    /// button when no popup is showing runs an old, unrelated action. No tool answers a popup, so an item
    /// action that opens one is declined and reported instead of being called done.
    /// </summary>
    internal static class ConfirmationGuard
    {
        /// <summary>A question is showing. A notice with only an OK button does not count: it asks nothing.</summary>
        internal static bool IsOpen
        {
            get
            {
                var ui = GenericConfirmationUIManager.Instance;
                return ui != null && ui.panel != null && ui.panel.activeSelf &&
                    ui.cancelButton != null && ui.cancelButton.activeSelf;
            }
        }

        /// <summary>Refuses an item action while the player still has a popup to answer.</summary>
        internal static bool Blocks(BridgeReply reply)
        {
            if (!IsOpen) return false;
            reply.message = "The game is waiting for an answer to a confirmation: \"" + Question() + "\". Answer it in the game first.";
            return true;
        }

        /// <summary>Answers No to a popup the action just opened. Returns false when there was none.</summary>
        internal static bool Decline(BridgeReply reply, string itemName)
        {
            if (!IsOpen) return false;
            string question = Question();
            GenericConfirmationUIManager.Instance.CancelButtonPressed();
            reply.message = "The game asked for confirmation before using " + itemName + ", and the bridge answered No: \"" + question +
                "\". Nothing was used. To strip a ruined machine, use dismantle_machine; otherwise the player can do this in the game.";
            return true;
        }

        private static string Question()
        {
            var body = GenericConfirmationUIManager.Instance.bodyTMP;
            return (ItemKnowledgeBridge.Plain(body == null ? null : body.text) ?? "").Replace("\n", " ").Trim();
        }
    }
}
