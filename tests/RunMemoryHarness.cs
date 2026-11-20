// Compile with src/RunMemory.cs and the game's Newtonsoft.Json. This tests the
// actual persistence codec; only the native save boundary is a deterministic stub.
using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using APIbridge;
class PlayerStore
{
    internal static readonly PlayerStore Instance = new PlayerStore();
    internal string runID = "harness-run";
    internal int saveSlotId = 999;
}
class ModHelper
{
    internal static string Value;
    internal static int Writes;
    internal static string GetModData(string id, string key, string fallback) { return Value ?? fallback; }
    internal static void SetModData(string id, string key, string value) { Value = value; Writes++; }
}
namespace APIbridge
{
    class ModEntry { internal const string Id = "apibridge"; }
    class OperationBoundary { internal static void Touch() { } }
    class PlayerSurface
    {
        internal JArray Knowledge = new JArray();
        internal void ExportMemory(JObject data) { data["knowledge"] = Knowledge.DeepClone(); }
    }
}
class RunMemoryHarness
{
    static int assertions;
    static void Check(bool condition, string reason) { assertions++; if (!condition) throw new Exception(reason); }
    static JObject ForkArgs(RunMemory memory)
    {
        var c = memory.Inspect()["fork_candidate"];
        return new JObject { ["fork_token"] = c["fork_token"], ["source_slot"] = c["source_slot"],
            ["source_lineage"] = c["source_lineage"], ["source_revision"] = c["source_revision"],
            ["target_slot"] = c["target_slot"], ["confirm"] = true };
    }
    static void Main()
    {
        var surface = new PlayerSurface(); var first = new RunMemory();
        Check((bool)first.Inspect()["available"], "new run");
        Check(ModHelper.Value == null, "loading does not write");
        surface.Knowledge.Add(new JObject { ["zero"] = 0, ["decimal"] = 0.125m, ["nested"] = new JArray("中文", null, 0) });
        var marker = new JObject { ["request_id"] = new string('a',32), ["session_id"] = new string('b',32), ["operation"] = "test.operation", ["status"] = "completed" };
        first.Flush(surface, marker);
        string saved = ModHelper.Value;
        Check(((JArray)first.Inspect()["loaded_receipts"]).Count == 0, "memory marker is not a loaded proof");
        first.Flush(surface); Check(ModHelper.Writes == 1, "unchanged data not written again");
        var reload = new RunMemory();
        Check((long)reload.Inspect()["loaded_revision"] == 1, "revision restored");
        Check((string)reload.Inspect()["loaded_receipts"][0]["request_id"] == new string('a',32), "receipt restored");
        Check((decimal)reload.Data["knowledge"][0]["decimal"] == 0.125m, "nested precision retained");
        marker["request_id"] = new string('c',32); first.Flush(surface, marker);
        ModHelper.Value = saved; var rollback = new RunMemory();
        Check(((JArray)rollback.Inspect()["loaded_receipts"]).Count == 1, "rollback omits later marker");
        foreach (string invalid in new[] { "{", saved.Replace("\"schema_version\":1", "\"schema_version\":2"), saved.Insert(1, "\"unknown\":1,"), saved.Replace("harness-run", "other-run"), saved.Replace("\"slot_id\":999", "\"slot_id\":998") })
        {
            ModHelper.Value = invalid; var corrupt = new RunMemory();
            Check(corrupt.Error != null, "corrupt/unknown/binding rejected");
            try { corrupt.Flush(surface); throw new Exception("unexpected flush"); } catch (InvalidOperationException) { }
            Check(ModHelper.Value == invalid, "original preserved");
        }
        ModHelper.Value = saved; var limited = new RunMemory();
        surface.Knowledge.Add(new string('x', 262145));
        try { limited.Flush(surface); throw new Exception("size limit ignored"); } catch (InvalidOperationException) { }
        Check(ModHelper.Value == saved, "oversize does not overwrite");
        ModHelper.Value = null; PlayerStore.Instance.runID = ""; PlayerStore.Instance.saveSlotId = -1;
        var unassigned = new RunMemory();
        Check(unassigned.Error == "native_run_identity_not_assigned", "new-game hook cannot create unbound memory");
        try { unassigned.Flush(surface); throw new Exception("unbound write allowed"); } catch (InvalidOperationException) { }
        Check(ModHelper.Value == null, "unassigned run leaves native ModData untouched");
        PlayerStore.Instance.runID = "harness-run"; PlayerStore.Instance.saveSlotId = 999;
        Check(new RunMemory().Error == null, "assigned new game initializes normally");
        ModHelper.Value = saved; PlayerStore.Instance.saveSlotId = 1000;
        var copy = new RunMemory(); int writes = ModHelper.Writes;
        Check(copy.Error == "copied_save_requires_explicit_fork", "valid copied slot blocks normal operations");
        Check(ModHelper.Value == saved && ModHelper.Writes == writes, "copy detection never rewrites source");
        var args = ForkArgs(copy);
        foreach (string field in new[] { "fork_token", "source_slot", "source_lineage", "source_revision", "target_slot", "confirm" })
        {
            var wrong = (JObject)args.DeepClone();
            wrong[field] = field == "confirm" ? new JValue(false) : field.Contains("slot") || field.Contains("revision") ? new JValue(-1) : new JValue("wrong");
            try { copy.Fork(wrong, _ => { }); throw new Exception("invalid fork confirmed"); } catch (InvalidOperationException) { }
            Check(ModHelper.Value == saved && ModHelper.Writes == writes, "invalid confirmation preserves bytes: " + field);
        }
        try { copy.Fork(args, _ => { throw new InvalidOperationException("invalid domain"); }); throw new Exception("domain accepted"); } catch (InvalidOperationException) { }
        Check(ModHelper.Value == saved && ModHelper.Writes == writes, "invalid knowledge/ledger cannot be forked");
        ModHelper.Value = saved + " ";
        try { copy.Fork(args, _ => { }); throw new Exception("stale source accepted"); } catch (InvalidOperationException) { }
        Check(ModHelper.Value == saved + " ", "changed raw source blocks fork");
        ModHelper.Value = saved;
        var fork = copy.Fork(args, _ => { });
        string forkSaved = ModHelper.Value;
        Check((int)fork.Data["schema_version"] == 2 && (int)fork.Data["slot_id"] == 1000, "fork uses schema2 target binding");
        Check((string)fork.Data["lineage"] != (string)JObject.Parse(saved)["lineage"], "fork gets independent lineage");
        Check(JToken.DeepEquals(fork.Data["knowledge"], JObject.Parse(saved)["knowledge"]), "fork retains exact historical evidence");
        Check(JToken.DeepEquals(fork.Data["transactions"], JObject.Parse(saved)["transactions"]) && JToken.DeepEquals(fork.Data["ledger"], JObject.Parse(saved)["ledger"]), "fork retains transactions and ledger");
        Check(((JArray)fork.Data["receipts"]).Count == 0 && ((JArray)fork.Inspect()["loaded_receipts"]).Count == 0, "fork drops all old dispatch authorizations");
        Check((int)fork.Data["fork_history"][0]["source_receipt_count"] == 1 && (int)fork.Data["fork_history"][0]["source_slot"] == 999, "fork audit retains parent identity and receipt count");
        Check(new RunMemory().Error == null && (int)new RunMemory().Data["fork_history"][0]["target_slot"] == 1000, "fork audit survives native reload boundary");
        try { copy.Fork(args, _ => { }); throw new Exception("same fork replayed"); } catch (InvalidOperationException) { }
        Check(ModHelper.Value == forkSaved, "old fork token cannot rewrite completed fork");
        foreach (string invalid in new[] { forkSaved.Replace("\"schema_version\":2", "\"schema_version\":3"), forkSaved.Replace("\"target_slot\":1000", "\"target_slot\":1001"), forkSaved.Replace("\"source_receipt_count\":1", "\"source_receipt_count\":999") })
        {
            ModHelper.Value = invalid; var bad = new RunMemory(); Check(bad.Error != null && bad.Inspect()["fork_candidate"].Type == JTokenType.Null, "invalid/future audit has no fork escape hatch");
            Check(ModHelper.Value == invalid, "invalid fork audit preserves original");
        }
        ModHelper.Value = forkSaved; PlayerStore.Instance.saveSlotId = 1001;
        var second = new RunMemory(); var secondFork = second.Fork(ForkArgs(second), _ => { });
        Check(((JArray)secondFork.Data["fork_history"]).Count == 2 && (int)secondFork.Data["fork_history"][1]["source_slot"] == 1000, "second fork appends complete ancestry");
        Check(new RunMemory().Error == null, "multi-generation audit decodes");
        for (int generation = 2; generation < 16; generation++)
        {
            PlayerStore.Instance.saveSlotId = 1000 + generation;
            var ancestor = new RunMemory(); ancestor.Fork(ForkArgs(ancestor), _ => { });
        }
        Check(((JArray)new RunMemory().Data["fork_history"]).Count == 16, "full bounded ancestry retained");
        string fullHistory = ModHelper.Value; PlayerStore.Instance.saveSlotId = 1016;
        var atLimit = new RunMemory();
        try { atLimit.Fork(ForkArgs(atLimit), _ => { }); throw new Exception("ancestry truncated"); } catch (InvalidOperationException) { }
        Check(ModHelper.Value == fullHistory, "ancestry limit refuses instead of truncating old audit");
        ModHelper.Value = saved; PlayerStore.Instance.runID = "different-run";
        Check(new RunMemory().Inspect()["fork_candidate"].Type == JTokenType.Null, "different run cannot use copy fork");
        PlayerStore.Instance.runID = "harness-run"; PlayerStore.Instance.saveSlotId = 999;
        Console.WriteLine("PASS " + assertions + " persistence codec assertions");
    }
}
