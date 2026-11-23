using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    internal sealed class StorageOrganizer
    {
        private sealed class Plan
        {
            internal string Token, Container, ContainerToken, Mode;
            internal long StopEpoch;
            internal bool BigFirst, FromEnd, AutoRotate;
            internal Dictionary<GameItem, (int Count, int X, int Y, int Orientation, bool Flipped, bool Anchored)> Snapshot;
        }

        private const string Source = "native_inventory_sort_menu";
        private readonly ItemSurface items;
        private readonly LayoutAccess layout;
        private Plan plan;
        internal StorageOrganizer(ItemSurface items, LayoutAccess layout) { this.items = items; this.layout = layout; }

        internal static string Area(GameInventory inventory)
        {
            var store = EmporiumEntry.Instance;
            if (store == null || inventory == null) return null;
            if (inventory == store.invElement) return "main_warehouse";
            if (inventory == store.backInvinvElement) return "rear_storage";
            return null;
        }

        internal static string BayArea(GameItem owner, GameGridInventory grid, out int tab)
        {
            tab = 0;
            // Only the native stock-bay inventory or the native "storage" tab pages installed by expansion kits.
            if (owner == null || grid == null || !GeneralHelper.IsItemEffectivelyOwned(owner)) return null;
            string id = owner.identifier;
            if (id != "storage_bay" && id != "storage_bay_large" && id != "storage_bay_chem" && id != "storage_bay_gun") return null;
            var content = owner.contentWindow?.childElement;
            if (ReferenceEquals(content, grid)) return id;
            var tabs = (content as MachineryPanelRow)?.GetPanel("storage")?.content as MachineryTabs;
            if (tabs != null)
                for (int i = 0; i < tabs.count && i < 5; i++)
                    if (ReferenceEquals((tabs.GetPage(i) as MachineryIntake)?.content, grid)) { tab = i; return id; }
            return null;
        }

        private JObject Read(string container)
        {
            var row = layout.Capture(new JObject { ["container_id"] = container })["containers"].OfType<JObject>().Single();
            if ((string)row["kind"] != "grid" || (string)row["organization_area"] == null)
                throw new InvalidOperationException("unsupported_organization_area");
            return row;
        }

        private static string Availability(JObject row, GameGridInventory grid)
        {
            if (!(bool)row["action_exposed"]) return "open_or_expose_storage_area";
            if (!(bool)row["layout_complete"]) return "incomplete_inventory_observation";
            if (!InventorySortHelper.MaySort(grid)) return "native_sort_menu_unavailable";
            if (!InventorySortHelper.CanSort(grid)) return "native_sort_disabled";
            return "ready";
        }

        private static Dictionary<GameItem, (int Count, int X, int Y, int Orientation, bool Flipped, bool Anchored)> Snapshot(GameGridInventory grid)
            => grid.childItems.ToDictionary(item => item, item => (item.unitCount, item.modifiedShape.minX, item.modifiedShape.minY,
                item.modifiedShape.orientation, item.modifiedShape.flipped, ItemPinHelper.IsPinned(item) || DebrisHelper.IsDebris(item)));

        internal JObject Preview(JObject args, WorkbenchAccess workbench, long stateVersion, long stopEpoch)
        {
            if (args["container_id"]?.Type != JTokenType.String || String.IsNullOrEmpty((string)args["container_id"]) ||
                args.Properties().Any(p => p.Name != "container_id" && p.Name != "mode") ||
                (args.ContainsKey("mode") && args["mode"].Type != JTokenType.String))
                throw new ArgumentException("organization_preview_requires_container_id_and_optional_mode");
            string mode = (string)args["mode"] ?? "big_start";
            if (mode != "big_start" && mode != "small_start" && mode != "big_end" && mode != "small_end")
                throw new ArgumentException("invalid_native_sort_mode");
            plan = null;
            workbench.CheckInteraction();
            string container = (string)args["container_id"];
            var row = Read(container);
            var grid = (GameGridInventory)items.StoredInventory(container);
            string status = Availability(row, grid);
            bool autoRotate = EmporiumOption.SortAutoRotate;
            var answer = new JObject { ["container_id"] = container, ["area"] = row["organization_area"].DeepClone(),
                ["state_version"] = stateVersion, ["source"] = Source, ["mode"] = mode, ["auto_rotate"] = autoRotate,
                ["plan_status"] = status, ["mutation_performed"] = false };
            if (status != "ready") return answer;
            string containerToken = (string)row["observation"]?["token"] ?? throw new InvalidOperationException("current_container_token_required");
            items.ValidateContainer(container, containerToken);
            plan = new Plan { Token = Guid.NewGuid().ToString("N"), Container = container, ContainerToken = containerToken,
                StopEpoch = stopEpoch, Mode = mode, BigFirst = mode == "big_start" || mode == "big_end",
                FromEnd = mode == "big_end" || mode == "small_end", AutoRotate = autoRotate, Snapshot = Snapshot(grid) };
            answer["plan_token"] = plan.Token;
            return answer;
        }

        internal JObject Apply(JObject args, WorkbenchAccess workbench, long stateVersion, long stopEpoch)
        {
            if (args.Count != 2 || args["plan_token"]?.Type != JTokenType.String || args["confirm"]?.Type != JTokenType.Boolean || !(bool)args["confirm"])
                throw new ArgumentException("organization_apply_requires_plan_token_and_confirm_true");
            if (plan == null || plan.Token != (string)args["plan_token"] || stopEpoch != plan.StopEpoch)
                throw new InvalidOperationException("stale_organization_plan");
            var selected = plan;
            plan = null;
            workbench.CheckInteraction();
            var row = Read(selected.Container);
            var grid = (GameGridInventory)items.StoredInventory(selected.Container);
            string availability = Availability(row, grid);
            if (availability != "ready") throw new InvalidOperationException(availability);
            if ((string)row["observation"]?["token"] != selected.ContainerToken || EmporiumOption.SortAutoRotate != selected.AutoRotate)
                throw new InvalidOperationException("organization_observation_changed_repreview");
            items.ValidateContainer(selected.Container, selected.ContainerToken);
            var before = Snapshot(grid);
            if (before.Count != selected.Snapshot.Count || before.Any(p => !selected.Snapshot.TryGetValue(p.Key, out var old) || !old.Equals(p.Value)))
                throw new InvalidOperationException("organization_layout_changed_repreview");
            var result = new JObject { ["container_id"] = selected.Container, ["area"] = row["organization_area"].DeepClone(),
                ["source"] = Source, ["mode"] = selected.Mode, ["auto_rotate"] = selected.AutoRotate, ["state_version_before_sort"] = stateVersion };

            // The four buttons in the native menu all delegate here, once for the whole grid.
            OperationBoundary.Touch();
            bool applied = InventorySortHelper.Sort(grid, selected.BigFirst, selected.FromEnd);
            TutorialUIManager.Instance?.OnInventorySorted(); // Same hint dismissal as the native menu callback.
            var after = Snapshot(grid);
            bool intact = before.Count == after.Count && before.All(p => after.TryGetValue(p.Key, out var current) &&
                p.Key.parentInventory == grid && p.Value.Count == current.Count && (!p.Value.Anchored || p.Value.Equals(current)));
            bool changed = !intact || before.Any(p => !p.Value.Equals(after[p.Key]));
            result["verified"] = intact && applied;
            result["layout_changed"] = intact ? (JToken)new JValue(changed) : JValue.CreateNull();
            if (!intact || (!applied && changed))
            {
                result["status"] = "outcome_unknown";
                result["reason"] = "native_sort_postcondition_failed_do_not_replay";
            }
            else if (!applied)
            {
                result["status"] = "rejected";
                result["reason"] = "native_sort_returned_false";
            }
            else result["status"] = "completed";
            return result;
        }
    }
}
