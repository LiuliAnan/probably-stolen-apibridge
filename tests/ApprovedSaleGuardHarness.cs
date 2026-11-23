using System;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    internal static class ApprovedSaleGuardHarness
    {
        private const long Now = 100000;
        private static JObject Actual()
        { return new JObject { ["run_id"] = "run", ["lineage"] = "lineage", ["identity_scope"] = "scope",
            ["test_name"] = "APIbridge-test-approved-sale", ["label"] = "一支牙膏", ["slot_id"] = 312,
            ["stop_epoch"] = 4, ["day"] = 3, ["cash"] = 550, ["rent"] = 200, ["count"] = 1 }; }
        private static JObject Guard(JObject actual)
        {
            var guard = (JObject)actual.DeepClone();
            guard["expires_at_ms"] = Now + 60000; guard["min_cash"] = 200; guard["night_reserve"] = 35;
            return guard;
        }
        private static void Refuses(JObject guard, JObject actual, string reason, int price = 30)
        {
            try { ApprovedSaleGuard.Verify(guard, actual, Now, price); }
            catch (InvalidOperationException ex) { if (ex.Message == reason) return; throw; }
            throw new Exception("Expected refusal: " + reason);
        }
        public static void Main()
        {
            var actual = Actual(); var guard = Guard(actual);
            ApprovedSaleGuard.Verify(guard, actual, Now, 30);
            foreach (JProperty field in actual.Properties())
            {
                var changed = (JObject)actual.DeepClone();
                changed[field.Name] = field.Value.Type == JTokenType.Integer ? new JValue((long)field.Value + 1) : new JValue("different");
                Refuses(guard, changed, "approved_sale_changed_" + field.Name);
            }
            actual["slot_id"] = 209; Refuses(Guard(actual), actual, "approved_sale_requires_named_test_slot");
            actual = Actual(); actual["test_name"] = "original"; Refuses(Guard(actual), actual, "approved_sale_requires_named_test_slot");
            actual = Actual(); actual["label"] = "净水器"; Refuses(Guard(actual), actual, "approved_sale_only_one_ordinary_unit");
            actual = Actual(); actual["count"] = 2; Refuses(Guard(actual), actual, "approved_sale_only_one_ordinary_unit");
            actual = Actual(); actual["cash"] = 234; Refuses(Guard(actual), actual, "approved_sale_budget_or_price_invalid");
            actual = Actual(); actual["cash"] = Int32.MaxValue; Refuses(Guard(actual), actual, "approved_sale_budget_or_price_invalid");
            actual = Actual(); guard = Guard(actual); Refuses(guard, actual, "approved_sale_budget_or_price_invalid", 0);
            guard["min_cash"] = "200"; Refuses(guard, actual, "approved_sale_budget_required");
            guard = Guard(actual); guard["expires_at_ms"] = Now; Refuses(guard, actual, "approved_sale_expired_or_invalid_expiry");
            guard["expires_at_ms"] = Now + 90001; Refuses(guard, actual, "approved_sale_expired_or_invalid_expiry");
            Console.WriteLine("ApprovedSaleGuard: 22 checks passed");
        }
    }
}
