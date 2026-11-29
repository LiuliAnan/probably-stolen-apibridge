using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    // Fixed REV12 adapter: exposed inventories, ordinary native tool use and live scanner UI.
    // No hidden composition is read here. Measurements contain exactly the scanner's displayed text.
    internal sealed class WorkbenchAccess
    {
        private readonly ItemSurface items;
        internal readonly Func<UnityEngine.Component, bool> Reachable;
        internal readonly ToolAccess Tools;
        internal readonly WaterSampleMemory WaterMemory = new WaterSampleMemory();
        internal readonly ManufacturingAccess Manufacturing;
        internal readonly ItemOperations Operations;
        internal readonly PlumbingAccess Plumbing;
        private GameItemElement scanTool, scanTarget;
        private long scanSequence;
        private InspectionAccess inspection;
        internal readonly KnowledgeAccess Knowledge;
        internal InspectionAccess Inspection { get { return inspection ?? (inspection = new InspectionAccess(items)); } }
        internal WorkbenchAccess(ItemSurface surface, Func<UnityEngine.Component, bool> reachable) { items = surface; Reachable = reachable; Knowledge = new KnowledgeAccess(items); Tools = new ToolAccess(items, this); Manufacturing = new ManufacturingAccess(items, this); Operations = new ItemOperations(items, this); Plumbing = new PlumbingAccess(items, this); }
        internal void Invalidate(GameItem item, string reason) { Knowledge.Invalidate(item, reason); Tools.Invalidate(item, reason); }
        internal void InvalidateAll(string reason) { Knowledge.InvalidateAll(reason); Tools.InvalidateAll(reason); }
        internal void CheckInteraction()
        {
            if (PlayerStore.Instance.lockAllInventoryFlag > 0 || PlayerStore.Instance.lockAllFlag > 0 ||
                PlayerStore.Instance.cinematicMode || ItemPinHelper.BlocksClicks ||
                (ItemSelectHandler.current != null && ItemSelectHandler.current.IsEquipped) ||
                (ItemMouseDragHandler.current != null && ItemMouseDragHandler.current.IsDraggingItem))
                throw new InvalidOperationException("inventory_interaction_blocked");
        }
        private GameItemElement Item(JObject args, string prefix)
        {
            var item = items.Resolve((string)args[prefix + "item_id"], (string)args[prefix + "item_token"]);
            if (GeneralHelper.IsDisplayOnly(item)) throw new InvalidOperationException("display_only_item");
            return item;
        }
        private JObject Tooltip(GameItem item)
        {
            var element = item as GameItemElement;
            return new JObject { ["item_id"] = items.Identity(item), ["count"] = item.unitCount,
                ["container_id"] = items.ContainerIdentity(item.parentInventory),
                ["text"] = element != null && element.HasTooltip() ? element.GetTooltip().nakedText : null };
        }
        internal JObject Targets(JObject args)
        {
            var source = Item(args, ""); var target = Item(args, "target_");
            var manager = ItemBehaviourManager.current;
            return new JObject { ["source_item_id"] = items.Identity(source), ["target_item_id"] = items.Identity(target),
                ["native_may"] = source.MayTarget(target), ["native_can"] = source.CanTarget(target),
                ["behaviour_may"] = manager != null && manager.MayTarget(source, target),
                ["behaviour_can"] = manager != null && manager.CanTarget(source, target),
                ["source"] = "native_target_predicates_snapshot" };
        }
        internal static bool CanUseTarget(GameItem source, GameItem target, ItemBehaviourManager manager)
        {
            bool behaviour = manager != null && manager.MayTarget(source, target) && manager.CanTarget(source, target);
            bool native = source.MayTarget(target) && source.CanTarget(target);
            return behaviour || native;
        }
        internal static void InvokeTarget(GameItemElement source, GameItemElement target, ItemBehaviourManager manager)
        {
            // Match ItemSelectHandler.OnEventPress, including the second post-behaviour check.
            OperationBoundary.Touch();
            if (manager != null) manager.Target(source, target);
            if (!source.IsDestroyed() && !target.IsDestroyed() && source.MayTarget(target) && source.CanTarget(target))
                source.Target(target);
        }
        internal JObject Use(JObject args)
        {
            CheckInteraction();
            var source = Item(args, ""); var target = Item(args, "target_");
            if (source == target) throw new InvalidOperationException("source_equals_target");
            var manager = ItemBehaviourManager.current;
            if (!CanUseTarget(source, target, manager)) throw new InvalidOperationException("native_target_unavailable");
            var beforeSource = Tooltip(source); var beforeTarget = Tooltip(target);
            var inventoryBefore = Operations.Snapshot();
            if (!ToolAccess.Diagnostic(source) && source.identifier != "labeler" && source.identifier != "labeler_blue")
            { Invalidate(source, "item_use_may_change_sample_retest"); Invalidate(target, "item_use_may_change_sample_retest"); }
            var carryRemainder = WaterMemory.PrepareRemainder(source, target);
            InvokeTarget(source, target, manager);
            carryRemainder?.Invoke();
            var scanner = WaterScannerUIManager.Instance;
            if (source.identifier == "aquascan" && scanner != null && scanner.panel != null && scanner.panel.activeInHierarchy && scanner.currentWaterContainer == target)
            { scanTool = source; scanTarget = target; scanSequence++; }
            Inspection.Bind(source, target); Tools.Bind(source, target); Operations.Bind(source, target);
            var measurement = Measurement(target); var magnifier = Inspection.Read(target);
            var diagnostic = Tools.Read(source, target); var delta = Operations.Delta(inventoryBefore);
            if ((string)diagnostic["kind"] == "water_strip") WaterMemory.Remember(target, diagnostic);
            if ((bool?)measurement["available"] == true) WaterMemory.Remember(target, measurement);
            Knowledge.Remember(target, "diagnostic", diagnostic); Knowledge.Remember(target, "water", measurement); Knowledge.Remember(target, "magnifier", magnifier);
            return new JObject { ["status"] = "invoked", ["source_before"] = beforeSource, ["target_before"] = beforeTarget,
                ["source_after"] = source.IsDestroyed() ? null : Tooltip(source),
                ["target_after"] = target.IsDestroyed() ? null : Tooltip(target),
                ["measurement"] = measurement, ["magnifier"] = magnifier, ["diagnostic"] = diagnostic, ["inventory_delta"] = delta, ["verification"] = "inspect_native_result_or_rescan_do_not_replay" };
        }
        internal JObject Measurement(GameItem target = null)
        {
            var scanner = WaterScannerUIManager.Instance;
            bool active = scanner != null && scanner.panel != null && scanner.panel.activeInHierarchy &&
                scanTool != null && !scanTool.IsDestroyed() && scanTarget != null && !scanTarget.IsDestroyed() &&
                scanner.currentWaterContainer == scanTarget && (target == null || target == scanTarget);
            if (!active) return new JObject { ["available"] = false, ["reason"] = "use_corresponding_scanner_on_target_first" };
            // Native refresh is the actual tool operation, also updates the game's last-scan record.
            scanner.RefreshUI();
            var components = new JArray();
            foreach (string line in Regex.Replace(scanner.contaminantTMP.text, "<[^>]+>", "").Split('\n'))
            {
                var match = Regex.Match(line, @"^(.+): (.+) \(([\d.,]+)%\)$");
                if (match.Success) components.Add(new JObject { ["name"] = match.Groups[1].Value,
                    ["amount_display"] = match.Groups[2].Value, ["percent_display"] = match.Groups[3].Value });
            }
            return new JObject { ["available"] = true, ["source"] = "active_native_water_scanner_UI",
                ["tool_item_id"] = items.Identity(scanTool), ["item_id"] = items.Identity(scanTarget),
                ["scan_sequence"] = scanSequence, ["sample_mode"] = "live_refresh",
                ["read_at_ms"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                ["tested"] = scanner.testedTMP.text, ["labelled"] = scanner.labelTMP.text,
                ["components_text"] = scanner.contaminantTMP.text,
                ["components"] = components,
                ["precision"] = "native_display_only", ["hidden_tags_dumped"] = false };
        }
        internal JObject InspectWater(JObject args)
        {
            var target = Item(args, ""); var result = Measurement(target); WaterMemory.Remember(target, result); Knowledge.Remember(target, "water", result); return result;
        }
        internal JObject CloseWater()
        {
            var scanner = WaterScannerUIManager.Instance;
            if (scanner != null && scanner.panel != null && scanner.panel.activeInHierarchy)
            { OperationBoundary.Touch(); scanner.Close(); }
            scanTarget = null; scanTool = null;
            return new JObject { ["open"] = false };
        }
        internal JObject PrepareWater(JObject args)
        {
            var item = Item(args, "");
            if (!item.IsTag(WaterHelper.LIQUID_CONTAINER_TAG) || !WaterHelper.IsEmpty(item) ||
                WaterHelper.GetTotalCapacityML(item) < 1000 || !GeneralHelper.IsItemEffectivelyOwned(item))
                throw new InvalidOperationException("fixture_requires_owned_empty_container_at_least_1000ml");
            OperationBoundary.Touch();
            Invalidate(item, "development_fixture_changed_sample_retest");
            WaterHelper.AddLiquid(item, Liquid.LIQUID_WATER, 900000);
            WaterHelper.AddLiquid(item, Liquid.LIQUID_PHYSICAL_CONTAMINANT, 30000);
            WaterHelper.AddLiquid(item, Liquid.LIQUID_MICROPLASTIC, 10000);
            WaterHelper.AddLiquid(item, Liquid.LIQUID_ORGANIC_WASTE, 10000);
            WaterHelper.AddLiquid(item, Liquid.LIQUID_MICROBE, 20000);
            WaterHelper.AddLiquid(item, Liquid.LIQUID_CHEMICAL_CONTAMINANT, 20000);
            WaterHelper.AddLiquid(item, Liquid.LIQUID_HEAVY_METAL, 10000);
            return new JObject { ["development_fixture"] = true, ["item_id"] = items.Identity(item),
                ["recipe"] = "1000ml: water900,dirt30,microplastics10,organic10,microbes20,chemicals20,metals10",
                ["player_knowledge_granted"] = false, ["next"] = "use_actual_scanner" };
        }
        private JObject Ledger(GameInventory inventory, HashSet<GameItem> tracked)
        {
            return new JObject(inventory.childItems.Where(tracked.Contains).Select(child => new JProperty(items.Identity(child), child.unitCount)));
        }
        private SlotMarker PrepareMove(JObject args, bool counterStaging, out GameItemElement item, out GameInventory source, out GameInventory destination, out int count)
        {
            CheckInteraction(); item = Item(args, "");
            destination = items.ResolveContainer((string)args["container_id"]);
            source = item.parentInventory;
            items.ValidateContainer(items.ContainerIdentity(source), null);
            items.ValidateContainer(items.ContainerIdentity(destination), (string)args["container_token"]);
            count = (int?)args["count"] ?? item.unitCount;
            if (source == null || count <= 0 || count > item.unitCount || !item.MayRemove() ||
                (!GeneralHelper.IsItemEffectivelyOwned(item) && !counterStaging)) throw new InvalidOperationException("source_not_removable_or_invalid_count");
            SlotMarker slot;
            var pose = args["pose"] as JObject;
            if (pose != null)
            {
                if (!(destination is GameGridInventory)) throw new InvalidOperationException("pose_requires_grid");
                int orientation = (int?)pose["orientation"] ?? 0;
                if (orientation < 0 || orientation > 3) throw new ArgumentException("orientation_0_to_3");
                var shape = new GridShapeBuilder(item.modifiedShape).SetTransform((int)pose["x"], (int)pose["y"],
                    (bool?)pose["flipped"] ?? false, orientation).Build();
                slot = destination.TryInventorySlot(item, count, shape, item.modifiedState);
            }
            else
            {
                if (source == destination) throw new InvalidOperationException("same_inventory_requires_pose");
                slot = destination.TryFindOneValidInventorySlot(item);
            }
            if (slot == null || !slot.IsValid() || slot.numTransfer < count)
                throw new InvalidOperationException("no_native_slot_for_full_requested_quantity");
            var actual = slot.targetItem == null ? slot.inventory : slot.targetItem.parentInventory;
            if (actual != destination) throw new InvalidOperationException("native_slot_routes_to_other_inventory");
            if (slot.targetItem != null && items.Find(slot.targetItem) == null)
                throw new InvalidOperationException("native_stack_target_not_exposed");
            return slot;
        }
        internal JObject Preview(JObject args)
        {
            GameItemElement item; GameInventory source, destination; int count;
            var slot = PrepareMove(args, false, out item, out source, out destination, out count);
            return new JObject { ["available"] = true, ["item_id"] = items.Identity(item), ["container_id"] = items.ContainerIdentity(destination),
                ["count"] = count, ["pose"] = args["pose"]?.DeepClone(), ["stack_target_id"] = slot.targetItem == null ? null : items.Identity(slot.targetItem),
                ["validity"] = "native_preflight_snapshot_rechecked_on_move", ["mutation_performed"] = false };
        }
        private static bool AtPose(GameItem item, JObject pose)
        {
            return item != null && item.modifiedShape.minX == (int)pose["x"] && item.modifiedShape.minY == (int)pose["y"] &&
                item.modifiedShape.orientation == ((int?)pose["orientation"] ?? 0) && item.modifiedShape.flipped == ((bool?)pose["flipped"] ?? false);
        }
        internal JObject Move(JObject args, bool counterStaging = false)
        {
            GameItemElement item; GameInventory source, destination; int count;
            var slot = PrepareMove(args, counterStaging, out item, out source, out destination, out count);
            var pose = args["pose"] as JObject;
            // Scope receipts to the selected object, visible stack target and newly created split.
            // Covered unrelated inventory members never enter the response.
            var tracked = new HashSet<GameItem> { item };
            if (slot.targetItem != null) tracked.Add(slot.targetItem);
            var existing = new HashSet<GameItem>(source.childItems.Concat(destination.childItems));
            var beforeSource = Ledger(source, tracked); var beforeDestination = Ledger(destination, tracked);
            string id = items.Identity(item), stackId = slot.targetItem == null ? null : items.Identity(slot.targetItem);
            int sourceCount = item.unitCount, targetCount = slot.targetItem == null ? 0 : slot.targetItem.unitCount;
            if (count != sourceCount || slot.targetItem != null && slot.targetItem != item)
            { Invalidate(item, "split_or_merge_batch_changed_retest"); if (slot.targetItem != null) Invalidate(slot.targetItem, "split_or_merge_batch_changed_retest"); }
            OperationBoundary.Touch(); int moved = slot.TryAcceptOnce(count);
            foreach (var child in source.childItems.Concat(destination.childItems)) if (!existing.Contains(child)) tracked.Add(child);
            var afterSource = Ledger(source, tracked); var afterDestination = Ledger(destination, tracked);
            var resultItem = slot.targetItem != null && slot.targetItem != item ? slot.targetItem :
                item.parentInventory == destination && count == sourceCount ? item :
                destination.childItems.FirstOrDefault(i => !existing.Contains(i));
            bool verified = source != destination && ActionVerification.TransferVerified(beforeSource, afterSource,
                beforeDestination, afterDestination, id, stackId, count, count - moved);
            if (source == destination) verified = moved == count && resultItem != null && pose != null &&
                (resultItem == item ? item.unitCount == sourceCount :
                    (!source.childItems.Contains(item) || item.unitCount == sourceCount - count) &&
                    resultItem.unitCount == (slot.targetItem == resultItem ? targetCount + count : count));
            if (pose != null) verified = verified && resultItem != null && resultItem.parentInventory == destination && AtPose(resultItem, pose);
            return new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                ["item_id"] = id, ["source_container_id"] = items.ContainerIdentity(source),
                ["destination_container_id"] = items.ContainerIdentity(destination), ["requested"] = count, ["moved"] = moved,
                ["source_before"] = beforeSource, ["source_after"] = afterSource,
                ["destination_before"] = beforeDestination, ["destination_after"] = afterDestination,
                ["pose"] = pose == null ? null : pose.DeepClone(),
                ["result_item_id"] = resultItem == null ? null : items.Identity(resultItem),
                ["result_occupied_cells"] = resultItem == null ? null : LayoutAccess.Cells(resultItem.modifiedShape) };
        }
        private ProductionAccess production;
        internal ProductionAccess Production { get { return production ?? (production = new ProductionAccess(items, this)); } }
        internal JObject Machine(JObject args) { return Production.Inspect(args); }
        private AutomationAccess automation;
        internal AutomationAccess Automation { get { return automation ?? (automation = new AutomationAccess(items, this)); } }
    }
}
