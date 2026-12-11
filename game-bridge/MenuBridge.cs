using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// Main-menu actions: list saves, read new-game options, start a new game, and load a save.
    /// Mirrors what the game's own New Game and Load Game screens do, without their dialogs.
    /// </summary>
    internal sealed class MenuBridge
    {
        private const string DefaultScenario = "apprentice";
        private const string DefaultDifficulty = "normal";
        private const int MaxPerkPoints = 3;
        private const int BasePerkCount = 4;
        private const int MaxSaveRows = 50;
        /// <summary>A start that leaves the same menu up for this long has failed.</summary>
        private const float MenuStillUpSeconds = 10f;
        /// <summary>The longest a scene change into a shop is reported as loading.</summary>
        private const float LoadingSeconds = 60f;

        private float startRequestedAt = -1f;
        private MainMenuUIController startMenu;

        /// <summary>
        /// Whether a start or load requested through the bridge is still in progress. At the main
        /// menu that only holds while the menu the request was sent from is still up and briefly;
        /// a different menu means the game already left and came back.
        /// </summary>
        public bool IsLoading(MainMenuUIController menu, bool atMainMenu)
        {
            if (startRequestedAt < 0f) return false;
            float elapsed = Time.unscaledTime - startRequestedAt;
            if (atMainMenu) return ReferenceEquals(menu, startMenu) && elapsed < MenuStillUpSeconds;
            return elapsed < LoadingSeconds;
        }

        /// <summary>Called once the requested game has a live shop.</summary>
        public void LoadFinished()
        {
            startRequestedAt = -1f;
            startMenu = null;
        }

        public static bool Handles(string command)
        {
            return command == "list_saves" || command == "new_game_options" ||
                command == "new_game" || command == "load_slot";
        }

        /// <summary>Returns true when the game was asked to leave the menu for a shop.</summary>
        public bool Act(BridgeRequest request, BridgeReply reply, MainMenuUIController menu, bool atMainMenu)
        {
            if (!atMainMenu || menu == null || NewGameData.Instance == null)
            {
                reply.message = "Return to the main menu first.";
                return false;
            }
            if (request.command == "list_saves") { ListSaves(reply); return false; }
            if (request.command == "new_game_options") { ListOptions(reply); return false; }

            if (IsLoading(menu, true))
            {
                reply.message = "A game is already loading. Wait for get_live_shop to report a loaded shop.";
                return false;
            }
            bool started = request.command == "new_game" ? StartNew(request, reply, menu) : LoadSlot(request, reply, menu);
            if (started)
            {
                startRequestedAt = Time.unscaledTime;
                startMenu = menu;
                reply.gameLoading = true;
            }
            return started;
        }

        private static void ListSaves(BridgeReply reply)
        {
            SaveUIManager.InvalidateCache();
            var rows = new List<SaveSlotRow>();
            List<int> ids = SaveUIManager.GetOrderedSlotIds();
            foreach (int id in ids)
            {
                SavePreviewData preview = SaveUIManager.GetPreview(id);
                if (preview == null) continue;
                rows.Add(new SaveSlotRow
                {
                    slot = id,
                    name = preview.GetDisplayName() ?? "",
                    scenarioId = StartingScenario.ResolveId(preview.startType, preview.startScenarioId) ?? "",
                    day = preview.dayCount,
                    credits = preview.credit,
                    lastSaved = preview.lastSaveDateTime.ToString("yyyy-MM-dd HH:mm:ss"),
                    version = preview.version ?? "",
                    fileExists = File.Exists(SaveFiles.AbsolutePath(SaveFiles.Slot(id))),
                });
                if (rows.Count >= MaxSaveRows) break;
            }
            reply.saveSlots = rows.ToArray();
            reply.ok = true;
            reply.message = rows.Count == 0 ? "There are no saves." :
                "Listed " + rows.Count + (ids.Count > rows.Count ? " of " + ids.Count : "") + " saves, most recent first.";
        }

        // The player sets Custom (House Rules) on the game's own settings screen; the tools cannot.
        private static bool IsCustomDifficulty(string id)
        {
            return string.Equals(id, "custom", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFirstRun()
        {
            return SaveFiles.IndexLoad("totalRunCount", 0) == 0;
        }

        private static List<StartingPerk> AllPerks()
        {
            if (StartingPerkList.Perks == null) StartingPerkList.InitStartingPerk();
            return StartingPerkList.Perks ?? new List<StartingPerk>();
        }

        private static void ListOptions(BridgeReply reply)
        {
            var scenarios = new List<ScenarioRow>();
            foreach (StartingScenario s in StartingScenario.GetVisible())
            {
                scenarios.Add(new ScenarioRow
                {
                    scenarioId = s.id,
                    name = s.GetTitle(),
                    tag = s.GetTag(),
                    canStart = s.CanStart(),
                    skipsIntro = s.skipIntro,
                    modded = s.IsMod,
                });
            }
            var difficulties = new List<DifficultyRow>();
            foreach (Difficulty d in Difficulty.GetAll())
            {
                difficulties.Add(new DifficultyRow { difficultyId = d.id, name = d.GetTitle(), summary = d.GetSubtitle(), canStart = !IsCustomDifficulty(d.id) });
            }
            var perks = new List<PerkRow>();
            foreach (StartingPerk p in AllPerks())
            {
                perks.Add(new PerkRow
                {
                    perkId = p.id,
                    name = p.GetLocalizedDisplayName(),
                    description = p.GetLocalizedDescription(),
                    cost = p.cost,
                    extraSlots = p.maxSlot,
                    incompatibleWith = p.incompatiblePerks == null ? "" : string.Join(",", p.incompatiblePerks.ToArray()),
                });
            }
            reply.scenarios = scenarios.ToArray();
            reply.difficulties = difficulties.ToArray();
            reply.perks = perks.ToArray();
            reply.perksAllowed = !IsFirstRun();
            reply.maxPerkPoints = MaxPerkPoints;
            reply.basePerkCount = BasePerkCount;
            reply.ok = true;
            reply.message = reply.perksAllowed
                ? "Perk costs must total at most " + MaxPerkPoints + "; negative costs give points back."
                : "Starting perks unlock after the first run, so a new game must start without perks.";
        }

        private static bool StartNew(BridgeRequest request, BridgeReply reply, MainMenuUIController menu)
        {
            string scenarioId = string.IsNullOrEmpty(request.scenarioId) ? DefaultScenario : request.scenarioId;
            StartingScenario scenario = StartingScenario.Get(scenarioId);
            if (scenario == null || scenario.hidden)
            { reply.message = "Unknown starting scenario. Read get_new_game_options for valid IDs."; return false; }
            if (!scenario.CanStart())
            { reply.message = "That starting scenario is not available yet."; return false; }

            Difficulty difficulty = Difficulty.Get(string.IsNullOrEmpty(request.difficultyId) ? DefaultDifficulty : request.difficultyId);
            if (difficulty == null)
            { reply.message = "Unknown difficulty. Read get_new_game_options for valid IDs."; return false; }
            if (IsCustomDifficulty(difficulty.id))
            { reply.message = "The custom difficulty cannot be started from the tools. Ask the player to set up a Custom run in the game's own menu."; return false; }

            var chosen = new List<StartingPerk>();
            string[] perkIds = request.perkIds ?? new string[0];
            if (perkIds.Length > 0 && IsFirstRun())
            { reply.message = "Starting perks unlock after the first run. Start without perks."; return false; }
            List<StartingPerk> all = AllPerks();
            int points = 0, slots = BasePerkCount;
            foreach (string perkId in perkIds)
            {
                StartingPerk perk = all.Find(p => p.id == perkId);
                if (perk == null) { reply.message = "Unknown perk '" + perkId + "'. Read get_new_game_options."; return false; }
                if (chosen.Exists(p => p.id == perk.id)) { reply.message = "Perk '" + perkId + "' is listed twice."; return false; }
                StartingPerk clash = chosen.Find(p =>
                    (p.incompatiblePerks != null && p.incompatiblePerks.Contains(perk.id)) ||
                    (perk.incompatiblePerks != null && perk.incompatiblePerks.Contains(p.id)));
                if (clash != null) { reply.message = "Perk '" + perk.id + "' cannot be combined with '" + clash.id + "'."; return false; }
                chosen.Add(perk);
                points += perk.cost;
                slots += perk.maxSlot;
            }
            if (points > MaxPerkPoints)
            { reply.message = "Those perks cost " + points + " points; the limit is " + MaxPerkPoints + "."; return false; }
            if (chosen.Count > slots)
            { reply.message = "Too many perks: " + chosen.Count + " chosen, " + slots + " slots available."; return false; }

            NewGameData data = NewGameData.Instance;
            data.saveSlot = -1; // the game assigns a fresh slot, so no existing save is touched
            data.saveFile = null;
            data.isLoadFromMainMenu = false;
            data.startType = scenario.startType;
            data.startScenarioId = scenario.id;
            data.difficultyId = difficulty.id;
            data.hardMode = difficulty.IsAtLeast("hard");
            data.endlessMode = request.endless;
            data.skipIntro = scenario.skipIntro || request.skipIntro;
            data.startingPerks.Clear();
            data.startingPerks.AddRange(chosen);

            CloseMenuWindows(menu);
            // StartNewGameClick ORs these into skipIntro, so make them match the request.
            if (menu.skipIntroLock != null) menu.skipIntroLock.SetActive(scenario.skipIntro);
            if (menu.skipToggle != null) menu.skipToggle.isOn = data.skipIntro;
            menu.StartNewGameClick();

            reply.ok = true;
            reply.message = "Starting a new " + scenario.GetTitle() + " game on " + difficulty.GetTitle() +
                (chosen.Count > 0 ? " with " + chosen.Count + " perk(s)" : "") +
                (data.skipIntro ? ", skipping the intro" : "") + (data.endlessMode ? ", endless mode" : "") +
                ". Poll get_live_shop until it reports a loaded shop.";
            return true;
        }

        private static bool LoadSlot(BridgeRequest request, BridgeReply reply, MainMenuUIController menu)
        {
            SaveUIManager.InvalidateCache();
            SavePreviewData preview = request.slot < 0 ? null : SaveUIManager.GetPreview(request.slot);
            if (preview == null)
            { reply.message = "There is no save in that slot. Read list_save_slots for slot numbers."; return false; }
            if (!File.Exists(SaveFiles.AbsolutePath(SaveFiles.Slot(request.slot))))
            { reply.message = "The save file for that slot is missing."; return false; }

            NewGameData data = NewGameData.Instance;
            data.saveSlot = request.slot;
            data.saveFile = null;
            data.isLoadFromMainMenu = true;
            CloseMenuWindows(menu);
            menu.StartNewGameClick();

            reply.ok = true;
            reply.message = "Loading \"" + preview.GetDisplayName() + "\" (day " + preview.dayCount + "). Poll get_live_shop until it reports a loaded shop.";
            return true;
        }

        private static void CloseMenuWindows(MainMenuUIController menu)
        {
            // CloseWithoutReturning stops each step from reopening the previous one.
            if (NewGameDifficultyUI.IsOpen) NewGameDifficultyUI.CloseWithoutReturning();
            if (NewGamePerksUI.IsOpen) NewGamePerksUI.CloseWithoutReturning();
            NewGameSpecializationUI.Close();
            if (LoadGameUI.IsOpen) LoadGameUI.Close();
            if (menu.newGamePanel != null) menu.newGamePanel.SetActive(false);
        }
    }

    [Serializable]
    internal sealed class SaveSlotRow
    {
        public int slot;
        public string name;
        public string scenarioId;
        public int day;
        public int credits;
        public string lastSaved;
        public string version;
        public bool fileExists;
    }

    [Serializable]
    internal sealed class ScenarioRow
    {
        public string scenarioId;
        public string name;
        public string tag;
        public bool canStart;
        public bool skipsIntro;
        public bool modded;
    }

    [Serializable]
    internal sealed class DifficultyRow
    {
        public string difficultyId;
        public string name;
        public string summary;
        public bool canStart;
    }

    [Serializable]
    internal sealed class PerkRow
    {
        public string perkId;
        public string name;
        public string description;
        public int cost;
        public int extraSlots;
        public string incompatibleWith;
    }
}
