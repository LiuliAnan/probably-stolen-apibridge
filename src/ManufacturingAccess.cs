using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    // REV13: current native machinery widgets and the visible chemical recipe picker.
    // Does not call production cycles, read sample composition or invent recipe success.
    internal sealed class ManufacturingAccess
    {
        private readonly ItemSurface items;
        private readonly WorkbenchAccess bench;
        internal ManufacturingAccess(ItemSurface items, WorkbenchAccess bench) { this.items = items; this.bench = bench; }
        private GameItem Known(JObject args)
        {
            var item = items.StoredItems.Select(p => p.Key).FirstOrDefault(i => items.Identity(i) == (string)args["item_id"]);
            if (item == null || !GeneralHelper.IsItemEffectivelyOwned(item) || LockHelper.IsCurrentlyLocked(item))
                throw new InvalidOperationException("owned_unlocked_known_machine_required");
            return item;
        }
        private TreeNodeRender[] Nodes(GameItem item)
        {
            if (item.contentWindow == null || !item.contentWindow.IsVisible()) return new TreeNodeRender[0];
            return item.contentWindow.handler.GetComponentsInChildren<TreeNodeRender>()
                .Where(n => n.FindParentWindow() == item.contentWindow && PlayerSurface.Visible(n)).ToArray();
        }
        private bool WidgetReachable(TreeNodeRender node, int? tabIndex = null)
        {
            var tabs = node.element as MachineryTabs;
            if (tabs != null)
            {
                // The tabs root includes the page. Only the strip's actual click
                // plates can authorize a tab change, never a visible page control.
                var plates = node.GetComponentsInChildren<TreeNodeRender>()
                    .Where(c => c != node && !c.transform.IsChildOf(tabs.inner.transform)
                        && c.image != null && c.image.isActiveAndEnabled && c.image.raycastTarget
                        && c.eventHandler != null).ToArray();
                if (plates.Length != tabs.count) return false;
                return tabIndex.HasValue ? tabIndex.Value >= 0 && tabIndex.Value < plates.Length
                    && bench.Reachable(plates[tabIndex.Value]) : plates.Any(p => bench.Reachable(p));
            }
            if (node.element is MachineryRadioButton)
                // A checkbox's text can be wider than its clickable plate.
                return node.GetComponentsInChildren<TreeNodeRender>().Any(c => c != node
                    && c.image != null && c.image.isActiveAndEnabled && c.image.raycastTarget
                    && c.eventHandler != null && bench.Reachable(c));
            return bench.Reachable(node);
        }
        internal JObject Controls(JObject args)
        {
            var item = Known(args); var result = new JArray();
            foreach (var n in Nodes(item))
            {
                JObject c = null;
                var button = n.element as MachineryButton;
                var radio = n.element as MachineryRadioButton;
                var slider = n.element as MachinerySlider;
                var range = n.element as MachineryRangeSlider;
                var tabs = n.element as MachineryTabs;
                if (button != null && !button.isHidden)
                    c = new JObject { ["kind"] = "button", ["text"] = button.text, ["description"] = button.description,
                        ["disabled"] = button.isDisabled, ["requires_hold"] = button.requiresHold };
                else if (radio != null && !radio.isHidden)
                    c = new JObject { ["kind"] = "radio", ["text"] = radio.text, ["description"] = radio.description,
                        ["value"] = radio.isOn, ["grouped"] = radio.group != null, ["disabled"] = radio.isDisabled };
                else if (slider != null)
                    c = new JObject { ["kind"] = "slider", ["description"] = slider.description, ["value"] = slider.value,
                        ["min"] = slider.min, ["max"] = slider.max, ["step"] = slider.step, ["disabled"] = slider.isDisabled };
                else if (range != null)
                    c = new JObject { ["kind"] = "range", ["description"] = range.description,
                        ["value"] = new JArray(range.low, range.high), ["min"] = range.min,
                        ["max"] = range.max, ["step"] = range.step, ["disabled"] = range.isDisabled };
                else if (tabs != null)
                    c = new JObject { ["kind"] = "tabs", ["captions"] = new JArray(Enumerable.Range(0, tabs.count).Select(tabs.GetCaption)),
                        ["selected_index"] = tabs.selected, ["tab_available"] = new JArray(Enumerable.Range(0, tabs.count).Select(i => WidgetReachable(n, i))), ["disabled"] = false };
                if (c == null) continue;
                c["control_id"] = n.GetInstanceID().ToString();
                c["available"] = !(bool)c["disabled"] && (bool?)c["requires_hold"] != true && WidgetReachable(n);
                result.Add(c);
            }
            return new JObject { ["item_id"] = items.Identity(item), ["window_open"] = item.contentWindow?.IsVisible() == true,
                ["controls"] = result, ["source"] = "currently_visible_native_widgets", ["business_completion_verified"] = false };
        }
        internal JObject Control(JObject args)
        {
            bench.CheckInteraction(); var item = Known(args);
            var n = Nodes(item).SingleOrDefault(x => x.GetInstanceID().ToString() == (string)args["control_id"]);
            if (n == null || !WidgetReachable(n)) throw new InvalidOperationException("current_reachable_native_control_required");
            var button = n.element as MachineryButton; var radio = n.element as MachineryRadioButton;
            var slider = n.element as MachinerySlider; var tabs = n.element as MachineryTabs;
            var range = n.element as MachineryRangeSlider;
            if (button != null)
            {
                if (button.isDisabled || button.isHidden || button.requiresHold) throw new InvalidOperationException("native_button_unavailable_or_requires_hold");
                bench.InvalidateAll("native_machine_control_retest"); OperationBoundary.Touch();
                button.Hover(); button.Press(); button.Select();
            }
            else if (radio != null)
            {
                if (radio.isDisabled || radio.isHidden || args["value"]?.Type != JTokenType.Boolean || (radio.group != null && !(bool)args["value"]))
                    throw new ArgumentException("available_radio_requires_boolean_group_select_true");
                OperationBoundary.Touch(); radio.SetOn((bool)args["value"], true);
            }
            else if (slider != null)
            {
                float value = (float)args["value"];
                if (slider.isDisabled || float.IsNaN(value) || float.IsInfinity(value) || value < slider.min || value > slider.max)
                    throw new ArgumentException("available_slider_value_in_native_range_required");
                OperationBoundary.Touch(); slider.SetValue(value, true); slider.onReleased?.Invoke(slider.value);
            }
            else if (range != null)
            {
                var values = args["value"] as JArray;
                if (values == null || values.Count != 2 || values.Any(v => v.Type != JTokenType.Integer && v.Type != JTokenType.Float))
                    throw new ArgumentException("native_range_requires_two_numbers");
                float low = (float)values[0], high = (float)values[1];
                if (range.isDisabled || float.IsNaN(low) || float.IsInfinity(low) || float.IsNaN(high) || float.IsInfinity(high)
                    || low < range.min || high > range.max || low > high)
                    throw new ArgumentException("available_range_values_in_native_order_and_bounds_required");
                OperationBoundary.Touch(); range.SetValues(low, high, true); range.onReleased?.Invoke(range.low, range.high);
            }
            else if (tabs != null)
            {
                int value = (int)args["value"];
                if (value < 0 || value >= tabs.count) throw new ArgumentException("native_tab_index_out_of_range");
                if (!WidgetReachable(n, value)) throw new InvalidOperationException("requested_native_tab_not_reachable");
                OperationBoundary.Touch(); tabs.Select(value, true);
            }
            else throw new InvalidOperationException("unsupported_native_control");
            return new JObject { ["status"] = "invoked", ["item_id"] = items.Identity(item), ["control_id"] = args["control_id"],
                ["business_completion_verified"] = false, ["verification"] = "inspect_actual_inventory_power_progress_or_tool_result_do_not_replay" };
        }
        private GameItem RecipeMachine(JObject args)
        {
            var item = Known(args); var ui = ChemFinisherUIManager.Instance;
            if (item.identifier != "chem_finisher" || ui?.UIPanel?.activeInHierarchy != true || ui.currentItem != item)
                throw new InvalidOperationException("open_this_machine_native_recipe_picker_first");
            return item;
        }
        internal JObject Recipes(JObject args)
        {
            var item = RecipeMachine(args);
            var rows = ChemFinisherUIManager.Instance.LayoutGroup.GetComponentsInChildren<ChemFinishElement>()
                .Where(e => e.gameObject.activeInHierarchy).Select(e => new JObject { ["recipe_id"] = e.identifier,
                    ["name"] = ToolAccess.Clean(e.displayTMP.text), ["volume_text"] = ToolAccess.Clean(e.volumeTMP.text),
                    ["dry_text"] = ToolAccess.Clean(e.dryTMP.text), ["available"] = bench.Reachable(e) });
            return new JObject { ["item_id"] = items.Identity(item), ["recipes"] = new JArray(rows), ["source"] = "current_native_recipe_picker" };
        }
        internal JObject RecipeSelect(JObject args)
        {
            bench.CheckInteraction(); var item = RecipeMachine(args); var ui = ChemFinisherUIManager.Instance;
            var row = ui.LayoutGroup.GetComponentsInChildren<ChemFinishElement>().SingleOrDefault(e =>
                e.identifier == (string)args["recipe_id"] && e.gameObject.activeInHierarchy && bench.Reachable(e));
            if (row == null) throw new InvalidOperationException("visible_reachable_recipe_required");
            OperationBoundary.Touch(); ui.OnChemRecipeSelected(row.identifier); ui.HideUI();
            return new JObject { ["status"] = "invoked", ["item_id"] = items.Identity(item), ["recipe_id"] = row.identifier,
                ["production_performed"] = false, ["verification"] = "read_native_target_and_status_before_pressing_finish" };
        }
    }
}
