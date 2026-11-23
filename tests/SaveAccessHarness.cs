// Compile the real SaveAccess and OperationBoundary against deterministic native
// boundary stubs. These tests do not claim to load a real demo/corrupt save.
using System;
using System.Collections.Generic;
using APIbridge;
using Newtonsoft.Json.Linq;

namespace UnityEngine
{
    class Object { public static T[] FindObjectsOfType<T>() { return new T[0]; } }
}
class Node { public bool activeInHierarchy; public void SetActive(bool value) { activeInHierarchy = value; } }
class Text { public string text; }
class ClickEvent { public Action action; public void Invoke() { action?.Invoke(); } }
class Button { public bool IsInteractable() { return true; } public ClickEvent onClick = new ClickEvent(); }
class Toggle { public Button button = new Button(); }
class NewGamePanelFrame { public Node gameObject = new Node(); public Button continueButton = new Button(); }
class NewGameSpecializationFrame : NewGamePanelFrame { }
class NewGamePerksFrame : NewGamePanelFrame { }
class NewGameDifficultyFrame : NewGamePanelFrame { public Toggle skipIntro = new Toggle(); }
class NewGameSpecializationUI { public static bool IsOpen; }
class NewGamePerksUI { public static bool IsOpen; }
class NewGameDifficultyUI { public static bool IsOpen; }
class ConfirmPanel { public Node panel = new Node(); public void OnYesClick() { } }
class MainMenuUIController
{
    public static MainMenuUIController Instance = new MainMenuUIController();
    public ConfirmPanel confirmPanelUIManager = new ConfirmPanel();
    public void OnLoadGameClick() { LoadGameUI.Open(); }
    public void OnNewGameClick() { }
}
class NewGameData { public static NewGameData Instance = new NewGameData(); public bool isInMainMenu = true, skipIntro; }
class PlayerStore
{
    public static PlayerStore Instance = new PlayerStore(); public static bool HasInstance = true;
    public int saveSlotId = 288, playerCash; public string runID = "native-run"; public void SaveGame() { }
}
class SavePreviewData
{
    public string customName = "APIbridge-test-harness", version = "VERSION100", startLocale = "zh", startScenarioId;
    public int credit, dayCount; public DateTime lastSaveDateTime;
    public string GetDisplayName() { return customName; }
}
class SaveUIManager
{
    public static SavePreviewData Preview = new SavePreviewData();
    public static int[] GetOrderedSlotIds() { return new[] { 288 }; }
    public static SavePreviewData GetPreview(int slot) { return Preview; }
    public static void InvalidateCache() { }
}
class SaveFiles
{
    public static bool Intact = true; public static int Mutations;
    public static string Slot(int slot) { return "save_" + slot; }
    public static string AbsolutePath(string file) { return file; }
    public static bool IsSaveFileIntact(string file, out string reason) { reason = "fixture_damage"; return Intact; }
    public static void RenameSlot(int slot, string name) { Mutations++; SaveUIManager.Preview.customName = name; }
    public static int DuplicateSlot(int slot, string name) { Mutations++; return 288; }
}
class LoadGameFrame
{
    public Node dialogRoot = new Node(); public Text dialogTitle = new Text(), dialogText = new Text();
}
class LoadGameUI
{
    private static LoadGameFrame frame = new LoadGameFrame();
    public static bool IsOpen; public static int Loads, Confirms, Cancels, NativeClicks;
    public static Queue<string> Warnings = new Queue<string>(); public static bool ThrowAfterConfirm;
    public static void Open() { IsOpen = true; }
    public static void Close() { IsOpen = false; frame.dialogRoot.SetActive(false); }
    private static void Next()
    {
        if (Warnings.Count > 0)
        {
            frame.dialogTitle.text = "Native Load"; frame.dialogText.text = Warnings.Dequeue(); frame.dialogRoot.SetActive(true);
        }
        else { Loads++; IsOpen = false; NewGameData.Instance.isInMainMenu = false; }
    }
    private static void OnLoadClicked(int slot, string file, string version) { NativeClicks++; Next(); }
    private static void OnDialogConfirm()
    {
        Confirms++; frame.dialogRoot.SetActive(false);
        if (ThrowAfterConfirm) throw new InvalidOperationException("native_callback_failed_after_invocation");
        Next();
    }
    private static void OnDialogCancel() { Cancels++; frame.dialogRoot.SetActive(false); }
}
class SaveAccessHarness
{
    static int assertions;
    static void Check(bool condition, string reason) { assertions++; if (!condition) throw new Exception(reason); }
    static void Reject(Action action, string reason)
    {
        try { action(); throw new Exception("expected rejection: " + reason); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains(reason), reason); }
        catch (ArgumentException ex) { Check(ex.Message.Contains(reason), reason); }
    }
    static void Main()
    {
        var saves = new SaveAccess();
        Check(saves.PollLoad(false) == null, "not ready cannot report completed");
        Check(!(bool)saves.Inspect()["dialog"]["open"], "initial inspect has no dialog");
        Reject(() => saves.Confirm(true), "no_pending_load_dialog");
        OperationBoundary.Reset(); Reject(() => saves.Load(209), "unknown_slot");
        Check(!OperationBoundary.Invoked && LoadGameUI.NativeClicks == 0, "unknown slot never invokes native load");
        SaveFiles.Intact = false; OperationBoundary.Reset();
        Reject(() => saves.Load(288), "save_not_intact:fixture_damage");
        Check(!OperationBoundary.Invoked && SaveFiles.Mutations == 0 && LoadGameUI.NativeClicks == 0, "corrupt file rejected before native repair or mutation");
        Check(saves.ExpectedSlot == -1 && !LoadGameUI.IsOpen, "damage leaves no pending load");
        SaveFiles.Intact = true;
        LoadGameUI.Warnings.Enqueue("demo warning"); LoadGameUI.Warnings.Enqueue("locale warning");
        saves.Load(288);
        Check((string)saves.PollLoad(false)["status"] == "awaiting_confirmation", "first warning returns immediately");
        Check((string)saves.Inspect()["dialog"]["text"] == "demo warning", "inspect preserves native first text");
        OperationBoundary.Reset(); Reject(() => saves.Load(288), "load_dialog_already_open");
        Check(!OperationBoundary.Invoked && LoadGameUI.NativeClicks == 1, "duplicate load cannot replace pending dialog");
        saves.Confirm(true);
        Check((string)saves.PollLoad(false)["status"] == "awaiting_confirmation", "accepted first warning surfaces second warning");
        Check((string)saves.PollLoad(true)["dialog"]["text"] == "locale warning", "dialog takes priority even with stale ready flag");
        Check(LoadGameUI.Loads == 0 && LoadGameUI.Confirms == 1, "first acceptance does not auto-accept second");
        saves.Confirm(false);
        Check(saves.ExpectedSlot == -1 && !saves.DialogOpen && LoadGameUI.Cancels == 1 && LoadGameUI.Loads == 0, "cancel second warning never loads");
        Reject(() => saves.Confirm(true), "no_pending_load_dialog");
        LoadGameUI.Warnings.Enqueue("locale warning"); saves.Load(288); saves.Confirm(true);
        var done = saves.PollLoad(true);
        Check((string)done["status"] == "completed" && (bool)done["verified"], "explicit final accept verifies actual slot");
        Check((int)done["requested_slot"] == 288 && (string)done["run_id"] == "native-run", "completed load carries requested binding");
        PlayerStore.Instance.saveSlotId = 289;
        Check((string)saves.PollLoad(true)["status"] == "outcome_unknown" && !(bool)saves.PollLoad(true)["verified"], "wrong actual slot is unknown without retry");
        Reject(() => saves.Inspect(), "main_menu_required");
        NewGameData.Instance.isInMainMenu = true; PlayerStore.Instance.saveSlotId = 288;
        LoadGameUI.Warnings.Enqueue("warning"); saves.Load(288); LoadGameUI.ThrowAfterConfirm = true; OperationBoundary.Reset();
        try { saves.Confirm(true); throw new Exception("native failure expected"); }
        catch (System.Reflection.TargetInvocationException) { Check(OperationBoundary.Invoked, "post-invocation failure remains possible effect"); }
        saves.Close(); Check(saves.ExpectedSlot == -1 && !LoadGameUI.IsOpen, "close resets expected slot");
        // New-game selection is verified before the existing save-rename boundary.
        var intended = new JObject { ["scenario_id"] = "water_merchant", ["perk_ids"] = new JArray("saving") };
        var wrong = new JObject { ["scenario_id"] = "apprentice", ["perk_ids"] = new JArray() };
        int configuredInvocations = 0, beforeRename = SaveFiles.Mutations;
        Reject(() => saves.NewTest("ordinary-save", () => configuredInvocations++), "named_APIbridge_test_save_required_max_48");
        Check(configuredInvocations == 0, "invalid name never enters new-game callbacks");
        saves.NewTest("APIbridge-test-configured", () => configuredInvocations++);
        NewGameData.Instance.skipIntro = true;
        Reject(() => saves.VerifyNewTest(intended, () => intended), "new_game_did_not_create_a_new_slot");
        PlayerStore.Instance.saveSlotId = 290;
        var mismatch = saves.VerifyNewTest(intended, () => wrong);
        Check((string)mismatch["status"] == "outcome_unknown" && !(bool)mismatch["verified"] && SaveFiles.Mutations == beforeRename,
            "wrong native selection remains unknown and is not renamed as verified");
        var configured = saves.VerifyNewTest(intended, () => (JObject)intended.DeepClone());
        Check(configuredInvocations == 1 && (bool)configured["verified"] && JToken.DeepEquals(configured["selection"], intended) &&
            SaveFiles.Mutations == beforeRename + 1, "new slot and exact selection are verified before naming");
        Console.WriteLine("PASS " + assertions + " native save boundary assertions");
    }
}
