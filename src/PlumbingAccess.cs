using System;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // The two shop fixtures are native item targets, not inventory drop destinations.
    internal sealed class PlumbingAccess
    {
        private readonly ItemSurface items;
        private readonly WorkbenchAccess bench;
        internal PlumbingAccess(ItemSurface items, WorkbenchAccess bench) { this.items = items; this.bench = bench; }

        internal JObject Use(JObject args, bool fill)
        {
            bench.CheckInteraction();
            foreach (var arg in args.Properties())
                if (arg.Name != "item_id" && arg.Name != "item_token" && arg.Name != "expected_state_version")
                    throw new ArgumentException("plumbing_only_accepts_item_id_item_token_expected_state_version");
            if (args["item_token"]?.Type != JTokenType.String || string.IsNullOrEmpty((string)args["item_token"]))
                throw new ArgumentException("item_token_required");
            var item = items.Resolve((string)args["item_id"], (string)args["item_token"]);
            if (item.unitCount != 1 || !item.IsTag(WaterHelper.LIQUID_CONTAINER_TAG) || GeneralHelper.IsDisplayOnly(item) ||
                !GeneralHelper.IsItemEffectivelyOwned(item) || !WaterHelper.CanUseWaterContainer(item))
                throw new InvalidOperationException("single_owned_liquid_container_required");

            var entry = EmporiumEntry.Instance;
            var fixture = (fill ? entry.faucet : entry.drain) as GameItemElement;
            var window = fill ? entry.faucetWindow : entry.drainInvWindow;
            var slot = fill ? entry.faucetElement : entry.drainInvElement;
            if (fixture == null || fixture == item || fixture.IsDestroyed() || slot == null || fixture.parentInventory != slot ||
                window == null || !window.IsVisible() || items.Find(fixture) == null || GeneralHelper.IsDisplayOnly(fixture) ||
                !(fill ? WaterHelper.IsFaucet(fixture) : WaterHelper.IsDrain(fixture)))
                throw new InvalidOperationException(fill ? "native_faucet_not_exposed" : "native_drain_not_exposed");
            if (fill && !(NetworkUpgrade.GetUpgradeById("RUSTWATER_TAP").IsUnlocked() || NetworkUpgrade.GetUpgradeById("GUTTERFLOW_TAP").IsUnlocked()))
                throw new InvalidOperationException("native_faucet_not_unlocked");
            if (fill && WaterHelper.IsFull(item)) throw new InvalidOperationException("native_liquid_container_full");
            if (!fill && WaterHelper.IsEmpty(item)) throw new InvalidOperationException("native_liquid_container_empty");

            var manager = ItemBehaviourManager.current;
            if (!WorkbenchAccess.CanUseTarget(item, fixture, manager)) throw new InvalidOperationException("native_target_unavailable");
            var parent = item.parentInventory;
            string id = items.Identity(item);
            var store = PlayerStore.Instance;
            var cash = store.GetCash();
            int before = WaterHelper.GetTotalVolume(item);
            bool graduated = item.IsTag(WaterHelper.GRADUATED_CONTAINER_TAG);
            var filter = fill ? WaterHelper.GetFilterItem(item) : null;
            bench.Invalidate(item, "plumbing_changed_sample_retest");
            if (filter != null) bench.Invalidate(filter, "native_faucet_may_use_filter_retest");
            WorkbenchAccess.InvokeTarget(item, fixture, manager);

            bool sameItem = store == PlayerStore.Instance && !item.IsDestroyed() && item.parentInventory == parent &&
                item.unitCount == 1 && GeneralHelper.IsItemEffectivelyOwned(item);
            int after = sameItem ? WaterHelper.GetTotalVolume(item) : 0;
            bool verified = sameItem && store.GetCash() == cash && (fill
                ? after > before && WaterHelper.IsFull(item)
                : after == 0 && after < before && WaterHelper.IsEmpty(item));
            var result = new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                ["item_id"] = id, ["fixture"] = fill ? "faucet" : "drain", ["operation"] = fill ? "fill_to_capacity" : "empty_container",
                ["source"] = "native_item_target_then_same_container_volume_and_cash_verification" };
            if (!verified) result["reason"] = "native_plumbing_effect_not_verified_do_not_replay";
            // A non-graduated vessel does not expose a precision volume reading through this interface.
            if (verified && graduated)
            {
                result["before_ml"] = before / 1000m;
                result["after_ml"] = after / 1000m;
                result["transferred_ml"] = Math.Abs(after - before) / 1000m;
            }
            return result;
        }
    }
}
