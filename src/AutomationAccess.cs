using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine.UI;

namespace APIbridge
{
    // REV12 native hopper callbacks and vending panels; never drives a nightly cycle.
    internal sealed class AutomationAccess
    {
        private readonly ItemSurface items;
        private readonly WorkbenchAccess bench;
        internal AutomationAccess(ItemSurface items, WorkbenchAccess bench) { this.items = items; this.bench = bench; }
        private GameItem Known(string id)
        {
            var item = items.StoredItems.Select(p => p.Key).FirstOrDefault(i => items.Identity(i) == id);
            if (item == null || !GeneralHelper.IsItemEffectivelyOwned(item)) throw new InvalidOperationException("owned_known_item_required");
            return item;
        }
        private GameItem Exposed(string id, string token = null)
        {
            bench.CheckInteraction();
            var item = items.Resolve(id, token);
            if (!GeneralHelper.IsItemEffectivelyOwned(item) || !bench.Reachable(item.handler))
                throw new InvalidOperationException("owned_reachable_item_required");
            return item;
        }
        private static void Hopper(GameItem item, bool intakeOnly = false)
        { if (intakeOnly ? !HopperHelper.IsIntake(item) : !HopperHelper.IsHopper(item)) throw new InvalidOperationException("native_hopper_required"); }
        private static CustomUIWindow Window(GameItem item)
        {
            var window = CustomUIManager.Instance?.GetWindow("intake_hopper");
            var active = typeof(HopperHelper).GetField("openItem", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            if (window == null || !window.IsVisible || !ReferenceEquals(active, item))
                throw new InvalidOperationException("open_this_intake_native_window_first");
            return window;
        }
        internal JObject InspectHopper(JObject args)
        {
            var item = Known((string)args["item_id"]); Hopper(item);
            var outlet = HopperHelper.IsIntake(item) ? HopperHelper.FindOutlet(item) : item;
            var linked = outlet != null && items.StoredItems.Any(p => p.Key == outlet);
            var result = new JObject { ["item_id"] = items.Identity(item), ["kind"] = HopperHelper.IsIntake(item) ? "intake" : "outlet",
                ["container_id"] = items.ContainerIdentity(item.parentInventory), ["linked"] = linked,
                ["outlet_item_id"] = linked ? items.Identity(outlet) : null,
                ["target_container_id"] = linked ? items.ContainerIdentity(outlet.parentInventory) : null,
                ["source"] = "native_player_hopper_settings_and_owned_storage", ["busy"] = HopperHelper.IsBusy };
            if (HopperHelper.IsIntake(item))
            {
                int order = HopperHelper.GetOrder(item), phase = HopperHelper.WindowOf(order);
                result["order"] = order; result["phase"] = phase;
                result["phase_name"] = phase == 1 ? "before_machines" : phase == 2 ? "after_regular_machines" : "after_late_machines";
                result["keep_per_identifier"] = HopperHelper.GetKeep(item);
                result["filter_mode"] = new[] { "all", "allow", "block" }[HopperHelper.GetFilterMode(item)];
                result["filter_identifiers"] = new JArray(HopperHelper.GetFilterList(item));
                result["on_add"] = HopperHelper.IsOnAdd(item); result["on_move"] = HopperHelper.IsOnMove(item);
                result["same_container"] = linked && item.parentInventory == outlet.parentInventory;
            }
            else result["intake_item_ids"] = new JArray(HopperHelper.FindIntakesOf(item).Where(i => items.StoredItems.Any(p => p.Key == i)).Select(items.Identity));
            return result;
        }
        internal JObject OpenHopper(JObject args)
        {
            var item = Exposed((string)args["item_id"], (string)args["item_token"]); Hopper(item, true);
            if (!item.MayActivateSlotItem() || !item.CanActivateSlotItem()) throw new InvalidOperationException("native_activation_unavailable");
            // OpenWindow toggles; do not accidentally close an already open window.
            var active = typeof(HopperHelper).GetField("openItem", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            if (!ReferenceEquals(active, item) || CustomUIManager.Instance?.GetWindow("intake_hopper")?.IsVisible != true)
            { OperationBoundary.Touch(); item.ActivateSlotItem(); }
            Window(item); return InspectHopper(args);
        }
        internal JObject ConfigureHopper(JObject args)
        {
            bench.CheckInteraction(); var item = Known((string)args["item_id"]); Hopper(item, true);
            var window = Window(item);
            int? order = (int?)args["order"], keep = (int?)args["keep_per_identifier"];
            if (order.HasValue && (order < 1 || order > 15) || keep.HasValue && (keep < 0 || keep > 20)) throw new ArgumentException("order_1_to_15_keep_0_to_20");
            string mode = (string)args["filter_mode"];
            if (mode != null && !new[] { "all", "allow", "block" }.Contains(mode)) throw new ArgumentException("filter_mode_all_allow_block");
            var filters = args["filter_item_ids"] as JArray;
            var ids = filters?.Select(t => Known((string)t)).ToArray();
            if (ids != null && ids.Any(i => HopperHelper.IsHopper(i) || String.IsNullOrEmpty(i.identifier))) throw new ArgumentException("filter_requires_owned_nonhopper_sample");
            var sliders = window.root.GetComponentsInChildren<Slider>();
            var toggles = window.root.GetComponentsInChildren<Toggle>();
            if (sliders.Length != 2 || toggles.Length < 5) throw new InvalidOperationException("native_hopper_ui_layout_changed");
            if (!bench.Reachable(sliders[0])) throw new InvalidOperationException("hopper_window_not_reachable");
            OperationBoundary.Touch();
            if (order.HasValue) sliders[0].value = order.Value;
            if (keep.HasValue) sliders[1].value = keep.Value;
            if (args["on_add"] != null) toggles[0].isOn = (bool)args["on_add"];
            if (args["on_move"] != null) toggles[1].isOn = (bool)args["on_move"];
            if (ids != null) HopperHelper.SetFilterList(item, ids.Select(i => i.identifier).ToList());
            if (mode != null) window.Get("filter_" + Array.IndexOf(new[] { "all", "allow", "block" }, mode)).SetBool(true, true);
            // Rebuild from the native settings so filter chips and captions stay consistent.
            window.Close(); HopperHelper.OpenWindow(item);
            var result = InspectHopper(args);
            bool verified = (!order.HasValue || HopperHelper.GetOrder(item) == order) && (!keep.HasValue || HopperHelper.GetKeep(item) == keep)
                && (mode == null || (string)result["filter_mode"] == mode)
                && (args["on_add"] == null || HopperHelper.IsOnAdd(item) == (bool)args["on_add"])
                && (args["on_move"] == null || HopperHelper.IsOnMove(item) == (bool)args["on_move"])
                && (ids == null || HopperHelper.GetFilterList(item).SequenceEqual(ids.Select(i => i.identifier).Distinct()));
            if (!verified) throw new InvalidOperationException("native_hopper_configuration_not_verified");
            result["verified"] = true; return result;
        }
        internal JObject LinkHopper(JObject args)
        {
            var item = Exposed((string)args["item_id"], (string)args["item_token"]); Hopper(item, true);
            GameItem outlet = null;
            if (args["outlet_item_id"]?.Type != JTokenType.Null && args["outlet_item_id"] != null)
            { outlet = Exposed((string)args["outlet_item_id"], (string)args["outlet_item_token"]); if (!HopperHelper.CanLink(item, outlet)) throw new InvalidOperationException("native_hopper_pair_rejected"); }
            OperationBoundary.Touch(); if (outlet == null) HopperHelper.Unlink(item); else HopperHelper.Link(item, outlet);
            if (HopperHelper.FindOutlet(item) != outlet) throw new InvalidOperationException("hopper_link_not_verified");
            var result = InspectHopper(args); result["verified"] = true; return result;
        }
        internal JObject RunHopper(JObject args)
        {
            bench.CheckInteraction(); var item = Known((string)args["item_id"]); Hopper(item, true); var window = Window(item);
            var button = window.root.GetComponentsInChildren<Button>().FirstOrDefault(b => b.IsInteractable() && bench.Reachable(b));
            if (button == null) throw new InvalidOperationException("hopper_window_not_reachable");
            var before = InspectHopper(args); OperationBoundary.Touch(); int moved = HopperHelper.RunAndRecord(item);
            return new JObject { ["item_id"] = items.Identity(item), ["moved_units"] = moved, ["before"] = before,
                ["source"] = "native_manual_transfer_button_RunAndRecord", ["nightly_cycle_invoked"] = false };
        }
        internal JObject CloseHopper()
        {
            bench.CheckInteraction(); var window = CustomUIManager.Instance?.GetWindow("intake_hopper");
            if (window?.IsVisible == true) { OperationBoundary.Touch(); window.Close(); }
            return new JObject { ["closed"] = CustomUIManager.Instance?.GetWindow("intake_hopper")?.IsVisible != true };
        }
        internal JObject InspectVending(JObject args)
        {
            var item = Known((string)args["item_id"]);
            if (item.identifier != "vending_machine" && item.identifier != "vending_fountain") throw new InvalidOperationException("native_vending_machine_required");
            var machine = bench.Production.Inspect(args);
            machine["cash_stored"] = item.GetTagReadonly(VendingMachineHelper.VENDING_CASH).GetInt();
            machine["cash_source"] = "same_balance_as_native_cash_label_not_player_wallet";
            machine["sale_drive"] = item.identifier == "vending_fountain" ? "normal_late_nightly_cycle" : "normal_regular_nightly_cycle";
            machine["income_policy"] = "earned_cash_stays_in_machine_until_native_collection";
            return machine;
        }
        internal JObject OpenVending(JObject args)
        {
            bench.CheckInteraction(); var item = Known((string)args["item_id"]); InspectVending(args);
            bool goods = item.identifier == "vending_machine";
            var installed = goods ? EmporiumEntry.Instance.vendingMachineElement.childItem : EmporiumEntry.Instance.vendingFountainElement.childItem;
            bool unlocked = goods ? PlayerStore.Instance.isVendingMachineUnlocked : PlayerStore.Instance.isVendingFountainUnlocked;
            var control = goods ? (UnityEngine.Component)StoreVendingMachine.Instance : StoreVendingFountain.Instance;
            if (installed != item || !unlocked || control == null || !control.gameObject.activeInHierarchy || Interactable.isPaused || ModHelper.IsOutsideStore())
                throw new InvalidOperationException("installed_unlocked_in_store_vending_required");
            if (!item.contentWindow.IsVisible())
            {
                OperationBoundary.Touch();
                if (goods) StoreVendingMachine.Instance.OnClick(); else StoreVendingFountain.Instance.OnClick();
            }
            return new JObject { ["item_id"] = items.Identity(item), ["open"] = item.contentWindow.IsVisible(),
                ["source"] = "native_fixed_store_vending_OnClick_window_entry" };
        }
        internal JObject CollectVending(JObject args)
        {
            var item = Known((string)args["item_id"]);
            InspectVending(args); bench.CheckInteraction();
            if (item.contentWindow?.IsVisible() != true) throw new InvalidOperationException("open_native_vending_window_first");
            var buttons = item.contentWindow.handler.GetComponentsInChildren<TreeNodeRender>().Where(n => n.element is MachineryButton && n.FindParentWindow() == item.contentWindow && PlayerSurface.Visible(n) && bench.Reachable(n)).ToArray();
            if (buttons.Length != 1) throw new InvalidOperationException("reachable_native_cash_button_required");
            var button = (MachineryButton)buttons[0].element;
            if (button.isDisabled || button.isHidden || button.requiresHold) throw new InvalidOperationException("native_cash_button_unavailable");
            int cash = PlayerStore.Instance.GetCash(), stored = item.GetTagReadonly(VendingMachineHelper.VENDING_CASH).GetInt();
            OperationBoundary.Touch(); button.Hover(); button.Press(); button.Select();
            int after = item.GetTagReadonly(VendingMachineHelper.VENDING_CASH).GetInt();
            bool verified = after == 0 && PlayerStore.Instance.GetCash() - cash == stored;
            if (!verified) throw new InvalidOperationException("vending_collection_not_verified");
            return new JObject { ["verified"] = true, ["item_id"] = items.Identity(item), ["machine_kind"] = item.identifier,
                ["collected"] = stored, ["cash_before"] = cash, ["cash_after"] = PlayerStore.Instance.GetCash(), ["cash_stored_after"] = after };
        }
        internal JObject Prepare(JObject args)
        {
            string kind = (string)args["kind"];
            if (kind != "vending_machine" && kind != "vending_fountain") throw new ArgumentException("fixture_kind_vending_machine_or_vending_fountain");
            if (kind == "vending_machine" ? PlayerStore.Instance.isVendingMachineUnlocked : PlayerStore.Instance.isVendingFountainUnlocked) throw new InvalidOperationException("already_unlocked_no_duplicate_fixture");
            OperationBoundary.Touch();
            if (kind == "vending_machine") VendingMachineHelper.UnlockVendingMachine(); else VendingFountainHelper.UnlockVendingFountain();
            return new JObject { ["development_fixture"] = true, ["kind"] = kind, ["source"] = "native_unlock_test_fixture", ["sales_performed"] = false };
        }
    }
}
