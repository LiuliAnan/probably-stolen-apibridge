using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // Run state belongs to the native save, not the transport folder. SetModData
    // updates memory; only a subsequent native save AND reload proves durability.
    internal sealed class RunMemory
    {
        private const string Key = "run_memory_v1";
        private const int Limit = 262144;
        internal JObject Data { get; private set; }
        internal string Error { get; private set; }
        private string encoded;
        private readonly JArray loadedReceipts;
        private readonly long loadedRevision;
        private JObject forkSource;
        private string forkRaw, forkToken;
        private int forkTargetSlot;
        internal RunMemory()
        {
            string raw = ModHelper.GetModData(ModEntry.Id, Key, null);
            try
            {
                if (PlayerStore.Instance.saveSlotId < 0 || String.IsNullOrWhiteSpace(PlayerStore.Instance.runID))
                    throw new InvalidOperationException("native_run_identity_not_assigned");
                if (raw == null)
                    Data = new JObject { ["schema_version"] = 1, ["run_id"] = PlayerStore.Instance.runID,
                        ["slot_id"] = PlayerStore.Instance.saveSlotId, ["lineage"] = Guid.NewGuid().ToString("N"),
                        ["revision"] = 0, ["knowledge"] = new JArray(), ["transactions"] = new JArray(),
                        ["ledger"] = null, ["receipts"] = new JArray() };
                else
                {
                    Data = Decode(raw);
                    if ((string)Data["run_id"] != PlayerStore.Instance.runID)
                        throw new InvalidOperationException("run_memory_schema_or_save_binding_invalid");
                    if ((int)Data["slot_id"] != PlayerStore.Instance.saveSlotId)
                    {
                        forkSource = Data; forkRaw = raw; forkToken = Guid.NewGuid().ToString("N"); forkTargetSlot = PlayerStore.Instance.saveSlotId;
                        throw new InvalidOperationException("copied_save_requires_explicit_fork");
                    }
                    encoded = Data.ToString(Formatting.None);
                }
                loadedRevision = (long)Data["revision"];
                loadedReceipts = (JArray)Data["receipts"].DeepClone();
            }
            catch (Exception ex) { Error = ex.Message; Data = null; }
        }
        private RunMemory(JObject data)
        { Data = data; encoded = data.ToString(Formatting.None); loadedReceipts = new JArray(); loadedRevision = 0; }
        private static bool Id(JToken value)
        { Guid id; return value?.Type == JTokenType.String && Guid.TryParseExact((string)value, "N", out id); }
        private static JObject Decode(string raw)
        {
            if (raw.Length > Limit) throw new InvalidOperationException("run_memory_size_limit");
            var data = JObject.Parse(raw);
            if (data["schema_version"]?.Type != JTokenType.Integer ||
                ((int)data["schema_version"] != 1 && (int)data["schema_version"] != 2))
                throw new InvalidOperationException("unsupported_run_memory_schema_preserve_original");
            string[] fields = { "schema_version", "run_id", "slot_id", "lineage", "revision", "knowledge", "transactions", "ledger", "receipts" };
            Fields(data, (int)data["schema_version"] == 2 ? fields.Concat(new[] { "fork_history" }).ToArray() : fields);
            if (data["run_id"].Type != JTokenType.String || String.IsNullOrWhiteSpace((string)data["run_id"]) ||
                data["slot_id"].Type != JTokenType.Integer || (int)data["slot_id"] < 0 || !Id(data["lineage"]) ||
                data["revision"].Type != JTokenType.Integer || (long)data["revision"] < 0 ||
                !(data["knowledge"] is JArray) || !(data["transactions"] is JArray) || !(data["receipts"] is JArray) ||
                (data["ledger"].Type != JTokenType.Null && !(data["ledger"] is JObject)))
                throw new InvalidOperationException("run_memory_schema_or_save_binding_invalid");
            var receipts = (JArray)data["receipts"];
            if (receipts.Count > 256) throw new InvalidOperationException("saved_receipt_limit_preserve_original");
            foreach (var token in receipts)
            {
                var row = token as JObject;
                Fields(row, "request_id", "session_id", "operation", "status");
                string status = (string)row["status"];
                if (!Id(row["request_id"]) || !Id(row["session_id"]) ||
                    row["operation"].Type != JTokenType.String || String.IsNullOrWhiteSpace((string)row["operation"]) ||
                    (status != "completed" && status != "invoked" && status != "accepted"))
                    throw new InvalidOperationException("invalid_saved_dispatch_marker_preserve_original");
            }
            if ((int)data["schema_version"] == 2)
            {
                var history = data["fork_history"] as JArray;
                if (history == null || history.Count < 1 || history.Count > 16)
                    throw new InvalidOperationException("invalid_fork_history_preserve_original");
                JObject previous = null;
                foreach (var token in history)
                {
                    var row = token as JObject;
                    Fields(row, "source_slot", "source_run_id", "source_lineage", "source_revision", "source_schema_version",
                        "source_receipt_count", "source_sha256", "target_slot", "target_run_id", "target_lineage");
                    if (row["source_slot"].Type != JTokenType.Integer || (int)row["source_slot"] < 0 ||
                        row["target_slot"].Type != JTokenType.Integer || (int)row["target_slot"] < 0 ||
                        (int)row["source_slot"] == (int)row["target_slot"] || !Id(row["source_lineage"]) || !Id(row["target_lineage"]) ||
                        (string)row["source_lineage"] == (string)row["target_lineage"] ||
                        row["source_run_id"].Type != JTokenType.String || String.IsNullOrWhiteSpace((string)row["source_run_id"]) ||
                        (string)row["source_run_id"] != (string)row["target_run_id"] ||
                        row["source_revision"].Type != JTokenType.Integer || (long)row["source_revision"] < 0 ||
                        row["source_schema_version"].Type != JTokenType.Integer || (int)row["source_schema_version"] != (previous == null ? 1 : 2) ||
                        row["source_receipt_count"].Type != JTokenType.Integer || (int)row["source_receipt_count"] < 0 || (int)row["source_receipt_count"] > 256 ||
                        row["source_sha256"].Type != JTokenType.String || ((string)row["source_sha256"]).Length != 64 ||
                        !((string)row["source_sha256"]).All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f') ||
                        previous != null && ((int)row["source_slot"] != (int)previous["target_slot"] ||
                            (string)row["source_run_id"] != (string)previous["target_run_id"] ||
                            (string)row["source_lineage"] != (string)previous["target_lineage"]))
                        throw new InvalidOperationException("invalid_fork_history_preserve_original");
                    previous = row;
                }
                if ((int)previous["target_slot"] != (int)data["slot_id"] ||
                    (string)previous["target_run_id"] != (string)data["run_id"] || (string)previous["target_lineage"] != (string)data["lineage"])
                    throw new InvalidOperationException("fork_history_binding_invalid_preserve_original");
            }
            return data;
        }
        private static string Digest(string text)
        { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant(); }
        internal RunMemory Fork(JObject args, Action<RunMemory> validateDomains)
        {
            if (forkSource == null || Error != "copied_save_requires_explicit_fork")
                throw new InvalidOperationException("no_valid_same_run_copy_to_fork");
            Fields(args, "fork_token", "source_slot", "source_lineage", "source_revision", "target_slot", "confirm");
            if ((string)args["fork_token"] != forkToken || (bool?)args["confirm"] != true ||
                (int?)args["source_slot"] != (int)forkSource["slot_id"] || (string)args["source_lineage"] != (string)forkSource["lineage"] ||
                (long?)args["source_revision"] != (long)forkSource["revision"] || (int?)args["target_slot"] != forkTargetSlot || PlayerStore.Instance.saveSlotId != forkTargetSlot ||
                (string)forkSource["run_id"] != PlayerStore.Instance.runID || ModHelper.GetModData(ModEntry.Id, Key, null) != forkRaw)
                throw new InvalidOperationException("fork_confirmation_or_source_changed_preserve_original");
            var next = (JObject)forkSource.DeepClone();
            var history = (JArray)(next["fork_history"] ?? new JArray());
            if (history.Count >= 16) throw new InvalidOperationException("fork_history_limit_preserve_original");
            string lineage = Guid.NewGuid().ToString("N");
            history.Add(new JObject { ["source_slot"] = next["slot_id"].DeepClone(), ["source_run_id"] = next["run_id"].DeepClone(),
                ["source_lineage"] = next["lineage"].DeepClone(), ["source_revision"] = next["revision"].DeepClone(),
                ["source_schema_version"] = next["schema_version"].DeepClone(), ["source_receipt_count"] = ((JArray)next["receipts"]).Count,
                ["source_sha256"] = Digest(forkRaw), ["target_slot"] = PlayerStore.Instance.saveSlotId,
                ["target_run_id"] = PlayerStore.Instance.runID, ["target_lineage"] = lineage });
            next["schema_version"] = 2; next["slot_id"] = PlayerStore.Instance.saveSlotId; next["lineage"] = lineage;
            next["revision"] = checked((long)next["revision"] + 1); next["fork_history"] = history; next["receipts"] = new JArray();
            var proposed = new RunMemory(Decode(next.ToString(Formatting.None)));
            validateDomains(proposed); proposed.RequireValid();
            OperationBoundary.Touch(); ModHelper.SetModData(ModEntry.Id, Key, proposed.encoded);
            return proposed;
        }
        internal static void Fields(JObject row, params string[] fields)
        {
            if (row == null || !row.Properties().Select(p => p.Name).OrderBy(x => x).SequenceEqual(fields.OrderBy(x => x)))
                throw new InvalidOperationException("unknown_or_missing_run_memory_fields_preserve_original");
        }
        internal void RequireValid()
        { if (Error != null) throw new InvalidOperationException("run_memory_preserved_read_only:" + Error); }
        internal void Block(Exception ex) { Error = ex.Message; }
        internal void Flush(PlayerSurface surface, JObject receipt = null)
        {
            RequireValid();
            var next = (JObject)Data.DeepClone();
            surface.ExportMemory(next);
            if (receipt != null)
            {
                var receipts = (JArray)next["receipts"];
                receipts.Add(receipt.DeepClone());
                while (receipts.Count > 256) receipts.RemoveAt(0);
            }
            if (next.ToString(Formatting.None) == encoded) return;
            next["revision"] = (long)Data["revision"] + 1;
            string text = next.ToString(Formatting.None);
            if (text.Length > Limit) throw new InvalidOperationException("run_memory_full_preserve_existing_no_silent_truncation");
            ModHelper.SetModData(ModEntry.Id, Key, text);
            Data = next; encoded = text;
        }
        internal JObject Inspect()
        {
            return new JObject { ["available"] = Error == null, ["error"] = Error,
                ["lineage"] = Data?["lineage"]?.DeepClone(), ["revision_in_memory"] = Data?["revision"]?.DeepClone(),
                ["schema_version"] = Data?["schema_version"]?.DeepClone(), ["fork_history"] = Data?["fork_history"]?.DeepClone(),
                ["fork_candidate"] = forkSource == null ? null : new JObject { ["source_slot"] = forkSource["slot_id"].DeepClone(),
                    ["source_run_id"] = forkSource["run_id"].DeepClone(), ["source_lineage"] = forkSource["lineage"].DeepClone(),
                    ["source_revision"] = forkSource["revision"].DeepClone(), ["source_sha256"] = Digest(forkRaw),
                    ["target_slot"] = forkTargetSlot, ["fork_token"] = forkToken,
                    ["policy"] = "explicit_named_test_copy_fork_new_lineage_no_old_task_resume" },
                ["loaded_revision"] = loadedRevision, ["loaded_receipts"] = loadedReceipts?.DeepClone(),
                ["saved_dispatch_marker_semantics"] = "invocation_record_only_verify_business_effects_in_fresh_state_never_replay",
                ["persistence"] = "native_per_run_ModData_next_native_save", ["disk_commit_verified"] = false,
                ["loaded_receipts_policy"] = "only_markers_restored_from_this_native_save_not_later_in_memory_receipts",
                ["unknown_data_policy"] = "preserve_original_block_writes" };
        }
    }
}
