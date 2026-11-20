using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // Evidence comes from actual native tools, never hidden composition/answers.
    // Ordinary tooltip changes (including the game's last-scan reset) invalidate cached evidence.
    internal sealed class KnowledgeAccess
    {
        private sealed class Record
        {
            internal GameItemElement Item;
            internal string Kind, Surface, Invalid;
            internal int Count, NativeId;
            internal string ProjectionId;
            internal JObject Evidence;
        }
        private readonly ItemSurface items;
        private readonly Dictionary<string, Record> records = new Dictionary<string, Record>();
        internal KnowledgeAccess(ItemSurface surface) { items = surface; }
        internal JArray Export()
        {
            return new JArray(records.Values.Select(r => new JObject { ["native_id"] = r.NativeId, ["kind"] = r.Kind,
                ["surface"] = r.Surface, ["count"] = r.Count, ["invalid"] = r.Invalid, ["evidence"] = r.Evidence.DeepClone() }));
        }
        internal void Restore(JArray rows)
        {
            if (rows.Count > 1024) throw new InvalidOperationException("knowledge_history_limit_preserve_original");
            foreach (var row in rows.OfType<JObject>())
            {
                RunMemory.Fields(row, "native_id", "kind", "surface", "count", "invalid", "evidence");
                if (row["native_id"].Type != JTokenType.Integer || (int)row["native_id"] <= 0 ||
                    row["count"].Type != JTokenType.Integer || (int)row["count"] <= 0 ||
                    row["kind"].Type != JTokenType.String || row["surface"].Type != JTokenType.String ||
                    !(row["evidence"] is JObject) || (bool?)row["evidence"]["available"] != true ||
                    (row["invalid"].Type != JTokenType.Null && row["invalid"].Type != JTokenType.String))
                    throw new InvalidOperationException("invalid_knowledge_history_preserve_original");
                var r = new Record { NativeId = (int)row["native_id"], Kind = (string)row["kind"],
                    Surface = (string)row["surface"], Count = (int)row["count"],
                    Invalid = (string)row["invalid"] ?? "loaded_historical_evidence_retest_current_state",
                    Evidence = (JObject)row["evidence"].DeepClone() };
                string key = r.NativeId + ":" + r.Kind;
                if (records.ContainsKey(key)) throw new InvalidOperationException("duplicate_knowledge_history_preserve_original");
                records.Add(key, r);
            }
            if (rows.Any(t => !(t is JObject))) throw new InvalidOperationException("invalid_knowledge_rows_preserve_original");
        }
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
            OperationBoundary.Touch(); int nativeId = item.GetUniqueID();
            records[nativeId + ":" + kind] = new Record { Item = item, NativeId = nativeId, ProjectionId = items.Identity(item), Kind = kind,
                Surface = Surface(item), Count = item.unitCount, Evidence = (JObject)evidence.DeepClone() };
        }
        internal void Invalidate(GameItem item, string reason)
        { foreach (var record in records.Values.Where(r => (r.Item == item || item.uniqueId > 0 && r.NativeId == item.uniqueId) && r.Invalid == null)) record.Invalid = reason; }
        internal void InvalidateAll(string reason)
        { foreach (var record in records.Values.Where(r => r.Invalid == null)) record.Invalid = reason; }
        internal JObject Read(JObject args)
        {
            string id = (string)args["item_id"];
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("item_id_required");
            var known = items.StoredItems.FirstOrDefault(p => items.Identity(p.Key) == id);
            bool present = known.Key != null;
            var history = new JArray();
            foreach (var r in records.Values.Where(r => r.ProjectionId == id || present && known.Key.uniqueId > 0 && r.NativeId == known.Key.uniqueId))
            {
                var candidates = items.StoredItems.Where(p => p.Key.uniqueId == r.NativeId).ToArray();
                if (candidates.Length > 1) r.Invalid = r.Invalid ?? "persistent_identity_ambiguous_retest";
                if (r.Item == null && candidates.Length == 1) { r.Item = candidates[0].Key as GameItemElement; r.ProjectionId = items.Identity(r.Item); }
                if (r.Item == null || r.Item.IsDestroyed()) r.Invalid = r.Invalid ?? "instance_destroyed_or_consumed";
                else if (!present) r.Invalid = r.Invalid ?? "instance_left_observed_inventory";
                else if (r.Count != r.Item.unitCount) r.Invalid = r.Invalid ?? "quantity_or_batch_changed_retest";
                else if (Surface(r.Item) != r.Surface) r.Invalid = r.Invalid ?? "ordinary_item_information_changed_retest";
                history.Add(new JObject { ["kind"] = r.Kind, ["persistent_id"] = ItemSurface.PersistentId(r.NativeId),
                    ["validity"] = r.Invalid == null ? "no_observed_change" : "invalidated",
                    ["reason"] = r.Invalid, ["source"] = "historical_actual_tool_result", ["historical"] = true,
                    ["current_measurement"] = false, ["evidence"] = r.Evidence.DeepClone() });
            }
            return new JObject { ["item_id"] = id, ["present"] = present, ["available"] = history.Count > 0,
                ["records"] = history, ["scope"] = items.Scope, ["persistence"] = "native_per_run_ModData_next_native_save",
                ["disk_commit_verified"] = false,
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
