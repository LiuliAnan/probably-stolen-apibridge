using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // Pure, target-specific receipt rules. No UI text/fingerprint can satisfy these rules.
    internal static class ActionVerification
    {
        private static JObject Result(string status, string detail)
        { return new JObject { ["status"] = status, ["detail"] = detail }; }
        private static JArray Entries(JObject state) { return state?["windows"]?["entries"] as JArray ?? new JArray(); }
        private static bool Complete(JObject state) { return (bool?)state?["windows"]?["complete"] == true; }
        internal static JObject Evaluate(JObject before, JObject after, JObject effect)
        {
            if (effect == null) return null; // Generic interactions retain only observed_change semantics.
            string kind = (string)effect["kind"];
            if (kind == "inventory_transfer")
            {
                if ((bool?)effect["verified"] != true) return null;
                int moved = (int)effect["moved"], requested = (int)effect["requested"];
                return Result(moved == 0 ? "no_effect" : moved == requested ? "completed" : "partially_completed",
                    "native_inventory_membership_and_instance_quantity_deltas_verified");
            }
            if (kind == "container_toggle")
            {
                if ((bool?)effect["target_valid"] != true) return null;
                if (JToken.DeepEquals(effect["open_after"], effect["desired_open"]))
                    return Result("completed", "target_container_native_open_state_verified");
            }
            if (!new[] { "window_close", "window_move", "window_focus", "container_toggle" }.Contains(kind)) return null;
            var oldIds = Entries(before).Select(w => (string)w["id"]).ToArray();
            if (Entries(after).Any(w => (string)w["role"] == "confirmation" && !oldIds.Contains((string)w["id"])))
                return Result("awaiting_confirmation", "new_confirmation_surface_requires_review_no_automatic_acceptance");
            if (kind == "container_toggle") return null;
            string id = (string)effect["window_id"];
            var old = Entries(before).FirstOrDefault(w => (string)w["id"] == id);
            var current = Entries(after).FirstOrDefault(w => (string)w["id"] == id);
            if (old == null) return null;
            if (kind == "window_close")
                return current == null && Complete(after) && (bool?)effect["open_after"] == false
                    ? Result("completed", "target_window_generation_closed") : null;
            if (current == null) return null;
            if (kind == "window_focus")
            {
                if (current["focus_stamp"] == null) return null;
                long stamp = (long)current["focus_stamp"];
                if (Entries(after).Any(w => w["focus_stamp"] != null && (long)w["focus_stamp"] > stamp)) return null;
                return Result(JToken.DeepEquals(old["focus_stamp"], current["focus_stamp"]) ? "no_effect" : "completed",
                    "target_is_frontmost_pixel_window");
            }
            var a = old["bounds"]; var b = current["bounds"];
            if (a == null || b == null || Math.Abs((double)a["width"] - (double)b["width"]) > 1 ||
                Math.Abs((double)a["height"] - (double)b["height"]) > 1) return null;
            double dx = (double)b["x"] - (double)a["x"], dy = (double)b["y"] - (double)a["y"];
            effect["after"] = b.DeepClone(); effect["actual_dx"] = dx; effect["actual_dy"] = dy;
            bool full = Math.Pow(dx - (double)effect["requested_dx"], 2) + Math.Pow(dy - (double)effect["requested_dy"], 2) <= 1;
            bool changed = dx * dx + dy * dy > .01;
            effect["verified"] = true; effect["complete"] = full;
            return Result(full ? "completed" : changed ? "partially_completed" : "no_effect", "target_bounds_after_native_drag_verified");
        }

        // Ledger keys denote object references, never display names or hidden item type/price truth.
        internal static bool TransferVerified(JObject sourceBefore, JObject sourceAfter, JObject destBefore,
            JObject destAfter, string selected, string stackTarget, int requested, int remaining)
        {
            if (remaining < 0 || remaining > requested || sourceBefore == null || sourceAfter == null || destBefore == null || destAfter == null) return false;
            int moved = requested - remaining;
            if (sourceBefore[selected] == null || (int)sourceBefore[selected] < moved ||
                new[] { sourceBefore, sourceAfter, destBefore, destAfter }.Any(l => l.Properties().Any(p => (int)p.Value < 0))) return false;
            foreach (string key in sourceBefore.Properties().Select(p => p.Name).Union(sourceAfter.Properties().Select(p => p.Name)))
                if ((int?)sourceBefore[key] - ((int?)sourceAfter[key] ?? 0) != (key == selected ? moved : 0)) return false;
            var changes = destBefore.Properties().Select(p => p.Name).Union(destAfter.Properties().Select(p => p.Name))
                .Where(k => ((int?)destAfter[k] ?? 0) != ((int?)destBefore[k] ?? 0)).ToArray();
            if (moved == 0) return changes.Length == 0;
            if (changes.Length != 1) return false;
            string changed = changes[0];
            if (stackTarget != null ? changed != stackTarget : destBefore[changed] != null) return false;
            return ((int?)destAfter[changed] ?? 0) - ((int?)destBefore[changed] ?? 0) == moved;
        }
    }
}
