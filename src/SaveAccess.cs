using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    internal sealed class SaveAccess
    {
        // REV12 public API lacks a select-slot method. These fixed members are
        // the native load-row handler and its own dialog, not arbitrary reflection.
        private static readonly MethodInfo LoadClick = typeof(LoadGameUI).GetMethod("OnLoadClicked", BindingFlags.NonPublic | BindingFlags.Static, null,
            new[] { typeof(int), typeof(string), typeof(string) }, null);
        private static readonly FieldInfo Frame = typeof(LoadGameUI).GetField("frame", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly MethodInfo ConfirmClick = typeof(LoadGameUI).GetMethod("OnDialogConfirm", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly MethodInfo CancelClick = typeof(LoadGameUI).GetMethod("OnDialogCancel", BindingFlags.NonPublic | BindingFlags.Static);
        internal int ExpectedSlot { get; private set; } = -1;
        private int[] slotsBeforeNew;
        private string newTestName;
        private string namedTestRun, namedTestName;
        private int namedTestSlot = -1;
        internal void BindLoadedTest()
        {
            namedTestRun = namedTestName = null; namedTestSlot = -1;
            if (!PlayerStore.HasInstance) return;
            int slot = PlayerStore.Instance.saveSlotId;
            string name = SaveUIManager.GetPreview(slot)?.customName;
            if (slot == 209 || slot == 210 || name == null || !name.StartsWith("APIbridge-test", StringComparison.Ordinal)) return;
            namedTestRun = PlayerStore.Instance.runID; namedTestName = name; namedTestSlot = slot;
        }
        internal string BoundTestName
        {
            get { return PlayerStore.HasInstance && namedTestSlot == PlayerStore.Instance.saveSlotId &&
                namedTestRun == PlayerStore.Instance.runID ? namedTestName : null; }
        }
        internal string EnsureNamedTest()
        {
            int slot = PlayerStore.Instance.saveSlotId;
            if (slot == 209 || slot == 210) throw new InvalidOperationException("original_save_not_a_development_fixture");
            string name = SaveUIManager.GetPreview(slot)?.customName;
            if (name != null && name.StartsWith("APIbridge-test", StringComparison.Ordinal)) return name;
            // Native autosave regenerates preview metadata and loses customName. Only restore
            // the exact name bound when this same slot AND run was explicitly loaded/created.
            if (!String.IsNullOrEmpty(name) || namedTestSlot != slot || namedTestRun != PlayerStore.Instance.runID || namedTestName == null)
                throw new InvalidOperationException("fixture_only_in_named_APIbridge_test_save");
            OperationBoundary.Touch(); SaveFiles.RenameSlot(slot, namedTestName); SaveUIManager.InvalidateCache();
            if (SaveUIManager.GetPreview(slot)?.customName != namedTestName) throw new InvalidOperationException("test_name_restore_failed");
            return namedTestName;
        }
        private LoadGameFrame CurrentFrame { get { return Frame?.GetValue(null) as LoadGameFrame; } }
        internal bool DialogOpen { get { var f = CurrentFrame; return f != null && f.dialogRoot != null && f.dialogRoot.activeInHierarchy; } }
        private static void RequireMenu()
        {
            if (MainMenuUIController.Instance == null || NewGameData.Instance == null || !NewGameData.Instance.isInMainMenu)
                throw new InvalidOperationException("main_menu_required");
        }
        internal JObject List()
        {
            RequireMenu();
            var rows = new JArray();
            foreach (int id in SaveUIManager.GetOrderedSlotIds())
            {
                var p = SaveUIManager.GetPreview(id);
                if (p == null) { rows.Add(new JObject { ["slot_id"] = id, ["available"] = false }); continue; }
                rows.Add(new JObject { ["slot_id"] = id, ["display_name"] = p.GetDisplayName(),
                    ["custom_name"] = p.customName, ["cash"] = p.credit, ["day"] = p.dayCount,
                    ["saved_at"] = p.lastSaveDateTime.ToString("o"), ["version"] = p.version,
                    ["locale"] = p.startLocale, ["scenario_id"] = p.startScenarioId,
                    ["available"] = true });
            }
            return new JObject { ["slots"] = rows, ["load_menu_open"] = LoadGameUI.IsOpen };
        }
        internal void Open() { RequireMenu(); OperationBoundary.Touch(); MainMenuUIController.Instance.OnLoadGameClick(); }
        internal void Close() { RequireMenu(); OperationBoundary.Touch(); LoadGameUI.Close(); ExpectedSlot = -1; }
        internal void Load(int slot)
        {
            RequireMenu();
            if (LoadClick == null) throw new InvalidOperationException("rev12_load_handler_unavailable");
            if (!SaveUIManager.GetOrderedSlotIds().Contains(slot)) throw new ArgumentException("unknown_slot");
            string reason;
            if (!SaveFiles.IsSaveFileIntact(SaveFiles.AbsolutePath(SaveFiles.Slot(slot)), out reason))
                throw new InvalidOperationException("save_not_intact:" + reason);
            if (!LoadGameUI.IsOpen) Open();
            if (DialogOpen) throw new InvalidOperationException("load_dialog_already_open");
            ExpectedSlot = slot;
            // Keeps native integrity/version/locale warnings and the scene transition.
            OperationBoundary.Touch(); LoadClick.Invoke(null, new object[] { slot, null, null });
        }
        internal JObject Dialog()
        {
            var f = CurrentFrame;
            return new JObject { ["open"] = DialogOpen, ["slot_id"] = ExpectedSlot,
                ["title"] = f?.dialogTitle?.text, ["text"] = f?.dialogText?.text };
        }
        internal JObject Inspect()
        {
            RequireMenu();
            return new JObject { ["load_menu_open"] = LoadGameUI.IsOpen, ["dialog"] = Dialog() };
        }
        internal JObject PollLoad(bool ready)
        {
            // The native confirm action may open another warning (demo, then locale).
            // Surface every dialog and wait for another explicit confirm/cancel.
            if (DialogOpen) return new JObject { ["status"] = "awaiting_confirmation", ["slot_id"] = ExpectedSlot, ["dialog"] = Dialog() };
            if (!ready) return null;
            int actual = PlayerStore.Instance.saveSlotId;
            return new JObject { ["status"] = actual == ExpectedSlot ? "completed" : "outcome_unknown",
                ["requested_slot"] = ExpectedSlot, ["actual_slot"] = actual,
                ["run_id"] = PlayerStore.Instance.runID, ["verified"] = actual == ExpectedSlot };
        }
        internal void Confirm(bool accept)
        {
            RequireMenu();
            if (ExpectedSlot < 0 || !DialogOpen) throw new InvalidOperationException("no_pending_load_dialog");
            OperationBoundary.Touch(); (accept ? ConfirmClick : CancelClick).Invoke(null, null);
            if (!accept) ExpectedSlot = -1;
        }
        internal JObject Duplicate(int slot, string name)
        {
            RequireMenu();
            if (String.IsNullOrWhiteSpace(name) || name.Length > 48) throw new ArgumentException("test_save_name_required_max_48");
            if (!SaveUIManager.GetOrderedSlotIds().Contains(slot)) throw new ArgumentException("unknown_slot");
            OperationBoundary.Touch(); int created = SaveFiles.DuplicateSlot(slot, name);
            SaveUIManager.InvalidateCache();
            if (!SaveUIManager.GetOrderedSlotIds().Contains(created))
                throw new InvalidOperationException("duplicate_not_registered_do_not_retry");
            if (LoadGameUI.IsOpen) { LoadGameUI.Close(); LoadGameUI.Open(); }
            return new JObject { ["source_slot"] = slot, ["slot_id"] = created, ["name"] = name,
                ["verified"] = SaveUIManager.GetPreview(created)?.customName == name };
        }
        private static T NewGameFrame<T>() where T : NewGamePanelFrame
        {
            var frame = UnityEngine.Object.FindObjectsOfType<T>().SingleOrDefault(f => f.gameObject.activeInHierarchy);
            if (frame == null || frame.continueButton == null || !frame.continueButton.IsInteractable())
                throw new InvalidOperationException("native_new_game_screen_not_ready:" + typeof(T).Name);
            return frame;
        }
        internal void NewTest(string name, Action configuredStart = null)
        {
            RequireMenu();
            if (String.IsNullOrWhiteSpace(name) || !name.StartsWith("APIbridge-test", StringComparison.Ordinal) || name.Length > 48)
                throw new ArgumentException("named_APIbridge_test_save_required_max_48");
            if (LoadGameUI.IsOpen || NewGameSpecializationUI.IsOpen || NewGamePerksUI.IsOpen || NewGameDifficultyUI.IsOpen)
                throw new InvalidOperationException("close_existing_new_or_load_menu_first");
            slotsBeforeNew = SaveUIManager.GetOrderedSlotIds().ToArray(); newTestName = name;
            if (configuredStart != null) { configuredStart(); return; }
            OperationBoundary.Touch(); MainMenuUIController.Instance.OnNewGameClick();
            NewGameFrame<NewGameSpecializationFrame>().continueButton.onClick.Invoke();
            NewGameFrame<NewGamePerksFrame>().continueButton.onClick.Invoke();
            var difficulty = NewGameFrame<NewGameDifficultyFrame>();
            if (!NewGameData.Instance.skipIntro)
            {
                if (difficulty.skipIntro == null || !difficulty.skipIntro.button.IsInteractable())
                    throw new InvalidOperationException("native_skip_intro_checkbox_unavailable");
                difficulty.skipIntro.button.onClick.Invoke();
                // The first-run warning is accepted only for this explicit skip-intro test operation.
                var confirm = MainMenuUIController.Instance.confirmPanelUIManager;
                if (confirm != null && confirm.panel != null && confirm.panel.activeInHierarchy) confirm.OnYesClick();
            }
            if (!NewGameData.Instance.skipIntro) throw new InvalidOperationException("native_skip_intro_not_selected");
            NewGameFrame<NewGameDifficultyFrame>().continueButton.onClick.Invoke();
        }
        internal JObject VerifyNewTest(JObject expected = null, Func<JObject> actualSelection = null)
        {
            int slot = PlayerStore.Instance.saveSlotId;
            if (slot < 0 || slot == 209 || slot == 210 || slotsBeforeNew == null || slotsBeforeNew.Contains(slot))
                throw new InvalidOperationException("new_game_did_not_create_a_new_slot");
            if (!NewGameData.Instance.skipIntro) throw new InvalidOperationException("new_game_skip_intro_verification_failed");
            var actual = actualSelection?.Invoke();
            if (expected != null && !JToken.DeepEquals(expected, actual))
                return new JObject { ["status"] = "outcome_unknown", ["reason"] = "created_slot_selection_did_not_match_no_replay",
                    ["slot_id"] = slot, ["verified"] = false, ["requested_selection"] = expected, ["selection"] = actual };
            SaveFiles.RenameSlot(slot, newTestName); SaveUIManager.InvalidateCache();
            bool named = SaveUIManager.GetPreview(slot)?.customName == newTestName;
            if (named) BindLoadedTest();
            var result = new JObject { ["status"] = named ? "completed" : "outcome_unknown", ["slot_id"] = slot,
                ["name"] = newTestName, ["skip_intro"] = true, ["verified"] = named,
                ["source"] = "native_new_game_screen_buttons_and_skip_intro_checkbox" };
            if (actual != null) result["selection"] = actual;
            return result;
        }
        internal JObject CheckpointTest()
        {
            int slot = PlayerStore.Instance.saveSlotId;
            string name = EnsureNamedTest();
            OperationBoundary.Touch(); PlayerStore.Instance.SaveGame();
            // Native SaveGame may rebuild preview metadata. Preserve this exact existing test name.
            SaveFiles.RenameSlot(slot, name); SaveUIManager.InvalidateCache();
            var after = SaveUIManager.GetPreview(slot);
            return new JObject { ["development_fixture"] = true, ["slot_id"] = slot, ["name"] = name,
                ["verified"] = after != null && after.customName == name && after.credit == PlayerStore.Instance.playerCash,
                ["source"] = "native_PlayerStore_SaveGame_and_preserved_test_name",
                ["next"] = "quit_then_load_same_named_test_slot_and_check_native_effects" };
        }
    }
}
