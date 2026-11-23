using System;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // Validate only captured player-facing data, before OperationBoundary.Touch().
    internal static class ApprovedSaleGuard
    {
        private static readonly string[] TextFields = { "run_id", "lineage", "identity_scope", "test_name", "label" };
        private static readonly string[] Numbers = { "slot_id", "stop_epoch", "day", "cash", "rent", "count" };
        private static readonly string[] OrdinaryStock = { "一卷厕纸", "一支牙膏", "代糖果汁", "泥炭合成肉", "“泥炭”合成肉", "toilet paper", "toothpaste" };

        internal static void Verify(JObject guard, JObject actual, long now, int price)
        {
            if (guard == null || guard.Count != TextFields.Length + Numbers.Length + 3)
                throw new InvalidOperationException("invalid_approved_sale_guard");
            foreach (string key in TextFields)
                if (guard[key]?.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)guard[key]) ||
                    !JToken.DeepEquals(guard[key], actual[key]))
                    throw new InvalidOperationException("approved_sale_changed_" + key);
            foreach (string key in Numbers)
                if (guard[key]?.Type != JTokenType.Integer || (long)guard[key] < 0 || !JToken.DeepEquals(guard[key], actual[key]))
                    throw new InvalidOperationException("approved_sale_changed_" + key);
            if (!(string.Equals((string)guard["test_name"], (string)actual["test_name"], StringComparison.Ordinal) &&
                  ((string)actual["test_name"]).StartsWith("APIbridge-test", StringComparison.Ordinal)) ||
                (long)actual["slot_id"] == 209 || (long)actual["slot_id"] == 210)
                throw new InvalidOperationException("approved_sale_requires_named_test_slot");
            if (!Array.Exists(OrdinaryStock, label => String.Equals(label, (string)actual["label"], StringComparison.OrdinalIgnoreCase)) ||
                (long)actual["count"] != 1)
                throw new InvalidOperationException("approved_sale_only_one_ordinary_unit");
            if (guard["expires_at_ms"]?.Type != JTokenType.Integer || (long)guard["expires_at_ms"] <= now ||
                (long)guard["expires_at_ms"] > now + 90000)
                throw new InvalidOperationException("approved_sale_expired_or_invalid_expiry");
            if (guard["min_cash"]?.Type != JTokenType.Integer || guard["night_reserve"]?.Type != JTokenType.Integer)
                throw new InvalidOperationException("approved_sale_budget_required");
            long floor = (long)guard["min_cash"], night = (long)guard["night_reserve"];
            long rent = (long)actual["rent"], cash = (long)actual["cash"];
            if (floor < 0 || floor > Int32.MaxValue || night < 0 || night > Int32.MaxValue || rent > Int32.MaxValue ||
                price <= 0 || cash + price > Int32.MaxValue || cash < Math.Max(floor, rent + night))
                throw new InvalidOperationException("approved_sale_budget_or_price_invalid");
        }
    }
}
