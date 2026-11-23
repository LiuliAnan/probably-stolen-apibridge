using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    // Live inventory knowledge is independent of rendered windows; actions still require native reachability.
    internal sealed class LayoutAccess
    {
        private readonly ItemSurface items;
        internal StorageOrganizer Organizer { get; }
        internal LayoutAccess(ItemSurface surface) { items = surface; Organizer = new StorageOrganizer(items, this); }
        internal static JArray Cells(GridShape shape)
        {
            var cells = new JArray();
            if ((long)shape.width * shape.height > 4096) throw new InvalidOperationException("shape_too_large");
            for (int y = 0; y < shape.height; y++) for (int x = 0; x < shape.width; x++)
                if (shape.GetLocal(x, y) != 0)
                {
                    var p = shape.ForwardTransform(x, y);
                    cells.Add(new JObject { ["x"] = p.Item1, ["y"] = p.Item2, ["native_code"] = shape.GetLocal(x, y) });
                }
            return cells;
        }
        internal JObject Capture(JObject args)
        {
            string requested = (string)args["container_id"];
            if (requested != null) items.ValidateStoredContainer(requested, (string)args["container_token"]);
            var layouts = new JArray();
            foreach (var pair in items.StoredContainers.Where(p => requested == null || p.Key == requested))
            {
                var inv = items.StoredInventory(pair.Key); var grid = inv as GameGridInventory;
                var row = (JObject)pair.Value.DeepClone(); var pieces = new JArray();
                var occupants = new Dictionary<string, string>(); var legend = new JArray(); int n = 0;
                foreach (var child in items.StoredItems.Where(p => p.Key.parentInventory == inv))
                {
                    string symbol = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789"[n % 62].ToString() + (n >= 62 ? (n / 62).ToString() : ""); n++;
                    var cells = grid == null ? new JArray() : Cells(child.Key.modifiedShape);
                    string id = (string)child.Value["item_id"];
                    foreach (JObject cell in cells) occupants[(int)cell["x"] + "," + (int)cell["y"]] = id;
                    pieces.Add(new JObject { ["item_id"] = id, ["label"] = child.Value["label"].DeepClone(),
                        ["count"] = child.Key.unitCount, ["pose"] = child.Value["shape"].DeepClone(), ["occupied_cells"] = cells });
                    legend.Add(new JObject { ["symbol"] = symbol, ["item_id"] = id, ["label"] = child.Value["label"].DeepClone() });
                }
                string organizationArea = StorageOrganizer.Area(inv);
                if (organizationArea == null && grid != null && row["owner_item_ids"] is JArray owners && owners.Count == 1)
                {
                    string ownerId = (string)owners[0];
                    var owner = items.StoredItems.FirstOrDefault(i => (string)i.Value["item_id"] == ownerId).Key;
                    organizationArea = StorageOrganizer.BayArea(owner, grid, out int tab);
                    if (organizationArea != null) row["organization_tab_index"] = tab;
                }
                if (organizationArea != null) row["organization_area"] = organizationArea;
                row["items"] = pieces; row["legend"] = legend;
                row["coordinate_system"] = "native_zero_based_x_right_y_down_mirror_local_x_before_rotation";
                if (grid != null)
                {
                    int width = grid.inventoryShape.width, height = grid.inventoryShape.height;
                    if ((long)width * height > 4096) throw new InvalidOperationException("inventory_too_large");
                    var cells = new JArray(); var text = new List<string>(); int unknown = 0;
                    for (int y = 0; y < height; y++)
                    {
                        var line = new List<string>();
                        for (int x = 0; x < width; x++)
                        {
                            string id; occupants.TryGetValue(x + "," + y, out id);
                            string state = id != null ? "occupied" : grid.inventoryShape.GetLocal(x, y) != 0 ? "blocked" :
                                (bool)row["content_complete"] ? "empty" : "unknown";
                            if (state == "unknown") unknown++;
                            cells.Add(new JObject { ["x"] = x, ["y"] = y, ["state"] = state,
                                ["item_id"] = state == "occupied" ? id : null, ["native_capacity_code"] = grid.inventoryShape.GetLocal(x, y) });
                            line.Add(state == "unknown" ? "?" : state == "blocked" ? "#" : state == "empty" ? "." :
                                (string)legend.OfType<JObject>().First(l => (string)l["item_id"] == id)["symbol"]);
                        }
                        text.Add(string.Join(" ", line));
                    }
                    row["cells"] = cells; row["xy_text"] = string.Join("\n", text);
                    row["layout_complete"] = unknown == 0 && (bool)row["content_complete"];
                    row["text_symbols"] = "space_separated_columns; . empty; # blocked; ? unknown; legend maps instances";
                }
                else
                {
                    row["slot_state"] = pieces.Count > 0 ? "occupied" : (bool)row["content_complete"] ? "empty" : "unknown";
                    row["layout_complete"] = (bool)row["content_complete"];
                }
                layouts.Add(row);
            }
            return new JObject { ["containers"] = layouts, ["identity_scope"] = items.Scope,
                ["source"] = "live_owned_storage_graph_native_shapes_forward_transform",
                ["closed_contents"] = "owned_storage_readable_without_opening; open_related_windows_before_actions", ["vision_model_used"] = false };
        }
        internal JObject Accepts(JObject args)
        {
            string id = (string)args["item_id"], container = (string)args["container_id"];
            var item = items.StoredItems.FirstOrDefault(p => (string)p.Value["item_id"] == id).Key;
            if (item == null) throw new InvalidOperationException("item_not_in_current_inventory");
            var inventory = items.StoredInventory(container);
            int count = (int?)args["count"] ?? item.unitCount;
            if (count < 1 || count > item.unitCount) throw new InvalidOperationException("invalid_count");
            bool permitted = inventory.MayHaveValidInventorySlot(item);
            SlotMarker slot = null;
            if (permitted)
            {
                var pose = args["pose"] as JObject;
                if (pose == null) slot = inventory.TryFindOneValidInventorySlot(item);
                else
                {
                    int orientation = (int?)pose["orientation"] ?? 0;
                    if (!(inventory is GameGridInventory) || orientation < 0 || orientation > 3) throw new InvalidOperationException("invalid_grid_pose");
                    var shape = new GridShapeBuilder(item.modifiedShape).SetTransform((int)pose["x"], (int)pose["y"],
                        (bool?)pose["flipped"] ?? false, orientation).Build();
                    slot = inventory.TryInventorySlot(item, count, shape, item.modifiedState);
                }
            }
            return new JObject { ["item_id"] = id, ["container_id"] = container, ["count"] = count,
                ["native_admission"] = permitted, ["placement_available"] = slot != null && slot.IsValid() && slot.numTransfer >= count,
                ["source"] = "native_container_item_rules_and_capacity_snapshot_without_exporting_item_tags",
                ["mutation_performed"] = false, ["validity"] = "advisory_only_open_related_windows_and_recheck_on_move" };
        }
        internal JObject Open(JObject args)
        {
            var item = items.Resolve((string)args["item_id"], (string)args["item_token"]);
            if (item.contentWindow == null) throw new InvalidOperationException("item_has_no_content_window");
            if (WindowSurface.Busy() || PlayerStore.Instance.lockAllFlag > 0 || PlayerStore.Instance.lockAllInventoryFlag > 0 ||
                PlayerStore.Instance.cinematicMode || Interactable.isPaused) throw new InvalidOperationException("inventory_interaction_blocked");
            Vector2 point = PlayerSurface.ScreenPoint(item.handler); Transform blocker;
            if (!WindowSurface.Hit(item.handler, point, out blocker)) throw new InvalidOperationException("item_not_reachable");
            bool open = (bool?)args["open"] ?? true;
            if (item.contentWindow.IsVisible() != open)
            {
                OperationBoundary.Touch();
                if (open) ItemMouseDoubleClickHandler.current.OpenContentAction(item, point);
                else item.CloseContentWindow(false);
            }
            return new JObject { ["status"] = "invoked", ["item_id"] = items.Identity(item), ["desired_open"] = open,
                ["open"] = item.contentWindow.IsVisible(), ["next"] = "query_storage_layout_after_native_render_refresh" };
        }
    }
}
