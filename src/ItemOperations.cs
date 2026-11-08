using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    // Item callbacks, not injected state changes. Explicit confirmation stays bound to its originating item.
    internal sealed class ItemOperations
    {
        private readonly ItemSurface items;
        private readonly WorkbenchAccess bench;
        private GameItemElement labelTool, labelTarget, pendingItem;
        private string pendingId, pendingText, labelSignature;
        private int pendingFrame;
        private object pendingConfirm, pendingCancel;
        private Dictionary<GameItem, JObject> pendingBefore;
        internal ItemOperations(ItemSurface i, WorkbenchAccess b) { items = i; bench = b; }
        internal void Bind(GameItemElement source, GameItemElement target)
        {
            if (source.identifier == "labeler" && LabelTarget(false) == target || source.identifier == "labeler_blue" && LabelTarget(true) == target)
            { labelTool = source; labelTarget = target; labelSignature = null; }
        }
        private static GameItem LabelTarget(bool blue)
        {
            if (blue)
                return LabelerBlueUIManager.Instance == null ? null : (GameItem)typeof(LabelerBlueUIManager).GetField("curItem", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(LabelerBlueUIManager.Instance);
            return LabelerUIManager.Instance == null ? null : (GameItem)typeof(LabelerUIManager).GetField("curItem", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(LabelerUIManager.Instance);
        }
        internal Dictionary<GameItem, JObject> Snapshot()
        {
            var roots = new[] { EmporiumEntry.Instance.invElement, EmporiumEntry.Instance.frontInvinvElement,
                EmporiumEntry.Instance.backInvinvElement, EmporiumEntry.Instance.backInvinvElementCounter };
            var result = new Dictionary<GameItem, JObject>();
            foreach (var root in roots)
                foreach (var item in GraphUtils.FindChildrenType<GameItem>(root))
                {
                    var e = item as GameItemElement;
                    if (e == null || e.IsDestroyed() || item.IsTag("ITEM_BEHIND_LOCK_TAG") || !GeneralHelper.IsItemEffectivelyOwned(item)) continue;
                    result[item] = new JObject { ["item_id"] = items.Identity(item), ["label"] = item.GetDisplayName(true),
                        ["count"] = item.unitCount, ["container_id"] = items.ContainerIdentity(item.parentInventory),
                        ["text"] = e.HasTooltip() ? ToolAccess.Clean(e.GetTooltip().nakedText) : null };
                }
            return result;
        }
        internal JObject Delta(Dictionary<GameItem, JObject> before)
        {
            var after = Snapshot();
            var created = new JArray(after.Where(p => !before.ContainsKey(p.Key)).Select(p => p.Value));
            var removed = new JArray(before.Where(p => !after.ContainsKey(p.Key)).Select(p => p.Value));
            var changed = new JArray(after.Where(p => before.ContainsKey(p.Key) && !JToken.DeepEquals(before[p.Key], p.Value))
                .Select(p => new JObject { ["before"] = before[p.Key], ["after"] = p.Value }));
            return new JObject { ["created"] = created, ["removed"] = removed, ["changed"] = changed,
                ["observed_change"] = created.Count + removed.Count + changed.Count > 0,
                ["source"] = "owned_native_inventory_and_ordinary_tooltip_delta_no_hidden_answers" };
        }
        internal JObject Activate(JObject args, bool toggle = false)
        {
            bench.CheckInteraction();
            var item = items.Resolve((string)args["item_id"], (string)args["item_token"]);
            var modal = GenericConfirmationUIManager.Instance;
            if (modal != null && modal.panel.activeInHierarchy) throw new InvalidOperationException("resolve_existing_confirmation_first");
            string customer = null;
            if (!toggle && item.identifier == "aug_scanner")
            {
                var current = PlayerStore.Instance.currentClientInstance;
                customer = current == null ? null : "customer:" + current.GetHashCode();
                if (customer == null || !PlayerStore.Instance.isClientArrived || (string)args["customer_id"] != customer)
                    throw new InvalidOperationException("current_arrived_customer_id_required");
            }
            if (GeneralHelper.IsDisplayOnly(item) || !GeneralHelper.IsItemEffectivelyOwned(item) ||
                (toggle ? !item.MayToggleSlotItem() || !item.CanToggleSlotItem() : !item.MayActivateSlotItem() || !item.CanActivateSlotItem()))
                throw new InvalidOperationException("native_item_toggle_or_activation_unavailable");
            var before = Snapshot(); var id = items.Identity(item);
            if (!toggle && item.identifier != "aug_scanner" && item.identifier != "water_test_strip") bench.Invalidate(item, "native_activation_retest");
            OperationBoundary.Touch();
            if (toggle) item.ToggleSlotItem(); else item.ActivateSlotItem();
            var delta = Delta(before);
            bool confirmation = modal != null && modal.panel.activeInHierarchy;
            if (confirmation)
            { pendingItem = item; pendingBefore = before; pendingId = Guid.NewGuid().ToString("N"); pendingText = null; pendingFrame = Time.frameCount;
                pendingConfirm = typeof(GenericConfirmationUIManager).GetField("onConfirm", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(modal);
                pendingCancel = typeof(GenericConfirmationUIManager).GetField("onCancel", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(modal); }
            return new JObject { ["status"] = confirmation ? "awaiting_confirmation" : (bool)delta["observed_change"] ? "completed" : "invoked",
                ["item_id"] = id, ["customer_id"] = customer, ["delta"] = delta, ["confirmation"] = Confirmation(), ["verification"] = "observed_inventory_effect_only" };
        }
        internal JObject Confirmation()
        {
            var ui = GenericConfirmationUIManager.Instance;
            if (pendingId == null || ui == null || !ui.panel.activeInHierarchy || Time.frameCount - pendingFrame < 2)
                return new JObject { ["available"] = false };
            if (!ReferenceEquals(pendingConfirm, typeof(GenericConfirmationUIManager).GetField("onConfirm", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ui)) ||
                !ReferenceEquals(pendingCancel, typeof(GenericConfirmationUIManager).GetField("onCancel", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ui)))
                return new JObject { ["available"] = false, ["reason"] = "originating_confirmation_replaced" };
            string text = ToolAccess.Clean(ui.bodyTMP.text);
            if (pendingText != text) { pendingId = Guid.NewGuid().ToString("N"); pendingText = text; }
            return new JObject { ["available"] = true, ["confirmation_id"] = pendingId, ["item_id"] = items.Identity(pendingItem),
                ["body"] = text, ["confirm"] = ToolAccess.Clean(ui.confirmButtonTMP.text), ["cancel"] = ToolAccess.Clean(ui.cancelButtonTMP.text) };
        }
        internal JObject Confirm(JObject args)
        {
            var current = Confirmation();
            if ((bool?)current["available"] != true || (string)args["confirmation_id"] != pendingId)
                throw new InvalidOperationException("fresh_item_confirmation_required");
            var ui = GenericConfirmationUIManager.Instance;
            var button = (bool?)args["accept"] == true ? ui.confirmButton : ui.cancelButton;
            if (!button.activeInHierarchy || !bench.Reachable(button.transform)) throw new InvalidOperationException("confirmation_not_reachable");
            var item = pendingItem; var before = pendingBefore;
            if (item.IsDestroyed()) throw new InvalidOperationException("confirmation_source_changed");
            pendingId = null; pendingItem = null; pendingBefore = null;
            OperationBoundary.Touch();
            if ((bool?)args["accept"] == true) ui.ConfirmButtonPressed(); else ui.CancelButtonPressed();
            return new JObject { ["status"] = "completed", ["accepted"] = (bool?)args["accept"] == true, ["delta"] = Delta(before),
                ["confirmation_closed"] = !ui.panel.activeInHierarchy };
        }
        internal JObject Labels(JObject args)
        {
            if (labelTarget == null || labelTool == null || labelTarget.IsDestroyed() || labelTool.IsDestroyed() ||
                !GeneralHelper.IsItemEffectivelyOwned(labelTarget) || items.Identity(labelTarget) != (string)args["item_id"]) throw new InvalidOperationException("use_actual_labeler_on_this_target_first");
            bool blue = labelTool.identifier == "labeler_blue";
            if (LabelTarget(blue) != labelTarget || !(blue ? LabelerBlueUIManager.Instance.panel : LabelerUIManager.Instance.panel).activeInHierarchy)
                throw new InvalidOperationException("bound_labeler_panel_closed_or_changed");
            var rows = new JArray();
            if (!blue)
                foreach (var element in LabelerUIManager.Instance.verticalLayoutGroup.GetComponentsInChildren<LabelerElement>())
                    if (element.gameObject.activeInHierarchy)
                        rows.Add(new JObject { ["category"] = ToolAccess.Clean(element.featureName.text),
                            ["current"] = ToolAccess.Clean(element.currentFeatureDisplay.text), ["selected"] = element.dropdown.value,
                            ["options"] = new JArray(element.dropdown.options.Select(o => ToolAccess.Clean(o.text))) });
            string signature = rows.ToString(Newtonsoft.Json.Formatting.None) + ":" + (blue ? LabelerBlueUIManager.Instance.inputField.text : "");
            if (labelSignature != signature) { labelSignature = signature; labelQuote = Guid.NewGuid().ToString("N"); }
            return new JObject { ["item_id"] = items.Identity(labelTarget), ["kind"] = blue ? "custom_name" : "condition_labels",
                ["quote_id"] = labelQuote, ["rows"] = rows, ["text"] = blue ? LabelerBlueUIManager.Instance.inputField.text : null,
                ["character_limit"] = blue ? LabelerBlueUIManager.Instance.inputField.characterLimit : 0,
                ["label_is_measurement"] = false };
        }
        private string labelQuote;
        internal JObject SetLabel(JObject args)
        {
            var current = Labels(args);
            if ((string)args["quote_id"] != labelQuote) throw new InvalidOperationException("fresh_single_use_label_quote_required");
            bool blue = labelTool.identifier == "labeler_blue";
            string text = (string)args["text"];
            LabelerElement chosen = null;
            int index = (int?)args["index"] ?? -1;
            if (blue)
            {
                int max = LabelerBlueUIManager.Instance.inputField.characterLimit;
                if (text == null || text.Any(char.IsControl) || text.Contains("<") || text.Contains(">") || text.Length > (max > 0 ? max : 128))
                    throw new ArgumentException("invalid_label_text");
                if (!bench.Reachable(LabelerBlueUIManager.Instance.inputField)) throw new InvalidOperationException("label_input_not_reachable");
            }
            else
            {
                var matching = LabelerUIManager.Instance.verticalLayoutGroup.GetComponentsInChildren<LabelerElement>()
                    .Where(e => e.gameObject.activeInHierarchy && ToolAccess.Clean(e.featureName.text) == (string)args["category"]).ToArray();
                if (matching.Length != 1 || index < 0 || index >= matching[0].dropdown.options.Count) throw new ArgumentException("invalid_unique_label_category_or_option");
                chosen = matching[0];
                if (!chosen.dropdown.IsInteractable() || !bench.Reachable(chosen.dropdown)) throw new InvalidOperationException("label_dropdown_not_reachable");
            }
            labelQuote = null; labelSignature = null; OperationBoundary.Touch();
            if (blue)
            {
                var ui = LabelerBlueUIManager.Instance;
                ui.inputField.SetTextWithoutNotify(text); ui.OnEditEnd(text);
                ui.CloseUI();
            }
            else
            {
                chosen.dropdown.SetValueWithoutNotify(index); chosen.OnDropdownValueChanged();
            }
            return new JObject { ["status"] = "completed", ["item_id"] = items.Identity(labelTarget), ["label_is_measurement"] = false,
                ["text"] = labelTarget.HasTooltip() ? labelTarget.GetTooltip().nakedText : null };
        }
        internal JObject CloseLabel()
        {
            if (labelTarget == null) return new JObject { ["open"] = false };
            bool blue = labelTool.identifier == "labeler_blue";
            if (LabelTarget(blue) == labelTarget)
            {
                OperationBoundary.Touch();
                if (blue) { StoreUIManager.Instance.StopTyping(); LabelerBlueUIManager.Instance.CloseUI(); } else LabelerUIManager.Instance.CloseUI();
            }
            labelTarget = labelTool = null; labelQuote = labelSignature = null;
            return new JObject { ["open"] = false };
        }
        internal JObject Prepare(JObject args)
        {
            string scenario = (string)args["scenario"];
            if (scenario == "crate_sample" || scenario == "water_offer")
            {
                var client = PlayerStore.Instance.currentClientInstance;
                if (scenario == "water_offer" && (client == null || !PlayerStore.Instance.isClientArrived || (int)client.GetClientBlueprint().clientIntent != 2))
                    throw new InvalidOperationException("water_offer_requires_current_native_seller");
                OperationBoundary.Touch();
                var sample = scenario == "crate_sample" ? PreBuiltItemHelper.LootCrateEngineering() : DirectoryMaster.Item("water_jug");
                if (scenario == "water_offer")
                {
                    WaterHelper.AddLiquid(sample, global::Liquid.LIQUID_WATER, 900000);
                    WaterHelper.AddLiquid(sample, global::Liquid.LIQUID_PHYSICAL_CONTAMINANT, 100000);
                }
                ModHelper.SetItemOwnerShip(sample, scenario != "water_offer");
                if (scenario == "crate_sample")
                {
                    ModHelper.MoveItemToInventory(sample);
                    if (sample.parentInventory == null) ModHelper.MoveItemToBackCounter(sample);
                }
                else ModHelper.MoveItemToFrontCounter(sample);
                if (sample.parentInventory == null) throw new InvalidOperationException("fixture_placement_failed_check_inventory_before_retry");
                return new JObject { ["development_fixture"] = true, ["scenario"] = scenario, ["item_id"] = items.Identity(sample), ["player_knowledge_granted"] = false };
            }
            var item = items.Resolve((string)args["item_id"], null);
            if (!GeneralHelper.IsItemEffectivelyOwned(item)) throw new InvalidOperationException("fixture_requires_owned_item");
            if (scenario == "damaged_cage" && item.IsTag("CAGE_TAG"))
            {
                OperationBoundary.Touch(); item.ModifyTag("CAGE_HEALTH_TAG", state => state.SetInt(40));
            }
            else if (scenario == "stuck_module" && item.IsTag(ModuleHelper.MODULE_TAG))
            {
                OperationBoundary.Touch(); ModuleHelper.SetModuleStuck(item);
            }
            else throw new InvalidOperationException("fixture_case_or_item_not_supported");
            bench.Invalidate(item, "explicit_development_fixture_retest");
            return new JObject { ["development_fixture"] = true, ["item_id"] = items.Identity(item), ["scenario"] = scenario,
                ["player_knowledge_granted"] = false };
        }
        internal JObject Liquid(JObject args)
        {
            bench.CheckInteraction();
            var source = items.Resolve((string)args["item_id"], (string)args["item_token"]);
            var target = items.Resolve((string)args["target_item_id"], (string)args["target_item_token"]);
            if (source == target || !source.IsTag(WaterHelper.LIQUID_CONTAINER_TAG) || !target.IsTag(WaterHelper.LIQUID_CONTAINER_TAG) ||
                !GeneralHelper.IsItemEffectivelyOwned(source) || !GeneralHelper.IsItemEffectivelyOwned(target)) throw new InvalidOperationException("two_distinct_owned_liquid_containers_required");
            bool draw = source.IsTag(WaterHelper.LIQUID_CONTAINER_DROPPER_TAG) && WaterHelper.IsEmpty(source);
            var from = draw ? target : source; var to = draw ? source : target;
            var measure = source.IsTag(WaterHelper.GRADUATED_CONTAINER_TAG) ? source : target.IsTag(WaterHelper.GRADUATED_CONTAINER_TAG) ? target : null;
            if (measure == null || WaterHelper.GetFilterItem(to) != null) throw new InvalidOperationException("graduated_endpoint_and_unfiltered_destination_required");
            int beforeFrom = WaterHelper.GetTotalVolume(from), beforeTo = WaterHelper.GetTotalVolume(to);
            int amount = Math.Min(beforeFrom, WaterHelper.GetTotalCapacityML(to) * 1000 - beforeTo);
            if (amount <= 0) throw new InvalidOperationException("native_liquid_transfer_empty_or_full");
            // Fixed capacity operation only. Do not make an arbitrary amount-setting API from hidden volumes.
            if (args["amount_ml"] != null)
            {
                decimal requested = (decimal)args["amount_ml"];
                if (requested <= 0 || requested * 1000 != amount) throw new InvalidOperationException("requested_amount_not_native_full_transfer_use_matching_measuring_container");
            }
            var result = bench.Use(args);
            int afterFrom = WaterHelper.GetTotalVolume(from), afterTo = WaterHelper.GetTotalVolume(to);
            bool verified = beforeFrom - afterFrom == amount && afterTo - beforeTo == amount;
            result["status"] = verified ? "completed" : "outcome_unknown"; result["verified"] = verified;
            result["direction"] = draw ? "dropper_draw" : "pour"; result["transferred_ml"] = amount / 1000m;
            result["precision"] = "native_full_transfer_measured_by_graduated_endpoint_no_arbitrary_dose";
            return result;
        }
    }
}
