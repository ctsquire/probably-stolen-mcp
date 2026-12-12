using System;
using System.Collections.Generic;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// Game 1.0.1 machines: ruined machines, the Recycler, the Deconstructor and the Ammo Reloading Press.
    /// Their grids are ordinary inventories, so move_item loads and empties them and use_item_on_item applies
    /// tools to a ruined machine's parts. This adds what those tools cannot do: open a machine's window (a
    /// ruined machine only generates its parts the first time its window opens), read its state, and
    /// dismantle a ruined machine without the game's confirmation popup.
    /// </summary>
    internal sealed partial class InventoryBridge
    {
        internal void MachineAction(BridgeRequest request, BridgeReply reply, PlayerStore store)
        {
            if (snapshot == null || snapshot.Token != request.inventorySnapshot || reply.outingLocation.Length != 0)
            { reply.message = "Read the live shop inventory before choosing a machine."; return; }
            var source = snapshot.Items.Find(entry => entry.Id == request.itemId);
            if (source == null || MachineKind(source.Item).Length == 0 ||
                !Capture().Items.Exists(entry => ReferenceEquals(entry.Item, source.Item) && ReferenceEquals(entry.Container.Grid, source.Container.Grid)))
            { reply.message = "Choose an owned ruined machine, Recycler, Deconstructor or Ammo Reloading Press from the latest inventory."; return; }

            var machine = source.Item;
            var window = machine.contentWindow;
            if (window == null) { reply.message = "This machine has no window available."; return; }
            if (request.command != "inspect_machine")
            {
                if (store.lockAllFlag > 0 || store.lockAllInventoryFlag > 0 ||
                    (ItemMouseDragHandler.current != null && ItemMouseDragHandler.current.IsDraggingItem))
                { reply.message = "Finish the current interaction before opening or closing the machine."; return; }
                if (request.command == "open_machine")
                {
                    if (window.IsVisible()) window.ToFront(false);
                    else
                    {
                        window.SetTitle(source.Name);
                        window.Show();
                        machine.RestoreContentWindowPosition();
                    }
                }
                else if (window.IsVisible()) machine.CloseContentWindow(false);
                // Opening a ruined machine can create its parts, so the next listing gets new IDs.
                Invalidate();
            }

            reply.itemName = source.Name;
            reply.machineKind = MachineKind(machine);
            reply.machineWindowOpen = window.IsVisible();
            reply.machineStatus = DescribeMachine(machine, reply.machineKind);
            reply.ok = request.command == "inspect_machine" || reply.machineWindowOpen == (request.command == "open_machine");
            reply.message = !reply.ok ? "The game did not change the machine window as requested." :
                request.command == "inspect_machine" ? "Read the machine's state." :
                "The machine window is " + (reply.machineWindowOpen ? "open" : "closed") + ". List the inventory again for its grids and parts.";
        }

        internal void DismantleMachine(BridgeRequest request, BridgeReply reply, PlayerStore store)
        {
            if (snapshot == null || snapshot.Token != request.inventorySnapshot || reply.outingLocation.Length != 0)
            { reply.message = "Read the live shop inventory before dismantling."; return; }
            if (store.lockAllFlag > 0 || store.lockAllInventoryFlag > 0 ||
                (ItemMouseDragHandler.current != null && ItemMouseDragHandler.current.IsDraggingItem))
            { reply.message = "Finish the current interaction before dismantling."; return; }
            var tool = snapshot.Items.Find(entry => entry.Id == request.itemId);
            var target = snapshot.Items.Find(entry => entry.Id == request.targetItemId);
            if (tool == null || target == null || !IsRuinedMachine(target.Item))
            { reply.message = "Choose a dismantling tool and an owned ruined machine from the latest inventory."; return; }
            var live = Capture();
            if (!IsStillPresent(live, tool) || !IsStillPresent(live, target))
            { Invalidate(); reply.message = "One of the items changed. Read the live inventory again."; return; }
            var machine = target.Item;
            if (!RuinedMachineHelper.CanDismantleWith(tool.Item, machine))
            { reply.message = "The game does not allow dismantling " + target.Name + " with " + tool.Name + "."; return; }

            long leftover = RuinedMachineHelper.GetLeftoverValue(machine);
            bool sealedSection = RuinedMachineHelper.HasUnopenedSection(machine);
            reply.itemName = target.Name;
            reply.machineStatus = DescribeMachine(machine, "ruined_machine");
            // The game asks before destroying a sealed section or contents worth 50 credits or more.
            if ((sealedSection || leftover >= 50) && !request.acceptLoss)
            {
                reply.message = sealedSection
                    ? "A section of " + target.Name + " was never opened; dismantling destroys everything still inside. Pass acceptLoss to go ahead."
                    : target.Name + " still holds items worth about " + leftover + " credits, destroyed with it. Pass acceptLoss to go ahead.";
                return;
            }
            Invalidate();
            RuinedMachineHelper.Dismantle(machine, tool.Item);
            reply.ok = true;
            reply.message = "Dismantled " + target.Name + " with " + tool.Name + ". List the inventory again for the salvage.";
        }

        internal static string MachineKind(GameItem item)
        {
            if (item == null) return "";
            if (IsRuinedMachine(item)) return "ruined_machine";
            if (RecyclerHelper.IsRecycler(item)) return "recycler";
            if (DeconstructorHelper.IsDeconstructor(item)) return "deconstructor";
            if (AmmoPressHelper.IsPress(item)) return "ammo_press";
            return "";
        }

        private static string DescribeMachine(GameItem machine, string kind)
        {
            var lines = new List<string>();
            switch (kind)
            {
                case "ruined_machine":
                    lines.Add(RuinedMachineHelper.HasUnopenedSection(machine) ? "Has a section that was never opened." : "Every section has been opened.");
                    lines.Add("Contents worth about " + RuinedMachineHelper.GetLeftoverValue(machine) + " credits.");
                    var yield = new List<string>();
                    foreach (var part in RuinedMachineHelper.GetDismantleYield(machine)) yield.Add(part.Item2 + " x " + part.Item1);
                    if (yield.Count > 0) lines.Add("Dismantling yields " + string.Join(", ", yield.ToArray()) + ".");
                    break;
                case "recycler":
                    lines.Add("Breaks down up to " + RecyclerHelper.GetItemsPerNight(machine) + " items a night at " + RecyclerHelper.GetYieldPercent(machine) + "% yield.");
                    break;
                case "deconstructor":
                    lines.Add("Takes apart up to " + DeconstructorHelper.GetPartsPerNight(machine) + " parts a night at " + DeconstructorHelper.GetYieldPercent(machine) + "% yield.");
                    break;
                case "ammo_press":
                    lines.Add("Speed " + AmmoPressHelper.GetSpeed(machine) + ", power use " + AmmoPressHelper.GetPowerUse(machine) +
                        ", speed upgrades " + AmmoPressHelper.GetSpeedUpgrades(machine) + ", efficiency upgrades " + AmmoPressHelper.GetPowerUpgrades(machine) + ".");
                    if (AmmoPressHelper.IsWorking(machine))
                        lines.Add("Pressing a round: " + Percent(AmmoPressHelper.GetProgressRatio(machine)) + " done.");
                    else
                    {
                        // IsWorking is only set once a round starts overnight, so ask the game whether the loaded
                        // grids hold a round it can press, the same check it makes at night.
                        var grids = MachineGrids(machine);
                        AmmoPressHelper.Round round;
                        bool ready = grids.Count == AmmoPressRoles.Length &&
                            AmmoPressHelper.TryFindRound(grids[1], grids[2], grids[3], grids[4], out round);
                        lines.Add(ready
                            ? "Has what it needs to press a round overnight."
                            : "Cannot press a round yet: it needs a projectile, a casing of the same caliber, a Primer and Gunpowder.");
                    }
                    if (AmmoPressHelper.IsCleaning(machine))
                        lines.Add("Cleaning used casings: " + Percent(AmmoPressHelper.GetCleaningRatio(machine)) + " done.");
                    break;
            }
            if (kind != "ruined_machine")
                lines.Add(MachineHelper.CanPower(machine) ? "Powered." : "Not powered: put a charged battery in its battery slot.");
            return string.Join(" ", lines.ToArray());
        }

        // The order each machine creates its grids in (MachineAmmoPress.AmmoPress, MachineRecycler and
        // MachineDeconstructor CreateMachineInventoryWindow), which is the order they hang under the machine.
        private static readonly string[] AmmoPressRoles =
            { "battery", "projectiles", "gunpowder", "casings", "primers", "output", "used casings to clean", "cleaned casings" };
        private static readonly string[] BreakerRoles = { "battery", "module", "input", "output", "note" };

        /// <summary>The machine's own grids, in the order the game created them (checked in game 1.0.1.5).</summary>
        private static List<GameInventory> MachineGrids(GameItem machine)
        {
            // The grids hang under the machine's window node, not directly under the item, so walk the
            // machine's graph the way the inventory listing does and keep the grids that belong to it.
            var grids = new List<GameInventory>();
            foreach (var grid in GraphUtils.FindChildrenType<GameInventory>(machine, candidate => true, candidate => true))
                if (ReferenceEquals(grid.GetParentItem(), machine)) grids.Add(grid);
            return grids;
        }

        /// <summary>
        /// What a machine grid is for, such as "battery" or "input", so list_live_inventory can name it. The
        /// game gives these grids no identifier. Empty when the grid is not one of a known machine's own.
        /// </summary>
        internal static string MachineGridRole(GameItem owner, GameInventory grid)
        {
            string kind = MachineKind(owner);
            string[] roles = kind == "ammo_press" ? AmmoPressRoles : kind == "recycler" || kind == "deconstructor" ? BreakerRoles : null;
            if (roles == null) return "";
            var grids = MachineGrids(owner);
            int index = grids.IndexOf(grid);
            return grids.Count == roles.Length && index >= 0 ? roles[index] : "";
        }

        private static string Percent(float ratio)
        {
            return ((int)Math.Round(Math.Max(0f, Math.Min(1f, ratio)) * 100f)) + "%";
        }
    }
}
