using System;
using Newtonsoft.Json.Linq;

// Minimal native doubles. Live plumbing_acceptance.py verifies the actual callbacks and UI.
internal sealed class GameItemElement
{
    internal int unitCount = 1, volume, capacity = 25000;
    internal object parentInventory = new object();
    internal bool owned = true, graduated = true, liquid = true, destroyed;
    internal GameItemElement filter;
    internal bool IsTag(string tag) { return tag == WaterHelper.GRADUATED_CONTAINER_TAG ? graduated : liquid; }
    internal bool IsDestroyed() { return destroyed; }
}
internal sealed class PixelWindow
{
    internal bool visible = true;
    internal bool IsVisible() { return visible; }
}
internal sealed class EmporiumEntry
{
    internal static EmporiumEntry Instance;
    internal readonly PixelWindow faucetWindow = new PixelWindow(), drainInvWindow = new PixelWindow();
    internal readonly object faucetElement = new object(), drainInvElement = new object();
    internal readonly GameItemElement faucet, drain;
    internal EmporiumEntry()
    {
        faucet = new GameItemElement { parentInventory = faucetElement };
        drain = new GameItemElement { parentInventory = drainInvElement };
    }
}
internal static class GeneralHelper
{
    internal static bool IsDisplayOnly(GameItemElement item) { return false; }
    internal static bool IsItemEffectivelyOwned(GameItemElement item) { return item.owned; }
}
internal static class WaterHelper
{
    internal const string LIQUID_CONTAINER_TAG = "liquid", GRADUATED_CONTAINER_TAG = "graduated";
    internal static bool CanUseWaterContainer(GameItemElement item) { return item.owned; }
    internal static bool IsFaucet(GameItemElement item) { return item == EmporiumEntry.Instance.faucet; }
    internal static bool IsDrain(GameItemElement item) { return item == EmporiumEntry.Instance.drain; }
    internal static bool IsEmpty(GameItemElement item) { return item.volume == 0; }
    internal static bool IsFull(GameItemElement item) { return item.volume >= item.capacity; }
    internal static int GetTotalVolume(GameItemElement item) { return item.volume; }
    internal static GameItemElement GetFilterItem(GameItemElement item) { return item.filter; }
}
internal sealed class NetworkUpgrade
{
    internal static bool unlocked;
    internal static NetworkUpgrade GetUpgradeById(string key) { return new NetworkUpgrade(); }
    internal bool IsUnlocked() { return unlocked; }
}
internal sealed class PlayerStore
{
    internal static PlayerStore Instance;
    internal int cash = 100;
    internal int GetCash() { return cash; }
}
internal sealed class ItemBehaviourManager { internal static readonly ItemBehaviourManager current = new ItemBehaviourManager(); }

namespace APIbridge
{
    internal sealed class ItemSurface
    {
        internal readonly GameItemElement Item = new GameItemElement();
        internal bool exposed = true;
        internal GameItemElement Resolve(string id, string token) { return Item; }
        internal object Find(GameItemElement item) { return exposed ? item : null; }
        internal string Identity(GameItemElement item) { return "test-item"; }
    }
    internal sealed class WorkbenchAccess
    {
        internal static bool allowed;
        internal static Action<GameItemElement, GameItemElement> Callback;
        internal int invalidations;
        internal void CheckInteraction() { }
        internal void Invalidate(GameItemElement item, string reason) { invalidations++; }
        internal static bool CanUseTarget(GameItemElement item, GameItemElement fixture, ItemBehaviourManager manager) { return allowed; }
        internal static void InvokeTarget(GameItemElement item, GameItemElement fixture, ItemBehaviourManager manager)
        { OperationBoundary.Touch(); Callback(item, fixture); }
    }
    internal static class PlumbingAccessHarness
    {
        private static int checks;
        private static void Check(bool okay, string label)
        { if (!okay) throw new Exception(label); checks++; }
        private static JObject Args() { return new JObject { ["item_id"] = "test-item", ["item_token"] = "token" }; }

