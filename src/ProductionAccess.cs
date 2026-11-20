using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // REV13 machinery panels and ordinary player tooltips. No production callback is invoked here.
    internal sealed class ProductionAccess
    {
        private readonly ItemSurface items;
        private readonly WorkbenchAccess bench;
        private readonly HashSet<GameItem> outputFixtures = new HashSet<GameItem>();
        internal ProductionAccess(ItemSurface items, WorkbenchAccess bench) { this.items = items; this.bench = bench; }
        private GameItem Resolve(JObject args)
        {
            string id = (string)args["item_id"];
            if (args["item_token"] != null) return items.Resolve(id, (string)args["item_token"]);
            var item = items.StoredItems.Select(p => p.Key).FirstOrDefault(i => items.Identity(i) == id);
            if (item == null || GeneralHelper.IsDisplayOnly(item)) throw new InvalidOperationException("item_not_in_current_player_inventory");
            return item;
        }
        private string Text(GameItem item)
        { var element = item as GameItemElement; return element != null && element.HasTooltip() ? element.GetTooltip().nakedText : null; }
        internal JObject Catalog()
        {
            return new JObject { ["machines"] = new JArray(
                Entry("recharger", "normal_nightly_cycle_store_power"), Entry("powerblock", "normal_early_nightly_cycle_native_adjacency"),
                Entry("water_purifier", "normal_nightly_cycle"), Entry("moisture_farm", "normal_nightly_cycle"),
                Entry("furnace", "normal_nightly_cycle"), Entry("desequencer", "normal_nightly_cycle"),
                Entry("printer", "normal_nightly_cycle"), Entry("bottle_printer", "native_machine_button"),
                Entry("fridge", "native_one_second_cooling_and_normal_nightly_cycle"),
                Entry("vending_machine", "normal_regular_nightly_cycle_cash_stored"), Entry("vending_fountain", "normal_late_nightly_cycle_cash_stored"),
                Entry("hydroponic", "normal_nightly_cycle"), Entry("wine_bottle", "native_ferment_button_then_normal_nightly_cycle"), Entry("wine_rack", "normal_nightly_aging_cycle"),
                Entry("blender", "native_machine_button"), Entry("heating_plate", "native_one_second_temperature_control"),
                Entry("evaporator", "normal_nightly_cycle"), Entry("chem_finisher", "native_recipe_picker_and_machine_button"),
                Entry("animal_cage", "normal_nightly_husbandry"), Entry("livestock_feed_dispenser", "native_feed_button_and_normal_nightly_feeding"),
                Entry("ras", "normal_nightly_aquaculture"), Entry("auto_butcher", "native_manual_or_normal_nightly_host_cycle"),
                Entry("vacuum_robot", "native_activate_or_normal_late_nightly_cleanup_no_battery_required"),
                Entry("plant_dna_manipulator", "normal_nightly_cycle")),
                ["controls"] = "current_action_execute_revalidates_visible_reachable_native_widget",
                ["inspection"] = "owned_storage_continuous_current_nonowned_exposed_only",
                ["validation_scope"] = "see_per_domain_validation_reports_catalog_is_not_runtime_acceptance_or_all_recipe_coverage" };
        }
        private static JObject Entry(string id, string mode) { return new JObject { ["identifier"] = id, ["drive"] = mode }; }
        private static IEnumerable<GameInventory> PanelInventories(IEnumerable<GraphNodeStorage> roots)
        {
            var seen = new HashSet<GraphNodeStorage>();
            var pending = new Stack<GraphNodeStorage>(roots);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (node == null || !seen.Add(node)) continue;
                if (node is GameInventory inventory) { yield return inventory; continue; }
                // Layout wrappers can contain intake slots. Stop at inventories so this
                // never descends into an item's contents or another machine's panels.
                if (node is GameItem || node is PixelWindow) continue;
                foreach (var child in node.children) pending.Push(child);
            }
        }
        private JObject PowerItem(GameItem item)
        {
            string text = Text(item);
            var match = Regex.Match(text ?? "", @"\((\d+)/(\d+(?:\.\d+)?)kJ\)");
            var result = new JObject { ["item_id"] = items.Identity(item), ["text"] = text,
                ["source"] = "ordinary_native_tooltip", ["energy_kj"] = match.Success ? JToken.Parse(match.Groups[1].Value) : null,
                ["capacity_kj"] = match.Success ? JToken.Parse(match.Groups[2].Value) : null };
            if (CurrentConverterHelper.IsCurrentConverter(item))
            {
                result["on"] = CurrentConverterHelper.IsOn(item); result["credits_per_kj"] = CurrentConverterHelper.GetRate(item);
                result["blackout"] = CurrentConverterHelper.IsBlackedOut();
                result["night_service_active"] = CurrentConverterHelper.IsServiceActive();
                result["source"] = "native_converter_tooltip_and_current_service_predicates";
            }
            return result;
        }
        internal JObject Power(JObject args)
        {
            var item = Resolve(args);
            if (!item.IsTag(PowerHelper.POWER_SOURCE_ITEM_TAG) && item.identifier != "powerblock")
                throw new InvalidOperationException("not_power_source_or_powerblock");
            var result = PowerItem(item); result["store_power_on"] = PlayerStore.Instance.isPowerOn;
            result["blackout_event_active"] = StoreStation.Instance.storeEventManager.IsBlackoutEventActive();
            result["blackout_affects_player"] = StoreStation.Instance.storeEventManager.IsPlayerAffectedByBlackout();
            if (item.identifier == "powerblock")
            {
                var known = new HashSet<GameItem>(items.StoredItems.Select(p => p.Key));
                result["adjacent_items"] = new JArray(item.FindAdjacentType<GameItem>().Where(known.Contains).Select(i =>
                    new JObject { ["item_id"] = items.Identity(i), ["container_id"] = items.ContainerIdentity(i.parentInventory),
                        ["has_rechargeable_machine_slot"] = i.IsTag(MachineHelper.MACHINE_RECHARGABLE_TAG),
                        ["power_source"] = i.IsTag(PowerHelper.POWER_SOURCE_ITEM_TAG) }));
                result["adjacency_source"] = "native_FindAdjacentType_same_storage_graph_not_screen_coordinates";
            }
            return result;
        }
        internal JObject Inspect(JObject args)
        {
            var item = Resolve(args);
            var row = item.contentWindow?.childElement as MachineryPanelRow;
            if (row == null && item.identifier != "powerblock") throw new InvalidOperationException("native_machinery_panels_required");
            var slots = new JArray(); var panels = new JArray(); var checks = new JArray();
            if (row != null)
                for (int p = 0; p < row.Panels.Count; p++)
                {
                    var panel = row.Panels[p]; var storage = new List<GraphNodeStorage>(); panel.CollectStorage(storage);
                    panels.Add(new JObject { ["panel_index"] = p, ["native_role"] = panel.role, ["hidden"] = panel.isHidden });
                    foreach (var inv in PanelInventories(storage))
                    {
                        string id = items.ContainerIdentity(inv);
                        var stored = items.StoredContainers.FirstOrDefault(c => c.Key == id).Value;
                        if (stored == null) continue; // In particular, never traverse a locked container's contents.
                        string role = panel.role == "module" ? "modules" : item.identifier == "water_purifier" && panel.role == "container" ? "water_container" : panel.role;
                        slots.Add(new JObject { ["container_id"] = id, ["kind"] = inv is GameGridInventory ? "grid" : "slot",
                            ["panel_index"] = p, ["native_role"] = panel.role, ["role"] = role,
                            ["members"] = stored["members"].DeepClone(), ["content_complete"] = stored["content_complete"],
                            ["action_exposed"] = stored["action_exposed"] });
                        if (panel.role == "input" || panel.role == "chip" || panel.role == "container")
                            checks.Add(new JObject { ["check"] = panel.role + "_present", ["value"] = inv.childItems.Count > 0 });
                        if (panel.role == "power")
                        {
                            var battery = inv.childItems.FirstOrDefault();
                            checks.Add(new JObject { ["check"] = "power_source_present", ["value"] = battery != null });
                            if (battery != null && item.IsTag("machinery_drawn_power"))
                                checks.Add(new JObject { ["check"] = "native_can_supply_whole_cycle", ["value"] = PowerHelper.CanDrawPowerSource(battery, MachineryHelper.GetMachinePowerUsage(item)) });
                        }
                    }
                }
            if (item.identifier == "printer" && row != null)
            {
                var chipStorage = new List<GraphNodeStorage>(); var inputStorage = new List<GraphNodeStorage>();
                row.Panels.FirstOrDefault(p => p.role == "chip")?.CollectStorage(chipStorage);
                row.Panels.FirstOrDefault(p => p.role == "input")?.CollectStorage(inputStorage);
                var chip = chipStorage.OfType<GameInventory>().SelectMany(i => i.childItems).FirstOrDefault();
                var input = inputStorage.OfType<GameInventory>().FirstOrDefault();
                if (chip != null && input != null && !LockHelper.IsCurrentlyLocked(item))
                {
                    checks.Add(new JObject { ["check"] = "native_recipe_machine_requirements", ["value"] = MachineProgressHelper.CanStart(chip, item) });
                    checks.Add(new JObject { ["check"] = "native_recipe_materials_present", ["value"] = MachineProgressHelper.HasRequiredAdditionalItems(chip, input.childItems) });
                }
            }
            var controls = new JArray(); var displayed = new JArray();
            if (item.contentWindow != null && item.contentWindow.IsVisible())
                foreach (var node in item.contentWindow.handler.GetComponentsInChildren<TreeNodeRender>())
                {
                    if (!PlayerSurface.Visible(node) || node.FindParentWindow() != item.contentWindow) continue;
                    var button = node.element as MachineryButton;
                    if (button != null && !button.isHidden)
                        controls.Add(new JObject { ["action_id"] = "machine_button:" + node.GetInstanceID(), ["text"] = button.text,
                            ["description"] = button.description, ["disabled"] = button.isDisabled, ["requires_hold"] = button.requiresHold,
                            ["available"] = !button.isDisabled && !button.requiresHold && bench.Reachable(node) });
                    var text = node.element as MachineryText;
                    if (text != null) displayed.Add(new JObject { ["text"] = text.GetText(), ["source"] = "current_native_machine_text" });
                    var progress = node.element as MachineryProgressBar;
                    if (progress != null) displayed.Add(new JObject { ["progress_fraction"] = progress.value, ["source"] = "current_native_progress_bar" });
                }
            var power = row?.Panels.FirstOrDefault(p => p.role == "power"); var powerStorage = new List<GraphNodeStorage>();
            power?.CollectStorage(powerStorage);
            var source = LockHelper.IsCurrentlyLocked(item) || item.contentWindow?.isLocked == true ? null :
                powerStorage.OfType<GameInventory>().SelectMany(i => i.childItems).FirstOrDefault();
            return new JObject { ["item_id"] = items.Identity(item), ["text"] = Text(item), ["containers"] = slots, ["panels"] = panels,
                ["controls"] = controls, ["displayed_status"] = displayed, ["condition_checks"] = checks,
                ["power_source"] = source == null ? null : PowerItem(source), ["store_power_on"] = PlayerStore.Instance.isPowerOn,
                ["window_open"] = item.contentWindow != null && item.contentWindow.IsVisible(),
                ["source"] = "ordinary_native_tooltip_and_current_known_machinery_storage",
                ["start_policy"] = "use_current_native_controls_or_normal_nightly_cycle",
                ["checks_complete"] = false, ["checks_note"] = "inventory_and_power_facts_only_not_a_universal_ready_or_future_outcome" };
        }
        internal JObject Prepare(JObject args)
        {
            var item = items.Resolve((string)args["item_id"], null);
            if (!GeneralHelper.IsItemEffectivelyOwned(item)) throw new InvalidOperationException("fixture_requires_owned_item");
            string scenario = (string)args["scenario"] ?? "battery_energy";
            if (scenario == "block_output" || scenario == "release_output")
            {
                if (item.identifier != "furnace" && item.identifier != "printer") throw new InvalidOperationException("fixture_output_machine_not_supported");
                var row = item.contentWindow?.childElement as MachineryPanelRow;
                var nodes = new List<GraphNodeStorage>(); row?.Panels.FirstOrDefault(p => p.role == "output")?.CollectStorage(nodes);
                var grid = nodes.OfType<GameGridInventory>().Single();
                items.ValidateContainer(items.ContainerIdentity(grid), null);
                if (scenario == "block_output" && grid.childItems.Count != 0) throw new InvalidOperationException("fixture_requires_empty_output");
                OperationBoundary.Touch(); int count = 0;
                if (scenario == "release_output")
                {
                    foreach (var fixture in grid.childItems.Where(outputFixtures.Contains).ToArray())
                    { outputFixtures.Remove(fixture); fixture.Destroy(); count++; }
                }
                else
                {
                    var rule = grid.mayInventoryAddItemFunc;
                    try
                    {
                        grid.mayInventoryAddItemFunc = (i, inv) => true;
                        for (int n = 0; n < 128; n++)
                        {
                            var blocker = DirectoryMaster.Item("postit"); ModHelper.SetItemOwnerShip(blocker, true);
                            if (!GraphUtils.CanAccept(grid, blocker)) { blocker.Destroy(); break; }
                            GraphUtils.TryAcceptAll(grid, blocker); outputFixtures.Add(blocker); count++;
                        }
                    }
                    finally { grid.mayInventoryAddItemFunc = rule; }
                }
                return new JObject { ["development_fixture"] = true, ["scenario"] = scenario, ["fixture_items"] = count,
                    ["production_performed"] = false, ["player_knowledge_granted"] = false };
            }
            if (scenario != "battery_energy") throw new ArgumentException("unknown_production_fixture_scenario");
            if (item.identifier != "energy_credit") throw new InvalidOperationException("fixture_requires_ordinary_energy_credit");
            int energy = (int)args["energy_kj"];
            if (energy < 0 || energy > 100) throw new ArgumentException("fixture_energy_0_to_100");
            OperationBoundary.Touch();
            item.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_ENERGY, s => s.SetInt(energy)); PowerHelper.UpdateEnergyCreditSprite(item);
            bench.Invalidate(item, "explicit_development_battery_fixture");
            return new JObject { ["development_fixture"] = true, ["item_id"] = items.Identity(item), ["energy_kj"] = energy,
                ["player_knowledge_granted"] = false, ["production_performed"] = false };
        }
    }
}
