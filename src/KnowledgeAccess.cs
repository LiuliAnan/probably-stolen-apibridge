using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // Session-only evidence. Records come from actual native tools, never hidden composition/answers.
    // Ordinary tooltip changes (including the game's last-scan reset) invalidate cached evidence.
    internal sealed class KnowledgeAccess
    {
        private sealed class Record
        {
            internal GameItemElement Item;
            internal string Kind, Surface, Invalid;
            internal int Count;
            internal JObject Evidence;
        }
        private readonly ItemSurface items;
        private readonly Dictionary<string, Record> records = new Dictionary<string, Record>();
        internal KnowledgeAccess(ItemSurface surface) { items = surface; }
        private static string Surface(GameItemElement item)
        {
            if (!item.HasTooltip()) return "";
            // REV12 recomputes valuation after scanning and adds purchase price on acquisition.
            // These commercial fields do not describe a change to the inspected sample.
            string description = Regex.Replace(item.GetTooltip().nakedText, "<[^>]+>", "");
            description = Regex.Replace(description, @"^(（未拥有）|\(Not [Oo]wned\))\s*", "");
            return string.Join("\n", description.Split('\n')
                .Where(line => !Regex.IsMatch(line, "预估价值|基础价值|购买价格|Estimated [Vv]alue|Base [Vv]alue|Purchase [Pp]rice")));
        }
        internal void Remember(GameItemElement item, string kind, JObject evidence)
        {
            if (item == null || (bool?)evidence["available"] != true) return;
            records[items.Identity(item) + ":" + kind] = new Record { Item = item, Kind = kind,
                Surface = Surface(item), Count = item.unitCount, Evidence = (JObject)evidence.DeepClone() };
        }
        internal void Invalidate(GameItem item, string reason)
        { foreach (var record in records.Values.Where(r => r.Item == item && r.Invalid == null)) record.Invalid = reason; }
        internal void InvalidateAll(string reason)
        { foreach (var record in records.Values.Where(r => r.Invalid == null)) record.Invalid = reason; }
        internal JObject Read(JObject args)
        {
            string id = (string)args["item_id"];
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("item_id_required");
            var known = items.StoredItems.FirstOrDefault(p => items.Identity(p.Key) == id);
            bool present = known.Key != null;
            var history = new JArray();
            foreach (var r in records.Values.Where(r => items.Identity(r.Item) == id))
            {
                if (r.Item.IsDestroyed()) r.Invalid = r.Invalid ?? "instance_destroyed_or_consumed";
                else if (!present) r.Invalid = r.Invalid ?? "instance_left_observed_inventory";
                else if (r.Count != r.Item.unitCount) r.Invalid = r.Invalid ?? "quantity_or_batch_changed_retest";
                else if (Surface(r.Item) != r.Surface) r.Invalid = r.Invalid ?? "ordinary_item_information_changed_retest";
                history.Add(new JObject { ["kind"] = r.Kind, ["validity"] = r.Invalid == null ? "no_observed_change" : "invalidated",
                    ["reason"] = r.Invalid, ["source"] = "historical_actual_tool_result", ["historical"] = true,
                    ["current_measurement"] = false, ["evidence"] = r.Evidence.DeepClone() });
            }
            return new JObject { ["item_id"] = id, ["present"] = present, ["available"] = history.Count > 0,
                ["records"] = history, ["scope"] = items.Scope, ["persistence"] = "current_player_projection_session_only",
                ["currentness"] = "historical_evidence_only_retest_for_current_internal_values",
                ["invalidation"] = "ordinary_tooltip_quantity_disappearance_native_sleep_and_bridge_mutations_no_hidden_state_comparison" };
        }
        internal JObject Appearance(GameItemElement item)
        {
            // The ordinary tooltip is the game's naked-eye description. Magnifier art is separate.
            return new JObject { ["item_id"] = items.Identity(item), ["source"] = "native_ordinary_tooltip",
                ["terms"] = new JArray(Surface(item).Split('\n').Where(t => !string.IsNullOrWhiteSpace(t))),
                ["tool_required"] = false, ["vision_model_used"] = false, ["hidden_answer_read"] = false,
                ["semantics"] = "literal_player_visible_description_not_a_genuineness_verdict" };
        }
    }
}