        private static void Reject(PlumbingAccess plumbing, JObject args, bool fill, string error)
        {
            OperationBoundary.Reset();
            try { plumbing.Use(args, fill); }
            catch (Exception ex)
            {
                Check(ex.Message == error && !OperationBoundary.Invoked, error);
                return;
            }
            throw new Exception("Expected rejection: " + error);
        }

        public static void Main()
        {
            EmporiumEntry.Instance = new EmporiumEntry();
            PlayerStore.Instance = new PlayerStore();
            NetworkUpgrade.unlocked = WorkbenchAccess.allowed = true;
            var surface = new ItemSurface(); var item = surface.Item; var bench = new WorkbenchAccess();
            var plumbing = new PlumbingAccess(surface, bench);
            var args = Args(); var custom = Args(); custom["amount_ml"] = 5;
            Reject(plumbing, custom, true, "plumbing_only_accepts_item_id_item_token_expected_state_version");
            var missing = Args(); missing.Remove("item_token");
            Reject(plumbing, missing, false, "item_token_required");
            Reject(plumbing, args, false, "native_liquid_container_empty");
            item.unitCount = 2;
            Reject(plumbing, args, true, "single_owned_liquid_container_required"); item.unitCount = 1;
            NetworkUpgrade.unlocked = false;
            Reject(plumbing, args, true, "native_faucet_not_unlocked"); NetworkUpgrade.unlocked = true;
            surface.exposed = false;
            Reject(plumbing, args, true, "native_faucet_not_exposed"); surface.exposed = true;
            WorkbenchAccess.allowed = false;
            Reject(plumbing, args, true, "native_target_unavailable"); WorkbenchAccess.allowed = true;
            Check(bench.invalidations == 0, "preflight must not invalidate sample");

            WorkbenchAccess.Callback = (source, fixture) => { Check(fixture == EmporiumEntry.Instance.faucet, "bind fixed faucet"); source.volume = source.capacity; };
            OperationBoundary.Reset();
            item.volume = 5000;
            item.filter = new GameItemElement();
            var filled = plumbing.Use(args, true);
            Check((bool)filled["verified"] && OperationBoundary.Invoked && bench.invalidations == 2, "one native fill; invalidate sample and filter");
            Check((decimal)filled["before_ml"] == 5 && (decimal)filled["after_ml"] == 25 && (decimal)filled["transferred_ml"] == 20, "receipt reports net amount");
            Reject(plumbing, args, true, "native_liquid_container_full");
            item.graduated = false;
            WorkbenchAccess.Callback = (source, fixture) => { Check(fixture == EmporiumEntry.Instance.drain, "bind fixed drain"); source.volume = 0; };
            var drained = plumbing.Use(args, false);
            Check((bool)drained["verified"] && drained["transferred_ml"] == null, "ordinary vessel does not expose raw volume");

            // Unexpected effects after native invocation must never look like a pre-dispatch rejection.
            foreach (var effect in new Action<GameItemElement, GameItemElement>[] {
                (source, fixture) => { },
                (source, fixture) => { source.volume = 5000; },
                (source, fixture) => { source.volume = source.capacity; source.parentInventory = new object(); },
                (source, fixture) => { source.volume = source.capacity; PlayerStore.Instance.cash--; }
            })
            {
                item.graduated = true; item.volume = 0; OperationBoundary.Reset();
                WorkbenchAccess.Callback = effect;
                var unknown = plumbing.Use(args, true);
                Check(OperationBoundary.Invoked && (string)unknown["status"] == "outcome_unknown" && !(bool)unknown["verified"] &&
                    unknown["transferred_ml"] == null, "unverified effect must not claim volume or success");
            }
            Console.WriteLine("PASS " + checks + " plumbing boundary assertions");
        }
    }
}
