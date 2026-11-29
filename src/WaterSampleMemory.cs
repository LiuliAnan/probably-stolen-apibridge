using System;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // Observe native liquid writes, including player actions and nightly processing.
    // Compare the affected tag only for equality: never expose any value, tag name or derived composition.
    internal static class WaterLiquidWrites
    {
        private sealed class Stamp
        {
            internal long Value, TransferCount, TransferRevision;
            internal GameItem LastTarget;
        }
        private static readonly ConditionalWeakTable<GameItem, Stamp> revisions = new ConditionalWeakTable<GameItem, Stamp>();
        private static bool confirmed;
        internal static bool Active
        {
            get
            {
                if (confirmed) return true;
                var method = AccessTools.Method(typeof(GameItem), nameof(GameItem.ModifyTag),
                    new[] { typeof(string), typeof(Action<TagState>), typeof(bool) });
                var transfer = AccessTools.Method(typeof(WaterHelper), nameof(WaterHelper.TransferLiquid));
                return confirmed = Harmony.GetPatchInfo(method)?.Postfixes.Any(p => p.PatchMethod.DeclaringType == typeof(WriteObservation)) == true &&
                    Harmony.GetPatchInfo(transfer)?.Postfixes.Any(p => p.PatchMethod.DeclaringType == typeof(TransferObservation)) == true;
            }
        }
        internal static long Revision(GameItem item) => revisions.TryGetValue(item, out var stamp) ? stamp.Value : 0;
        internal static void Track(GameItem item) { revisions.GetValue(item, _ => new Stamp()); }
        internal static long Transfers(GameItem item) => revisions.TryGetValue(item, out var stamp) ? stamp.TransferCount : 0;
        internal static bool VerifiedTransfer(GameItem source, GameItem target, long before) =>
            revisions.TryGetValue(source, out var stamp) && stamp.LastTarget == target &&
            stamp.TransferCount == before + 1 && stamp.TransferRevision == stamp.Value;

        [HarmonyPatch(typeof(GameItem), nameof(GameItem.ModifyTag), new[] { typeof(string), typeof(Action<TagState>), typeof(bool) })]
        internal static class WriteObservation
        {
            internal static void Prefix(GameItem __instance, string __0, out (bool tracked, int value, bool enabled) __state)
            {
                __state = default;
                if (!revisions.TryGetValue(__instance, out _) || !Liquid.Liquids.Any(liquid => liquid.currentPart == __0)) return;
                var tag = __instance.GetTagReadonly(__0);
                __state = (true, tag.GetInt(), tag.IsEnabled());
            }
            internal static void Postfix(GameItem __instance, string __0, (bool tracked, int value, bool enabled) __state)
            {
                if (!__state.tracked || !revisions.TryGetValue(__instance, out var stamp)) return;
                var tag = __instance.GetTagReadonly(__0);
                if (__state.value != tag.GetInt() || __state.enabled != tag.IsEnabled()) ++stamp.Value;
            }
        }
        [HarmonyPatch(typeof(WaterHelper), nameof(WaterHelper.TransferLiquid))]
        internal static class TransferObservation
        {
            internal static void Postfix(GameItem __0, GameItem __1)
            {
                if (__0 != null && revisions.TryGetValue(__0, out var stamp))
                {
                    stamp.TransferRevision = stamp.Value;
                    stamp.TransferCount++;
                    stamp.LastTarget = __1;
                }
            }
        }
    }

    internal sealed class WaterSampleMemory
    {
        private sealed class Sample
        {
            internal JObject Evidence;
            internal long Revision;
            internal int SplitCount;
            internal decimal RoundingAllowance;
        }
        private readonly ConditionalWeakTable<GameItem, Sample> samples = new ConditionalWeakTable<GameItem, Sample>();
        private static bool PlainBottle(GameItem item) => item.identifier == "mini_bottle" || item.identifier == "small_bottled_water" ||
            item.identifier == "bottled_water" || item.identifier == "large_bottled_water" || item.identifier == "water_jug";
        internal void Remember(GameItem item, JObject evidence)
        {
            if (!WaterLiquidWrites.Active || !PlainBottle(item) || item.unitCount != 1 || WaterHelper.IsEmpty(item) ||
                (bool?)evidence["available"] != true) return;
            WaterLiquidWrites.Track(item);
            var row = samples.GetValue(item, _ => new Sample());
            row.Evidence = (JObject)evidence.DeepClone();
            row.Revision = WaterLiquidWrites.Revision(item);
            row.SplitCount = 0;
            row.RoundingAllowance = 0;
        }
        private bool HasCurrentSample(GameItem item, out Sample row) => samples.TryGetValue(item, out row) &&
            row.Revision == WaterLiquidWrites.Revision(item) && item.unitCount == 1 && !WaterHelper.IsEmpty(item);
        internal JObject Read(GameItem item)
        {
            if (!WaterLiquidWrites.Active) return new JObject { ["available"] = false, ["reason"] = "liquid_mutation_observation_unavailable" };
            if (!HasCurrentSample(item, out var row))
                return new JObject { ["available"] = false, ["reason"] = row == null ? "no_same_session_sample" : "liquid_changed_since_sample" };
            return new JObject { ["available"] = true, ["historical"] = true, ["current_measurement"] = false,
                ["scope"] = "same_observation_session_and_liquid_lot", ["split_count"] = row.SplitCount,
                ["rounding_allowance_pp"] = row.RoundingAllowance,
                ["evidence"] = row.Evidence.DeepClone() };
        }
        // The only changed-content exception is the source remainder of the native item-use
        // pour into an empty plain bottle. Never certify the destination by this shortcut.
        internal Action PrepareRemainder(GameItemElement source, GameItemElement target)
        {
            if (!PlainBottle(source) || !PlainBottle(target) || target.unitCount != 1 ||
                !GeneralHelper.IsItemEffectivelyOwned(source) || !GeneralHelper.IsItemEffectivelyOwned(target) ||
                !HasCurrentSample(source, out var row) || !WaterHelper.IsEmpty(target) || WaterHelper.GetFilterItem(target) != null)
                return null;
            int before = WaterHelper.GetTotalVolume(source);
            long version = row.Revision, transfers = WaterLiquidWrites.Transfers(source);
            return () => {
                if (source.IsDestroyed() || target.IsDestroyed() || source.unitCount != 1 || target.unitCount != 1 ||
                    WaterLiquidWrites.Revision(source) == version || !WaterLiquidWrites.VerifiedTransfer(source, target, transfers)) return;
                int left = WaterHelper.GetTotalVolume(source), received = WaterHelper.GetTotalVolume(target);
                if (left <= 0 || received <= 0 || (long)left + received != before) return;
                row.Revision = WaterLiquidWrites.Revision(source);
                row.SplitCount++;
                // Conservative bound for the game's integer split rounding, not a new purity reading.
                row.RoundingAllowance += 100m * Liquid.Liquids.Count / left;
            };
        }
    }
}
