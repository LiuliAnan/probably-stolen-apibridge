using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using QFSW.QC;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace APIbridge
{
    internal sealed class DeveloperAccess
    {
        // Read the game's own window registry, with a fixed game type/member.
        private static readonly FieldInfo WindowRegistry = typeof(CustomUIManager).GetField("windowsById", BindingFlags.Instance | BindingFlags.NonPublic);
        private readonly HashSet<string> developerWindows = new HashSet<string>();
        private static readonly HashSet<Transform> developerRoots = new HashSet<Transform>();
        internal static bool IsDeveloperRoot(Transform transform) { return developerRoots.Contains(transform); }
        internal static bool IsDeveloper(Transform transform)
        {
            for (var node = transform; node != null; node = node.parent)
                if (developerRoots.Contains(node)) return true;
            return false;
        }
        internal void RefreshExclusions()
        {
            developerRoots.RemoveWhere(t => t == null);
            if (CustomUIManager.Instance == null) return;
            foreach (var pair in Windows())
                if (pair.Value != null && pair.Value.root != null && (developerWindows.Contains(pair.Key) ||
                    pair.Key == CustomUIDebugPanel.WINDOW_ID || pair.Key == CustomUIDebugPanel.MODDING_WINDOW_ID))
                    developerRoots.Add(pair.Value.root.transform);
        }
        private static readonly string[] ConsoleNames = {
            "help", "man", "user-commands", "all-commands", "active-scene", "clear",
            "afterhour-events", "afterhour-event-start", "afterhour-event-end", "appraisal-block", "appraisal-customer", "appraisal-rank",
            "client-faces", "gun-order-test", "gun-service-test", "loc-plural-test", "loc-smart-list", "loot-list", "loot-roll",
            "mod-scan", "paper-list", "paper-open", "paper-close", "paper-reload", "paper-edit", "paper-item", "serpico-test", "tutorial-bubble" };
        private static readonly Regex ArgumentText = new Regex("^[\\p{L}\\p{N}_./:+ -]{0,160}$");
        internal JObject BlackoutFixture(JObject args)
        {
            var manager = StoreStation.Instance.storeEventManager;
            if ((string)args["action"] != "start") throw new ArgumentException("blackout_fixture_action_start_only");
            if (manager.IsBlackoutEventActive()) throw new InvalidOperationException("blackout_already_active_do_not_replay");
            if (!manager.IsPlayerAffectedByBlackout()) throw new InvalidOperationException("test_save_has_native_blackout_exemption_use_independent_new_test");
            // F9 exposes afterhour events only. This fixed native factory and event
            // lifecycle fill the station-event test gap; never toggle power flags.
            OperationBoundary.Touch();
            manager.ActivateEvent(EventListNormal.StationWideBlackout());
            manager.CheckBlackOutEvent();
            return new JObject { ["development_fixture"] = true, ["blackout_event_active"] = manager.IsBlackoutEventActive(),
                ["affected"] = manager.IsPlayerAffectedByBlackout(), ["store_power_on"] = PlayerStore.Instance.isPowerOn,
                ["native_duration_days"] = 2, ["source"] = "native_StationWideBlackout_ActivateEvent_CheckBlackOutEvent",
                ["recovery"] = "normal_native_event_expiry_and_power_service_no_manual_power_flag_override" };
        }
        private Dictionary<string, CustomUIWindow> Windows()
        {
            var manager = CustomUIManager.Instance;
            if (manager == null || WindowRegistry == null) throw new InvalidOperationException("native_ui_not_ready");
            return WindowRegistry.GetValue(manager) as Dictionary<string, CustomUIWindow> ?? new Dictionary<string, CustomUIWindow>();
        }
        private void TrackNew(IEnumerable<string> before)
        {
            var previous = new HashSet<string>(before);
            foreach (var pair in Windows()) if (pair.Value != null && pair.Value.IsVisible && !previous.Contains(pair.Key))
                developerWindows.Add(pair.Key);
        }
        internal JObject ConsoleCatalog()
        {
            return new JObject { ["supported_commands"] = new JArray(ConsoleNames), ["mode"] = "dev",
                ["arguments"] = "array of strings; inspect native signatures with man",
                ["scan_scope"] = "APIbridge only", ["arbitrary_method_execution"] = false,
                ["asynchronous_commands"] = "not_supported_in_0.1.0" };
        }
        internal JObject Console(JObject args)
        {
            string command = (string)args["command"];
            if (!ConsoleNames.Contains(command)) throw new ArgumentException("console_command_not_supported");
            var parameters = args["arguments"] as JArray ?? new JArray();
            if (parameters.Count > 8 || parameters.Any(v => v.Type != JTokenType.String || !ArgumentText.IsMatch((string)v)))
                throw new ArgumentException("invalid_console_arguments");
            if (command == "mod-scan" && (parameters.Count != 1 || (string)parameters[0] != ModEntry.Id))
                throw new ArgumentException("scan_own_mod_only");
            if (command == "loot-roll" && parameters.Count > 1 && (!int.TryParse((string)parameters[1], out int count) || count < 1 || count > 1000))
                throw new ArgumentException("loot_roll_count_1_to_1000");
            if (QuantumConsole.Instance == null) throw new InvalidOperationException("console_not_ready");
            // QC passes numeric tokens directly to Convert.ChangeType. Quotes are
            // scope delimiters for string arguments, not numeric escaping.
            string text = command + (parameters.Count == 0 ? "" : " " + String.Join(" ", parameters.Select(v => {
                string value = (string)v;
                return value.Length == 0 || value.Any(Char.IsWhiteSpace) ? "\"" + value + "\"" : value;
            })));
            var console = QuantumConsole.Instance;
            var logs = new JArray(); var sync = new object();
            Action<ILog> handler = entry => { lock (sync) { if (logs.Count < 64) logs.Add(new JObject { ["type"] = entry.Type.ToString(), ["text"] = entry.Text }); } };
            console.OnLog += handler;
            try
            {
                OperationBoundary.Touch(); object result = QuantumConsoleProcessor.InvokeCommand(text);
                JToken value;
                if (result == null) value = JValue.CreateNull();
                else if (result is string s) value = s;
                else if (result is IEnumerable<string> lines) value = new JArray(lines.Take(4096));
                else return new JObject { ["status"] = "outcome_unknown", ["reason"] = "unsupported_native_return_after_dispatch_do_not_replay",
                    ["return_type"] = result.GetType().FullName, ["logs"] = Snapshot(logs, sync) };
                if (result != null) console.LogToConsole(console.Serialize(result), true);
                return new JObject { ["status"] = "returned", ["mode"] = "dev", ["command"] = text,
                    ["value"] = value, ["logs"] = Snapshot(logs, sync), ["business_completion_verified"] = false };
            }
            finally { console.OnLog -= handler; }
        }
        private static JArray Snapshot(JArray logs, object sync) { lock (sync) return (JArray)logs.DeepClone(); }
        private static string Label(Component component)
        {
            return String.Join(" ", component.GetComponentsInChildren<TMP_Text>(true).Select(t => t.text ?? "").Where(t => t.Length > 0)).Trim();
        }
        internal JObject Open()
        {
            OperationBoundary.Touch(); CustomUIDebugPanel.Open(); developerWindows.Add(CustomUIDebugPanel.WINDOW_ID); RefreshExclusions();
            return new JObject { ["open"] = CustomUIManager.Instance.IsOpen(CustomUIDebugPanel.WINDOW_ID), ["mode"] = "dev" };
        }
        private IEnumerable<Button> Buttons(string panel)
        {
            string id = panel == "modding" ? CustomUIDebugPanel.MODDING_WINDOW_ID : CustomUIDebugPanel.WINDOW_ID;
            var window = CustomUIManager.Instance.GetWindow(id);
            return window == null || !window.IsAlive ? Enumerable.Empty<Button>() : window.root.GetComponentsInChildren<Button>(true).Where(b => b.IsInteractable());
        }
        internal JObject Catalog()
        {
            Open();
            var rows = new JArray(Buttons("main").Select(b => new JObject { ["panel"] = "main", ["name"] = Label(b) }).Where(r => (string)r["name"] != ""));
            CustomUIDebugPanel.OpenModdingPanel(); developerWindows.Add(CustomUIDebugPanel.MODDING_WINDOW_ID);
            foreach (var button in Buttons("modding")) if (Label(button) != "") rows.Add(new JObject { ["panel"] = "modding", ["name"] = Label(button) });
            CustomUIManager.Instance.CloseWindow(CustomUIDebugPanel.MODDING_WINDOW_ID);
            Open();
            return new JObject { ["entries"] = rows, ["mode"] = "dev", ["source"] = "actual_native_F9_buttons", ["scope"] = "ordinary_main_and_modding_panels" };
        }
        internal JObject Execute(JObject args)
        {
            string panel = (string)args["panel"] ?? "main", name = (string)args["name"];
            if (panel != "main" && panel != "modding") throw new ArgumentException("unsupported_f9_panel");
            Open();
            if (panel == "modding") { CustomUIDebugPanel.OpenModdingPanel(); developerWindows.Add(CustomUIDebugPanel.MODDING_WINDOW_ID); }
            var matches = Buttons(panel).Where(b => Label(b) == name).ToArray();
            if (matches.Length != 1) throw new ArgumentException("f9_name_missing_or_ambiguous_use_catalog");
            var before = new JObject { ["name"] = name, ["panel"] = panel, ["cash_before"] = PlayerStore.Instance.playerCash,
                ["window_ids_before"] = new JArray(Windows().Where(w => w.Value.IsVisible).Select(w => w.Key)) };
            matches[0].onClick.Invoke();
            TrackNew(before["window_ids_before"].Values<string>()); RefreshExclusions();
            return before;
        }
        internal JObject Verify(JObject before)
        {
            TrackNew(before["window_ids_before"].Values<string>()); RefreshExclusions();
            int cash = PlayerStore.Instance.playerCash;
            string name = (string)before["name"];
            bool money = name == "Add 500 Credit" || name == "Add 10000 Credit" || name == "Set Credit to 0";
            bool verified = money && cash == (name == "Set Credit to 0" ? 0 : (int)before["cash_before"] + (name == "Add 500 Credit" ? 500 : 10000));
            return new JObject { ["status"] = money ? verified ? "completed" : "outcome_unknown" : "invoked",
                ["mode"] = "dev", ["name"] = name, ["cash_before"] = before["cash_before"], ["cash_after"] = cash,
                ["business_completion_verified"] = verified, ["ui"] = Ui() };
        }
        internal JObject Ui()
        {
            var rows = new JArray();
            foreach (var pair in Windows().Where(p => developerWindows.Contains(p.Key) && p.Value != null && p.Value.IsVisible).ToArray())
            {
                var root = pair.Value.root;
                var controls = new JArray();
                foreach (var b in root.GetComponentsInChildren<Button>())
                    controls.Add(new JObject { ["id"] = "button:" + b.GetInstanceID(), ["kind"] = "button", ["text"] = Label(b), ["enabled"] = b.IsInteractable() });
                foreach (var input in root.GetComponentsInChildren<TMP_InputField>())
                    controls.Add(new JObject { ["id"] = "input:" + input.GetInstanceID(), ["kind"] = "input", ["text"] = input.text, ["enabled"] = input.IsInteractable() });
                foreach (var toggle in root.GetComponentsInChildren<Toggle>())
                    controls.Add(new JObject { ["id"] = "toggle:" + toggle.GetInstanceID(), ["kind"] = "toggle", ["text"] = Label(toggle), ["value"] = toggle.isOn });
                foreach (var dropdown in root.GetComponentsInChildren<TMP_Dropdown>())
                    controls.Add(new JObject { ["id"] = "dropdown:" + dropdown.GetInstanceID(), ["kind"] = "dropdown", ["value"] = dropdown.value,
                        ["options"] = new JArray(dropdown.options.Select(o => o.text)) });
                foreach (var click in root.GetComponentsInChildren<MonoBehaviour>().Where(c => c is IPointerClickHandler && !(c is Selectable)))
                    controls.Add(new JObject { ["id"] = "pointer:" + click.GetInstanceID(), ["kind"] = "pointer_click",
                        ["text"] = Label(click.transform.parent ?? click.transform), ["object_name"] = click.name,
                        ["enabled"] = click.isActiveAndEnabled });
                rows.Add(new JObject { ["window_id"] = pair.Key, ["controls"] = controls,
                    ["texts"] = new JArray(root.GetComponentsInChildren<TMP_Text>().Select(t => t.text)) });
            }
            return new JObject { ["windows"] = rows, ["mode"] = "dev" };
        }
        internal JObject UiAction(JObject args)
        {
            string windowId = (string)args["window_id"], id = (string)args["control_id"];
            if (!developerWindows.Contains(windowId)) throw new ArgumentException("not_a_developer_window");
            var window = CustomUIManager.Instance.GetWindow(windowId);
            if (window == null || !window.IsVisible) throw new InvalidOperationException("developer_window_closed");
            var before = Windows().Where(p => p.Value.IsVisible).Select(p => p.Key).ToArray();
            // Native filters rebuild and destroy their entire window synchronously.
            // Resolve the single callback before invoking it; never traverse the old root afterwards.
            Action invoke = null;
            var b = window.root.GetComponentsInChildren<Button>().SingleOrDefault(c => "button:" + c.GetInstanceID() == id);
            var input = window.root.GetComponentsInChildren<TMP_InputField>().SingleOrDefault(c => "input:" + c.GetInstanceID() == id);
            var toggle = window.root.GetComponentsInChildren<Toggle>().SingleOrDefault(c => "toggle:" + c.GetInstanceID() == id);
            var dropdown = window.root.GetComponentsInChildren<TMP_Dropdown>().SingleOrDefault(c => "dropdown:" + c.GetInstanceID() == id);
            var click = window.root.GetComponentsInChildren<MonoBehaviour>().SingleOrDefault(c => "pointer:" + c.GetInstanceID() == id && c is IPointerClickHandler && !(c is Selectable));
            if (b != null)
            { if (!b.IsInteractable()) throw new InvalidOperationException("button_disabled"); invoke = () => b.onClick.Invoke(); }
            else if (input != null)
            {
                string value = (string)args["value"];
                if (!input.IsInteractable() || input.readOnly || value == null || value.Length > 256) throw new ArgumentException("invalid_input");
                invoke = () => { input.text = value; if (input != null) input.onEndEdit.Invoke(value); };
            }
            else if (toggle != null)
            { if (!toggle.IsInteractable()) throw new InvalidOperationException("toggle_disabled"); bool value = (bool)args["value"]; invoke = () => toggle.isOn = value; }
            else if (dropdown != null)
            {
                int value = (int)args["value"];
                if (!dropdown.IsInteractable() || value < 0 || value >= dropdown.options.Count) throw new ArgumentException("invalid_dropdown");
                invoke = () => dropdown.value = value;
            }
            else if (click != null)
            {
                if (!click.isActiveAndEnabled || EventSystem.current == null) throw new InvalidOperationException("pointer_control_unavailable");
                var pointer = new PointerEventData(EventSystem.current) {
                    button = PointerEventData.InputButton.Left, clickCount = 1,
                    position = PlayerSurface.ScreenPoint(click) };
                invoke = () => ((IPointerClickHandler)click).OnPointerClick(pointer);
            }
            if (invoke == null) throw new ArgumentException("stale_developer_control");
            OperationBoundary.Touch(); invoke();
            TrackNew(before); RefreshExclusions();
            return new JObject { ["status"] = "invoked", ["mode"] = "dev", ["ui"] = Ui(), ["business_completion_verified"] = false };
        }
        internal JObject Close()
        {
            OperationBoundary.Touch();
            foreach (string id in developerWindows.ToArray()) CustomUIManager.Instance.CloseWindow(id);
            developerWindows.Clear();
            return new JObject { ["closed"] = true };
        }
    }
}
