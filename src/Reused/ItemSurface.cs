using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    // Ordinary inventory knowledge includes closed owned storage. Actions keep a separate exposed projection.
    internal sealed class ItemSurface
    {
        private readonly ObservationIndex index = new ObservationIndex();
        private readonly Dictionary<string, object> viewKeys = new Dictionary<string, object>();
        private readonly Dictionary<GameItem, JObject> currentItems = new Dictionary<GameItem, JObject>();
        private readonly Dictionary<string, JObject> currentViews = new Dictionary<string, JObject>();
        private readonly Dictionary<string, GameInventory> currentInventories = new Dictionary<string, GameInventory>();
        private readonly Dictionary<string, JObject> currentContainerRows = new Dictionary<string, JObject>();
        private readonly Dictionary<GameItem, JObject> storedItems = new Dictionary<GameItem, JObject>();
        private readonly Dictionary<string, JObject> storedContainers = new Dictionary<string, JObject>();
        private readonly Dictionary<string, GameInventory> storedInventories = new Dictionary<string, GameInventory>();
        internal IEnumerable<KeyValuePair<GameItem, JObject>> StoredItems { get { return storedItems; } }
        internal IEnumerable<KeyValuePair<string, JObject>> StoredContainers { get { return storedContainers; } }
        internal GameInventory StoredInventory(string id)
        {
            GameInventory inventory;
            if (id == null || !storedInventories.TryGetValue(id, out inventory)) throw new InvalidOperationException("container_not_in_current_inventory");
            return inventory;
        }
        internal void ValidateStoredContainer(string id, string token)
        {
            StoredInventory(id);
            if (token != null && token != (string)storedContainers[id]["observation"]?["token"])
                throw new InvalidOperationException("stale_container_token_or_open_for_action_token");
        }
        private void CaptureStored()
        {
            storedItems.Clear(); storedContainers.Clear(); storedInventories.Clear();
            foreach (var p in currentItems) storedItems[p.Key] = (JObject)p.Value.DeepClone();
            foreach (var p in currentContainerRows) { storedContainers[p.Key] = (JObject)p.Value.DeepClone(); storedInventories[p.Key] = currentInventories[p.Key]; }
            var owners = new Dictionary<GameInventory, HashSet<GameItem>>();
            var visited = new HashSet<GraphNodeStorage>();
            Action<GraphNodeStorage, GameItem> walk = null;
            walk = (node, owner) => {
                if (node == null) return;
                if (node is PixelWindow lockedWindow && lockedWindow.isLocked) return;
                if (owner != null && LockHelper.IsCurrentlyLocked(owner)) return;
                var inventory = node as GameInventory;
                if (inventory != null && owner != null)
                {
                    if (!owners.ContainsKey(inventory)) owners[inventory] = new HashSet<GameItem>();
                    owners[inventory].Add(owner);
                }
                if (!visited.Add(node)) return;
                if (visited.Count > 12000) throw new InvalidOperationException("owned_storage_graph_limit");
                if (inventory != null)
                {
                    string id = ContainerIdentity(inventory); storedInventories[id] = inventory;
                    foreach (var child in inventory.childItems)
                    {
                        if ((child is GameItemElement element && element.IsDestroyed()) || !GeneralHelper.IsItemEffectivelyOwned(child)) continue;
                        if (!storedItems.ContainsKey(child))
                            storedItems[child] = new JObject { ["item_id"] = Identity(child), ["label"] = child.GetDisplayName(true),
                                ["count"] = child.unitCount, ["container_id"] = id, ["shape"] = Shape(child.modifiedShape),
                                ["location"] = "owned_storage", ["window_id"] = null,
                                ["source"] = "live_owned_native_storage_graph", ["action_exposed"] = false };
                        // Contents only. Never traverse examine windows, hidden tags or internal valuation.
                        if (!LockHelper.IsCurrentlyLocked(child) && (child.contentWindow == null || !child.contentWindow.isLocked)) walk(child.contentWindow, child);
                    }
                    return;
                }
                if (node is GameItem) return;
                foreach (var child in node.children) walk(child, owner);
            };
            var entry = EmporiumEntry.Instance;
            // Fixed player-facing storage roots, independent of whether their world/UI owners are covered.
            // Excludes the native hidden area, swap buffer, sold-item archive and external market inventory.
            foreach (var window in new[] { entry.invWindow, entry.showcaseWindow, entry.frontInvWindow, entry.backInvWindow,
                entry.docInvWindow, entry.trashInvWindow, entry.drainInvWindow, entry.faucetWindow,
                entry.cassettePlayerWindow, entry.vendingMachineWindow, entry.vendingFountainWindow }) walk(window, null);
            if (ModHelper.IsOutsideStore()) walk(entry.afterhourWindow, null);
            foreach (var item in currentItems.Keys.Where(GeneralHelper.IsItemEffectivelyOwned).Where(i => !LockHelper.IsCurrentlyLocked(i)).ToArray()) walk(item.contentWindow, item);
            foreach (var p in storedInventories)
            {
                var inventory = p.Value; var grid = inventory as GameGridInventory;
                JObject row;
                if (!storedContainers.TryGetValue(p.Key, out row))
                    row = new JObject { ["container_id"] = p.Key, ["window_id"] = null, ["kind"] = grid != null ? "grid" : "slot",
                        ["capacity"] = grid != null ? Shape(grid.inventoryShape) : new JObject { ["slots"] = 1, ["unit"] = "slot" } };
                row["members"] = new JArray(storedItems.Where(i => i.Key.parentInventory == inventory).Select(i => Identity(i.Key)));
                row["content_complete"] = inventory.childItems.All(storedItems.ContainsKey);
                row["action_exposed"] = currentInventories.ContainsKey(p.Key);
                row["owner_item_ids"] = owners.ContainsKey(inventory) ? new JArray(owners[inventory].Select(Identity)) : new JArray();
                row["source"] = "live_owned_storage_graph_or_current_exposed_nonowned_inventory";
                storedContainers[p.Key] = row;
            }
            foreach (var p in storedItems) p.Value["action_exposed"] = currentItems.ContainsKey(p.Key);
        }
        internal void ValidateContainer(string id, string token)
        {
            JObject row;
            if (id == null || !currentContainerRows.TryGetValue(id, out row)) throw new InvalidOperationException("container_not_currently_exposed");
            if (token != null && token != (string)row["observation"]["token"]) throw new InvalidOperationException("stale_container_token");
        }
        internal GameItemElement Resolve(string id, string token)
        {
            var item = currentItems.Keys.OfType<GameItemElement>().FirstOrDefault(i => Identity(i) == id);
            if (item == null || item.IsDestroyed()) throw new InvalidOperationException("item_not_currently_exposed");
            if (token != null && token != (string)currentItems[item]["observation"]["token"])
                throw new InvalidOperationException("stale_item_token");
            return item;
        }
        internal GameInventory ResolveContainer(string id)
        {
            GameInventory inventory;
            if (id == null || !currentInventories.TryGetValue(id, out inventory))
                throw new InvalidOperationException("container_not_currently_exposed");
            return inventory;
        }
        internal GameInventory[] InWindow(PixelWindow window)
        { return currentInventories.Values.Where(i => Handler(i) != null && Handler(i).FindParentWindow() == window).ToArray(); }
        internal string Identity(GameItem item) { return index.Identity(item, "instance"); }
        internal string ContainerIdentity(GameInventory inventory) { return index.Identity(inventory, "container"); }
        internal string Scope { get { return index.Scope; } }
        internal static string PersistentId(int nativeId)
        { return nativeId > 0 ? "saved-item:" + PlayerStore.Instance.runID + ":" + nativeId : null; }
        internal JObject Identities(JObject args)
        {
            bool track = (bool?)args["track"] ?? false;
            var ids = args["item_ids"] as JArray;
            if (track && (ids == null || ids.Count == 0 || ids.Count > 256)) throw new ArgumentException("track_requires_1_to_256_owned_item_ids");
            var selected = ids == null ? storedItems.Keys.ToArray() : ids.Select(t => {
                var found = storedItems.Keys.FirstOrDefault(i => Identity(i) == (string)t);
                if (found == null || !GeneralHelper.IsItemEffectivelyOwned(found)) throw new InvalidOperationException("identity_requires_current_owned_instance");
                return found;
            }).Distinct().ToArray();
            if (track) foreach (var item in selected) { OperationBoundary.Touch(); item.GetUniqueID(); }
            return new JObject { ["scope"] = Scope, ["run_id"] = PlayerStore.Instance.runID,
                ["slot_id"] = PlayerStore.Instance.saveSlotId, ["disk_commit_verified"] = false,
                ["source"] = "native_GameItem_uniqueId_saved_by_SaveManager_not_name_or_surface_guess",
                ["entries"] = new JArray(selected.Select(item => new JObject { ["item_id"] = Identity(item),
                    ["persistent_id"] = PersistentId(item.uniqueId), ["count"] = item.unitCount,
                    ["unique_in_observed_inventory"] = item.uniqueId > 0 && storedItems.Keys.Count(i => i.uniqueId == item.uniqueId) == 1 })) };
        }
        internal JObject Find(GameItem item) { JObject value; return currentItems.TryGetValue(item, out value) ? value : null; }
        internal IEnumerable<KeyValuePair<GameItem, JObject>> ExposedItems { get { return currentItems; } }
        internal IEnumerable<KeyValuePair<string, JObject>> ExposedContainers { get { return currentContainerRows; } }

        private static JObject Source(string value) { return new JObject { ["source"] = value }; }
        private static string Stamp(JToken value) { return value.ToString(Formatting.None); }
        private static JObject Shape(GridShape shape)
        {
            if (shape == null) return null;
            bool complete = shape.width > 0 && shape.height > 0 && (long)shape.width * shape.height <= 4096;
            var rows = new JArray();
            if (complete) for (int y = 0; y < shape.height; y++)
            { var row = new JArray(); for (int x = 0; x < shape.width; x++) row.Add(shape.GetLocal(x, y)); rows.Add(row); }
            return new JObject { ["width"] = shape.width, ["height"] = shape.height, ["unit"] = "grid_cell",
                ["min_x"] = shape.minX, ["min_y"] = shape.minY,
                ["native_mask"] = rows, ["mask_complete"] = complete, ["orientation"] = shape.orientation,
                ["flipped"] = shape.flipped };
        }
        private static TreeNodeRender Handler(GameInventory inventory)
        {
            var grid = inventory as GameGridInventory; if (grid != null) return grid.handler;
            var slot = inventory as GameSlotInventory; return slot == null || slot.isHidden ? null : slot.handler;
        }
        private static bool Exposed(TreeNodeRender node)
        {
            if (!PlayerSurface.Visible(node)) return false;
            var rect = WindowSurface.ScreenRect(PlayerSurface.VisualRect(node));
            if (rect.width <= 0 || rect.height <= 0) return false;
            foreach (float x in new[] { .5f, .1f, .9f }) foreach (float y in new[] { .5f, .1f, .9f })
            {
                Transform blocker;
                if (WindowSurface.Hit(node, new Vector2(rect.x + rect.width * x, rect.y + rect.height * y), out blocker)) return true;
            }
            return false;
        }

        internal JObject Capture(WindowSurface windows, JObject windowState, JArray texts, JArray actions)
        {
            using var timing = PerformanceMetrics.Measure("inventory");
            index.Begin(); currentItems.Clear(); currentViews.Clear(); currentInventories.Clear(); currentContainerRows.Clear();
            var nodes = UiCapture.Current.Nodes;
            var visibleItems = nodes.Where(n => n.element is GameItemElement item && item.handler == n &&
                !item.IsDestroyed() && Exposed(n)).Take(2049).ToArray();
            bool itemsComplete = visibleItems.Length <= 2048;
            var itemRows = new JArray(); var containers = new JArray();
            var textComponents = UiCapture.Current.Texts.ToDictionary(t => "text:" + t.GetInstanceID());
            var pages = new JArray();
            foreach (var node in nodes)
            {
                var tabs = node.element as MachineryTabs;
                if (tabs == null || tabs.handler != node || !PlayerSurface.Visible(node)) continue;
                var page = new JObject { ["page_control_id"] = index.Identity(tabs, "pages"),
                    ["window_id"] = windows.Resolve(node.transform), ["selected_index"] = tabs.selected,
                    ["page_count"] = tabs.count, ["index_base"] = 0, ["source"] = "rendered_native_machinery_tabs" };
                page["observation"] = index.Observe((string)page["page_control_id"], Stamp(page)); pages.Add(page);
            }
            var inventories = new HashSet<GameInventory>();
            foreach (var node in visibleItems.Take(2048))
            {
                var item = (GameItemElement)node.element; var inventory = item.parentInventory;
                // A hidden slot never becomes readable merely because its item handler survived a transition.
                if (inventory is GameSlotInventory hidden && hidden.isHidden) continue;
                if (inventory != null) inventories.Add(inventory);
                var row = new JObject { ["handle"] = "item:" + node.GetInstanceID(), ["item_id"] = Identity(item),
                    ["label"] = item.GetDisplayName(true), ["count"] = item.unitCount,
                    ["quantity"] = new JObject { ["value"] = item.unitCount, ["unit"] = "native_unit_count",
                        ["quantum"] = 1, ["physical_unit"] = null, ["physical_conversion"] = null },
                    ["location"] = PlayerSurface.ItemLocation(node), ["container_id"] = ContainerIdentity(inventory),
                    ["window_id"] = windows.Resolve(node.transform), ["shape"] = Shape(item.modifiedShape),
                    ["ownership"] = new JObject { ["status"] = "unknown", ["reason"] = "no_verified_player_facing_ownership_field" },
                    ["provenance"] = new JObject { ["label"] = Source("native_display_name"),
                        ["quantity"] = Source("visible_item_native_unit_count"), ["location"] = Source("rendered_parent_inventory_and_window"),
                        ["shape"] = Source("visible_modified_grid_shape"), ["ownership"] = Source("unknown") } };
                row["observation"] = index.Observe((string)row["item_id"], Stamp(row));
                currentItems[item] = row; itemRows.Add(row);
            }
            // Discover rendered empty inventories too. Do not walk closed/nested graph children.
            foreach (var node in nodes)
            {
                var inventory = node.element as GameInventory;
                if (inventory != null && Handler(inventory) == node && Exposed(node)) inventories.Add(inventory);
            }
            foreach (var inventory in inventories.OrderBy(i => ContainerIdentity(i), StringComparer.Ordinal).Take(256))
            {
                var handler = Handler(inventory);
                if (handler == null || !PlayerSurface.Visible(handler)) continue;
                var members = currentItems.Where(p => p.Key.parentInventory == inventory).Select(p => (string)p.Value["item_id"]).OrderBy(x => x).ToArray();
                bool complete = itemsComplete && inventory.childItems.All(child => currentItems.ContainsKey(child));
                var grid = inventory as GameGridInventory;
                var row = new JObject { ["container_id"] = ContainerIdentity(inventory), ["window_id"] = windows.Resolve(handler.transform),
                    ["kind"] = grid != null ? "grid" : "slot", ["members"] = new JArray(members), ["content_complete"] = complete,
                    ["page_context"] = new JArray(pages.OfType<JObject>().Where(p => (string)p["window_id"] == windows.Resolve(handler.transform)).Select(p => p.DeepClone())),
                    ["capacity"] = grid != null ? Shape(grid.inventoryShape) : new JObject { ["slots"] = 1, ["unit"] = "slot" },
                    ["provenance"] = Source("rendered_inventory_direct_children_and_visible_grid_no_hidden_recursion") };
                // Count and item state participate even if membership has not changed.
                var dependencies = new JArray(currentItems.Where(p => p.Key.parentInventory == inventory)
                    .OrderBy(p => (string)p.Value["item_id"]).Select(p => p.Value["observation"]["token"].DeepClone()));
                row["observation"] = index.Observe((string)row["container_id"], Stamp(new JArray(row.DeepClone(), dependencies)));
                containers.Add(row);
                currentInventories[(string)row["container_id"]] = inventory;
                currentContainerRows[(string)row["container_id"]] = row;
            }
            foreach (var text in texts.OfType<JObject>())
            {
                // Text IDs are render handles. Scope each read to its currently open owner, including paper panels.
                TMPro.TMP_Text component; textComponents.TryGetValue((string)text["id"], out component);
                text["window_id"] = component == null ? null : windows.Resolve(component.transform);
                text["source"] = "currently_rendered_text";
                if (component != null) text["observation"] = index.Observe(index.Identity(component, "text"), Stamp(text));
            }
            foreach (var view in ((JArray)windowState["entries"]).OfType<JObject>())
            {
                string id = (string)view["id"]; var native = windows.Native(id);
                var owners = native == null || native.parentItems == null ? new GameItem[0] : native.parentItems.ToArray();
                view["owner_item_ids"] = new JArray(owners.Select(Identity).Distinct().OrderBy(x => x));
                view["owner_relation"] = owners.Length == 0 ? "unknown_or_world_window" : "native_window_parent_items";
                view["container_ids"] = new JArray(containers.OfType<JObject>().Where(c => (string)c["window_id"] == id).Select(c => c["container_id"].DeepClone()));
                view["page_context"] = new JArray(pages.OfType<JObject>().Where(p => (string)p["window_id"] == id).Select(p => p.DeepClone()));
                var content = new JObject { ["title"] = view["title"], ["owners"] = view["owner_item_ids"].DeepClone(),
                    ["pages"] = view["page_context"].DeepClone(),
                    ["texts"] = new JArray(texts.OfType<JObject>().Where(t => (string)t["window_id"] == id).Select(t => t.DeepClone())),
                    ["items"] = new JArray(itemRows.OfType<JObject>().Where(t => (string)t["window_id"] == id).Select(t => t["observation"]["token"].DeepClone())),
                    ["containers"] = new JArray(containers.OfType<JObject>().Where(t => (string)t["window_id"] == id).Select(t => t["observation"]["token"].DeepClone())) };
                if (!viewKeys.ContainsKey(id)) viewKeys[id] = new object();
                view["content_observation"] = index.Observe(index.Identity(viewKeys[id], "view"), Stamp(content));
                // Raycast samples cannot prove that every page, clipped child or graphic is exposed.
                view["content_complete"] = false;
                view["content_scope"] = "currently_exposed_projection_not_all_pages_or_hidden_contents";
                currentViews[id] = view;
            }
            // Native placement searches can traverse every cell of every destination.
            // Resolve exactly the requested pair in storage.accepts/items.move.preview instead.
            var admission = new JArray();
            foreach (var action in actions.OfType<JObject>())
            {
                string target = (string)action["target_handle"];
                var row = itemRows.OfType<JObject>().FirstOrDefault(i => "visible_object:" + ((string)i["handle"]).Substring(5) == target);
                if (row == null) continue;
                action["item_id"] = row["item_id"].DeepClone(); action["container_id"] = row["container_id"].DeepClone();
                action["window_id"] = row["window_id"].DeepClone(); action["item_token"] = row["observation"]["token"].DeepClone();
            }
            CaptureStored();
            index.End();
            return new JObject { ["items"] = itemRows, ["containers"] = containers, ["admission"] = admission,
                ["stored_items"] = new JArray(storedItems.Values.Select(r => r.DeepClone())),
                ["stored_containers"] = new JArray(storedContainers.Values.Select(r => r.DeepClone())),
                ["pages"] = pages,
                ["routing_options"] = new JObject { ["move_bought_items_to_inventory"] = EmporiumOption.MoveBoughtItemsToInventory,
                    ["source"] = "native_player_option_read_only", ["validity"] = "snapshot_only_not_a_settlement_receipt" },
                ["items_complete"] = itemsComplete, ["containers_complete"] = inventories.Count <= 256,
                ["admission_complete"] = false,
                ["admission_mode"] = "on_demand_storage.accepts_or_items.move.preview" };
        }

        internal JObject Inspect(string id, string token)
        {
            var item = currentItems.Keys.OfType<GameItemElement>().FirstOrDefault(i => Identity(i) == id);
            if (item == null || item.IsDestroyed() || !item.HasTooltip()) throw new InvalidOperationException("item_not_currently_exposed");
            var row = currentItems[item];
            if (token != null && token != (string)row["observation"]["token"]) throw new InvalidOperationException("stale_item_token");
            var result = new JObject { ["item"] = row.DeepClone(), ["source"] = "native_ordinary_item_tooltip",
                ["text"] = item.GetTooltip().nakedText, ["hidden_tags_dumped"] = false,
                ["read_at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            BindInspection(result, item);
            return result;
        }
        internal void BindInspection(JObject inspection, GameItem item)
        {
            var row = Find(item); if (row == null) throw new InvalidOperationException("item_not_currently_exposed");
            inspection["item_id"] = row["item_id"].DeepClone(); inspection["item_token"] = row["observation"]["token"].DeepClone();
            inspection["window_id"] = row["window_id"].DeepClone();
            JObject view; string id = (string)row["window_id"];
            inspection["window_token"] = id != null && currentViews.TryGetValue(id, out view) ? view["content_observation"]["token"].DeepClone() : null;
            inspection["valid"] = true;
        }
        internal void ValidateInspection(JObject inspection)
        {
            if (inspection == null || !(bool)inspection["valid"]) return;
            bool valid = index.IsCurrent((string)inspection["item_token"]) &&
                (inspection["window_token"].Type == JTokenType.Null || index.IsCurrent((string)inspection["window_token"]));
            if (valid)
            {
                var item = currentItems.Keys.FirstOrDefault(i => Identity(i) == (string)inspection["item_id"]) as GameItemElement;
                valid = item != null && item.HasTooltip() && item.GetTooltip().nakedText == (string)inspection["text"];
            }
            if (!valid) { inspection["valid"] = false; inspection["invalid_reason"] = "item_or_window_changed_or_no_longer_exposed"; }
        }
    }
}
