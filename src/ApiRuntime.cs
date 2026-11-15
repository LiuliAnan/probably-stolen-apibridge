using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace APIbridge
{
    // All game work stays on Unity's thread. Transport uses only the official,
    // per-mod data-folder API; no listener or executable is started by the Mod.
    public sealed class ApiRuntime : MonoBehaviour
    {
        internal readonly string Session = Guid.NewGuid().ToString("N");
        private static readonly Regex RequestName = new Regex("^req-([a-f0-9]{32})\\.json$");
        private ModLog log;
        private Func<bool> bridgeEnabled, developer;
        private PlayerSurface surface = new PlayerSurface();
        private readonly SaveAccess saves = new SaveAccess();
        private readonly DeveloperAccess tools = new DeveloperAccess();
        private readonly SpeedAccess speed = new SpeedAccess();
        private JObject observation = new JObject { ["ready"] = false };
        private JObject active;
        private Func<JObject> check;
        private float deadline, nextPoll, nextPublish, nextLegacyPoll;
        private long stateVersion;
        private string fingerprint;
        private bool loaded, stopped, nativeDevMode;
        private long stopEpoch;
        internal bool Ready { get { return loaded && EmporiumEntry.Instance != null && PlayerStore.HasInstance && StoreUIManager.Instance != null; } }

        internal void Configure(ModLog logger, Func<bool> on, Func<bool> dev)
        {
            log = logger; bridgeEnabled = on; developer = dev;
            SceneManager.activeSceneChanged += SceneChanged;
            Publish();
        }
        public void Loading() { loaded = false; ResetObservation(); }
        public void Loaded() { loaded = true; nextPublish = 0; saves.BindLoadedTest(); }
        public void NetworkUnlocked(string id) { if (Ready && !PlayerStore.Instance.devMode) surface.Network.Unlocked(id); }
        public void NewGame(string scenario) { Loading(); Loaded(); }
        public void NightlyBefore() { if (Ready && !PlayerStore.Instance.devMode) surface.Retail.NightBefore(); }
        public void NightlyAfter() { if (Ready && !PlayerStore.Instance.devMode) surface.Retail.NightAfter(); }
        public void SleepBefore() { if (Ready && !PlayerStore.Instance.devMode) { surface.Workbench.InvalidateAll("native_sleep_processing_or_decay_retest"); surface.Retail.SleepBefore(); } }
        public void SleepAfter() { if (Ready && !PlayerStore.Instance.devMode) surface.Retail.SleepAfter(); }
        private void SceneChanged(Scene from, Scene to) { loaded = false; ResetObservation(); }
        private void ResetObservation()
        {
            surface = new PlayerSurface(); fingerprint = null;
            observation = new JObject { ["ready"] = false }; stateVersion++;
        }
        internal void Shutdown()
        {
            if (active != null) Finish("outcome_unknown", new JObject { ["reason"] = "mod_stopped_after_dispatch_do_not_replay" });
            speed.Restore();
            SceneManager.activeSceneChanged -= SceneChanged;
            Write("state.json", new JObject { ["online"] = false, ["session_id"] = Session });
        }
        private void Update()
        {
            if (!KeyBindHelper.SuppressHotkeys && Input.GetKeyDown(KeyCode.F11))
            {
                stopped = true;
                stopEpoch++;
                if (active != null) Finish("outcome_unknown", new JObject { ["reason"] = "player_stopped_pending_operation" });
                speed.Restore();
            }
            if (!KeyBindHelper.SuppressHotkeys && Input.GetKeyDown(KeyCode.F10)) stopped = false;
            if (active != null && check != null)
            {
                try
                {
                    var result = check();
                    if (result != null) Finish((string)result["status"] ?? "completed", result);
                    else if (Time.realtimeSinceStartup >= deadline)
                        Finish("outcome_unknown", new JObject { ["reason"] = "verification_timeout_do_not_replay" });
                }
                catch (Exception ex) { Finish("outcome_unknown", Error(ex)); }
            }
            if (Time.realtimeSinceStartup >= nextPublish)
            {
                nextPublish = Time.realtimeSinceStartup + .5f;
                try { Publish(); } catch (Exception ex) { log.Error("State publish: " + ex.Message); }
            }
            if (active != null || Time.realtimeSinceStartup < nextPoll || !bridgeEnabled()) return;
            nextPoll = Time.realtimeSinceStartup + .1f;
            try
            {
                // New clients publish an atomic single-request hint. Keep original request and
                // dispatch files as the source of truth; the hint may be lost without losing work.
                if (ModHelper.ModDataFileExists(ModEntry.Id, "inbox.json"))
                {
                    string name = null;
                    try { name = (string)JObject.Parse(ModHelper.ReadModDataFileText(ModEntry.Id, "inbox.json"))["request_file"]; }
                    catch (Exception ex) { log.Error("Invalid request hint: " + ex.Message); }
                    finally { ModHelper.DeleteModDataFile(ModEntry.Id, "inbox.json"); }
                    if (name != null && RequestName.IsMatch(name) && ModHelper.ModDataFileExists(ModEntry.Id, name)) Process(name);
                    if (active != null) return;
                }
                // Backward-compatible recovery for old clients and concurrently missed hints.
                // Avoid recursively sorting tens of thousands of historical receipts every frame.
                if (Time.realtimeSinceStartup < nextLegacyPoll) return;
                nextLegacyPoll = Time.realtimeSinceStartup + 10f;
                foreach (string name in ModHelper.ListModDataFiles(ModEntry.Id).Where(n => RequestName.IsMatch(n)).Take(32))
                { Process(name); if (active != null) break; }
            }
            catch (Exception ex) { log.Error("Request poll: " + ex.Message); }
        }

        public void Publish()
        {
            if (Ready)
            {
                bool currentDevMode = PlayerStore.Instance.devMode;
                if (nativeDevMode != currentDevMode) { nativeDevMode = currentDevMode; ResetObservation(); }
                try
                {
                    tools.RefreshExclusions();
                    var current = nativeDevMode ? new JObject { ["ready"] = false,
                        ["reason"] = "native_dev_mode_exposes_hidden_truth_player_projection_suspended" } : surface.Capture();
                    // F9 data is a separate development surface, not player knowledge.
                    var comparison = (JObject)current.DeepClone(); comparison.Remove("last_effect");
                    // A hovered PixelWindow increments focusStamp every frame even with unchanged order.
                    // Sibling order, reachability and all other window state remain in the fingerprint.
                    foreach (var window in (comparison["windows"]?["entries"] as JArray ?? new JArray()).OfType<JObject>())
                        window.Remove("focus_stamp");
                    // Floating world hints animate their coordinates without changing the native
                    // callback. Actions resolve current handles/reachability again before invoking;
                    // coordinate metadata is informational, never the action's input.
                    foreach (var action in (comparison["actions"] as JArray ?? new JArray()).OfType<JObject>())
                    { action.Remove("screen_x"); action.Remove("screen_y"); }
                    string next = comparison.ToString(Formatting.None);
                    if (next != fingerprint) { stateVersion++; fingerprint = next; }
                    observation = current;
                }
                catch (Exception ex)
                {
                    ResetObservation(); observation["error"] = ex.Message;
                }
            }
            var state = new JObject {
                ["online"] = true, ["mod_id"] = ModEntry.Id, ["mod_version"] = ModEntry.Version,
                ["protocol"] = 1, ["session_id"] = Session, ["state_version"] = stateVersion,
                ["observed_at_ms"] = Now(), ["scene"] = SceneManager.GetActiveScene().name,
                ["game_version"] = PlayerStore.VERSION, ["ready"] = Ready,
                ["stopped"] = stopped, ["developer_enabled"] = developer(),
                ["stop_epoch"] = stopEpoch,
                ["native_dev_mode"] = Ready && PlayerStore.Instance.devMode,
                ["load_menu_open"] = LoadGameUI.IsOpen, ["speed"] = speed.Read(),
                ["state"] = observation.DeepClone()
            };
            if (Ready) { state["slot_id"] = PlayerStore.Instance.saveSlotId; state["run_id"] = PlayerStore.Instance.runID; }
            Write("state.json", state);
        }

        private void Process(string name)
        {
            JObject request;
            try { request = JObject.Parse(ModHelper.ReadModDataFileText(ModEntry.Id, name)); }
            catch { return; } // A concurrent partial write is retried, never dispatched.
            string id = RequestName.Match(name).Groups[1].Value;
            if ((string)request["request_id"] != id) { ModHelper.DeleteModDataFile(ModEntry.Id, name); return; }
            string resultName = "res-" + id + ".json", dispatchName = "dispatch-" + id + ".json";
            if (ModHelper.ModDataFileExists(ModEntry.Id, resultName))
            { ModHelper.DeleteModDataFile(ModEntry.Id, name); return; }
            active = request;
            if (ModHelper.ModDataFileExists(ModEntry.Id, dispatchName))
            {
                Finish("outcome_unknown", new JObject { ["reason"] = "previous_dispatch_without_receipt_no_replay" }); return;
            }
            if ((string)request["session_id"] != Session)
            { Finish("rejected", new JObject { ["reason"] = "stale_session" }); return; }
            if ((long?)request["expires_at_ms"] == null || (long)request["expires_at_ms"] < Now())
            { Finish("rejected", new JObject { ["reason"] = "request_expired" }); return; }
            string op = (string)request["operation"];
            if (stopped && op != "state.query" && op != "capabilities.list" && op != "bridge.stop" && op != "bridge.resume")
            { Finish("rejected", new JObject { ["reason"] = "player_stopped_press_F10_to_resume" }); return; }
            // Durable dispatch intent is written before touching game state.
            Write(dispatchName, new JObject { ["request"] = request.DeepClone(), ["dispatched_at_ms"] = Now() });
            OperationBoundary.Reset();
            try
            {
                var result = Dispatch(op, request["args"] as JObject ?? new JObject());
                if (result != null) Finish((string)result["status"] ?? "completed", result);
            }
            catch (Exception ex) { Finish(OperationBoundary.Invoked ? "outcome_unknown" : "rejected", Error(ex)); }
        }
        private JObject Dispatch(string op, JObject args)
        {
            switch (op)
            {
                case "capabilities.list": return Capabilities();
                case "bridge.stop": OperationBoundary.Touch(); stopped = true; stopEpoch++; speed.Restore(); Publish(); return new JObject { ["stopped"] = true, ["stop_epoch"] = stopEpoch };
                case "bridge.resume": OperationBoundary.Touch(); stopped = false; Publish(); return new JObject { ["stopped"] = false, ["task_auto_resume"] = false };
                case "state.query": Publish(); return Query(args);
                case "business.inspect": RequirePlayer(); Publish(); return BusinessAccess.Capture();
                case "afterhours.inspect": RequirePlayer(); Publish(); return surface.Afterhours.Capture();
                case "afterhours.open": RequirePlayer(); Publish(); return surface.Afterhours.Open();
                case "afterhours.confirm_departure": RequirePlayer(); Publish(); return surface.Afterhours.ConfirmDeparture(args);
                case "afterhours.choose_bag": RequirePlayer(); Publish(); return surface.Afterhours.ChooseBag(args);
                case "afterhours.close_map": RequirePlayer(); Publish(); return surface.Afterhours.CloseMap();
                case "afterhours.select": RequirePlayer(); Publish(); return surface.Afterhours.Select(args);
                case "afterhours.travel": RequirePlayer(); Publish(); Begin(25, surface.Afterhours.Travel(args)); return null;
                case "afterhours.return": RequirePlayer(); Publish(); Begin(25, surface.Afterhours.Return()); return null;
                case "afterhours.confirm_return": RequirePlayer(); Publish(); Begin(25, surface.Afterhours.ConfirmReturn(args)); return null;
                case "afterhours.commissary.open": RequirePlayer(); Publish(); return surface.Afterhours.CommissaryOpen();
                case "afterhours.commissary.close": RequirePlayer(); Publish(); return surface.Afterhours.CommissaryClose();
                case "afterhours.commissary.select": RequirePlayer(); Publish(); return surface.Afterhours.SelectProduct(args);
                case "afterhours.commissary.buy": RequirePlayer(); Publish(); return surface.Afterhours.Buy(args);
                case "afterhours.commissary.redeem": RequirePlayer(); Publish(); return surface.Afterhours.Redeem(args);
                case "afterhours.scavenge": RequirePlayer(); Publish(); return surface.Afterhours.Scavenge(args);
                case "network.inspect": RequirePlayer(); Publish(); return surface.Network.Capture();
                case "network.select": RequirePlayer(); Publish(); return surface.Network.Select(args);
                case "network.tab": RequirePlayer(); Publish(); return surface.Network.Tab(args);
                case "network.dial": RequirePlayer(); Publish(); return surface.Network.Dial(args);
                case "network.phone": RequirePlayer(); Publish(); return surface.Network.PhoneControl(args);
                case "network.close": RequirePlayer(); Publish(); return surface.Network.Close();
                case "network.purchase":
                    RequirePlayer(); Publish(); var purchase = surface.Network.Purchase(args);
                    if ((bool)purchase["verified"]) surface.Retail.NetworkPayment(purchase);
                    return purchase;
                case "developer.network.prepare":
                case "developer.afterhours.samples":
                case "developer.tools.prepare":
                case "developer.production.prepare":
                case "developer.automation.prepare":
                    RequireDev(); RequirePlayer(); Publish();
                    saves.EnsureNamedTest();
                    return op == "developer.automation.prepare" ? surface.Workbench.Automation.Prepare(args) : op == "developer.production.prepare" ? surface.Workbench.Production.Prepare(args) : op == "developer.network.prepare" ? NetworkAccess.Prepare(args) : op == "developer.tools.prepare" ? surface.Workbench.Operations.Prepare(args) : surface.Afterhours.PrepareStamps();
                case "developer.test.checkpoint": RequireDev(); RequirePlayer(); return saves.CheckpointTest();
                case "knowledge.read": RequirePlayer(); Publish(); return surface.Workbench.Knowledge.Read(args);
                case "items.detail": RequirePlayer(); Publish(); return surface.Inspect((string)args["item_id"], (string)args["item_token"]);
                case "items.targets": RequirePlayer(); Publish(); return surface.Workbench.Targets(args);
                case "items.use": RequirePlayer(); Publish(); return surface.Workbench.Use(args);
                case "tools.catalog": RequirePlayer(); return surface.Workbench.Tools.Catalog();
                case "tools.read": RequirePlayer(); Publish(); return surface.Workbench.Tools.Read(args);
                case "tools.genetics": RequirePlayer(); Publish(); return surface.Workbench.Tools.Gene(args);
                case "tools.close": RequirePlayer(); Publish(); return surface.Workbench.Tools.Close(args);
                case "tools.match_label": RequirePlayer(); Publish(); return surface.Workbench.Tools.Match(args);
                case "items.activate": RequirePlayer(); Publish(); return surface.Workbench.Operations.Activate(args);
                case "items.toggle": RequirePlayer(); Publish(); return surface.Workbench.Operations.Activate(args, true);
                case "items.confirmation": RequirePlayer(); Publish(); return surface.Workbench.Operations.Confirmation();
                case "items.confirm": RequirePlayer(); Publish(); return surface.Workbench.Operations.Confirm(args);
                case "labels.inspect": RequirePlayer(); Publish(); return surface.Workbench.Operations.Labels(args);
                case "labels.set": RequirePlayer(); Publish(); return surface.Workbench.Operations.SetLabel(args);
                case "labels.close": RequirePlayer(); Publish(); return surface.Workbench.Operations.CloseLabel();
                case "liquid.transfer": RequirePlayer(); Publish(); return surface.Workbench.Operations.Liquid(args);
                case "items.move": RequirePlayer(); Publish(); return surface.Workbench.Move(args);
                case "items.move.preview": RequirePlayer(); Publish(); return surface.Workbench.Preview(args);
                case "storage.layout":
                    RequirePlayer(); Publish(); var layout = surface.Layout.Capture(args); layout["state_version"] = stateVersion; return layout;
                case "storage.open": RequirePlayer(); Publish(); return surface.Layout.Open(args);
                case "storage.accepts": RequirePlayer(); Publish(); return surface.Layout.Accepts(args);
                case "showcase.inspect": RequirePlayer(); Publish(); return surface.Retail.Inspect();
                case "showcase.move": RequirePlayer(); Publish(); return surface.Retail.Move(args, surface.Workbench);
                case "shop.ledger.start": RequirePlayer(); Publish(); return surface.Retail.StartLedger();
                case "shop.ledger": RequirePlayer(); Publish(); return surface.Retail.Ledger();
                case "water.inspect": RequirePlayer(); Publish(); return surface.Workbench.InspectWater(args);
                case "water.close": RequirePlayer(); return surface.Workbench.CloseWater();
                case "inspection.read": RequirePlayer(); Publish(); return surface.Workbench.Inspection.Read(args);
                case "inspection.close": RequirePlayer(); return surface.Workbench.Inspection.Close();
                case "trade.inspect": RequirePlayer(); Publish(); return surface.Trade.Capture();
                case "trade.stage": RequirePlayer(); Publish(); return surface.Trade.Stage(args);
                case "trade.select": RequirePlayer(); Publish(); return surface.Trade.Select(args);
                case "trade.buy": RequirePlayer(); Publish(); return surface.Trade.Settle(args, "buy");
                case "trade.sell": RequirePlayer(); Publish(); return surface.Trade.Settle(args, "sell");
                case "trade.wholesale": RequirePlayer(); Publish(); return surface.Trade.Settle(args, "wholesale");
                case "trade.order_deliver": RequirePlayer(); Publish(); return surface.Trade.DeliverOrder(args);
                case "shop.control": RequirePlayer(); Publish(); return surface.Trade.Control(args);
                case "shop.report": RequirePlayer(); Publish(); return surface.Trade.Report();
                case "developer.trade.enqueue":
                case "developer.inspection.samples":
                    RequireDev(); RequirePlayer(); Publish();
                    var tradeSlot = SaveUIManager.GetPreview(PlayerStore.Instance.saveSlotId);
                    if (tradeSlot == null || !(tradeSlot.customName ?? "").StartsWith("APIbridge-test", StringComparison.Ordinal))
                        throw new InvalidOperationException("fixture_only_in_named_APIbridge_test_save");
                    return op == "developer.trade.enqueue" ? surface.Trade.Fixture(args) : surface.Trade.InspectionSamples(args);
                case "developer.water.prepare":
                    RequireDev(); RequirePlayer(); Publish();
                    var testSlot = SaveUIManager.GetPreview(PlayerStore.Instance.saveSlotId);
                    if (testSlot == null || !(testSlot.customName ?? "").StartsWith("APIbridge-test", StringComparison.Ordinal))
                        throw new InvalidOperationException("fixture_only_in_named_APIbridge_test_save");
                    return surface.Workbench.PrepareWater(args);
                case "machines.catalog": RequirePlayer(); return surface.Workbench.Production.Catalog();
                case "power.inspect": RequirePlayer(); Publish(); return surface.Workbench.Production.Power(args);
                case "machines.controls": RequirePlayer(); Publish(); return surface.Workbench.Manufacturing.Controls(args);
                case "machines.control":
                    RequirePlayer();
                    if ((long?)args["expected_state_version"] != stateVersion) throw new InvalidOperationException("stale_state");
                    return surface.Workbench.Manufacturing.Control(args);
                case "chemistry.recipes": RequirePlayer(); Publish(); return surface.Workbench.Manufacturing.Recipes(args);
                case "chemistry.select_recipe": RequirePlayer(); Publish(); return surface.Workbench.Manufacturing.RecipeSelect(args);
                case "machines.inspect": RequirePlayer(); Publish(); return surface.Workbench.Machine(args);
                case "hoppers.inspect": RequirePlayer(); Publish(); return surface.Workbench.Automation.InspectHopper(args);
                case "hoppers.open": RequirePlayer(); Publish(); return surface.Workbench.Automation.OpenHopper(args);
                case "hoppers.configure": RequirePlayer(); Publish(); return surface.Workbench.Automation.ConfigureHopper(args);
                case "hoppers.link": RequirePlayer(); Publish(); return surface.Workbench.Automation.LinkHopper(args);
                case "hoppers.run": RequirePlayer(); Publish(); return surface.Workbench.Automation.RunHopper(args);
                case "hoppers.close": RequirePlayer(); return surface.Workbench.Automation.CloseHopper();
                case "vending.inspect": RequirePlayer(); Publish(); return surface.Workbench.Automation.InspectVending(args);
                case "vending.open": RequirePlayer(); Publish(); return surface.Workbench.Automation.OpenVending(args);
                case "vending.collect":
                    RequirePlayer(); Publish(); var balances = surface.Retail.VendingBalances();
                    var collected = surface.Workbench.Automation.CollectVending(args);
                    surface.Retail.VendingCollected(balances); return collected;
                case "saves.list": return saves.List();
                case "saves.open": saves.Open(); return new JObject { ["open"] = LoadGameUI.IsOpen };
                case "saves.close": saves.Close(); return new JObject { ["open"] = LoadGameUI.IsOpen };
                case "saves.load":
                    int slot = (int)args["slot_id"];
                    saves.Load(slot);
                    Begin(60, () => {
                        if (saves.DialogOpen) return new JObject { ["status"] = "awaiting_confirmation", ["slot_id"] = slot, ["dialog"] = saves.Dialog() };
                        if (!Ready) return null;
                        return new JObject { ["status"] = PlayerStore.Instance.saveSlotId == slot ? "completed" : "outcome_unknown",
                            ["requested_slot"] = slot, ["actual_slot"] = PlayerStore.Instance.saveSlotId,
                            ["run_id"] = PlayerStore.Instance.runID, ["verified"] = PlayerStore.Instance.saveSlotId == slot };
                    }); return null;
                case "saves.confirm":
                    int expected = saves.ExpectedSlot;
                    saves.Confirm((bool?)args["accept"] == true);
                    if ((bool?)args["accept"] != true) return new JObject { ["cancelled"] = true };
                    Begin(60, () => Ready ? new JObject { ["status"] = PlayerStore.Instance.saveSlotId == expected ? "completed" : "outcome_unknown", ["actual_slot"] = PlayerStore.Instance.saveSlotId } : null);
                    return null;
                case "saves.duplicate": RequireDev(); return saves.Duplicate((int)args["slot_id"], (string)args["name"]);
                case "saves.new_test":
                    RequireDev(); saves.NewTest((string)args["name"]);
                    Begin(60, () => Ready ? saves.VerifyNewTest() : null); return null;
                case "developer.console.catalog": RequireDev(); return tools.ConsoleCatalog();
                case "developer.console.execute": RequireDev(); return tools.Console(args);
                case "developer.f9.open": RequireDev(); RequireReady(); return tools.Open();
                case "developer.f9.catalog": RequireDev(); RequireReady(); return tools.Catalog();
                case "developer.f9.execute":
                    RequireDev(); RequireReady();
                    var before = tools.Execute(args);
                    float started = Time.realtimeSinceStartup;
                    Begin(5, () => Time.realtimeSinceStartup - started < .2f ? null : tools.Verify(before));
                    return null;
                case "developer.ui": RequireDev(); return tools.Ui();
                case "developer.ui.action": RequireDev(); return tools.UiAction(args);
                case "developer.close_windows": RequireDev(); return tools.Close();
                case "speed.get": return speed.Read();
                case "speed.set":
                    RequireDev(); speed.Set(args);
                    float changed = Time.realtimeSinceStartup;
                    Begin(4, () => Time.realtimeSinceStartup - changed < .25f ? null : speed.Read()); return null;
                case "speed.restore":
                    RequireDev(); speed.Restore();
                    float restored = Time.realtimeSinceStartup;
                    Begin(4, () => Time.realtimeSinceStartup - restored < .25f ? null : speed.Read()); return null;
                case "speed.measure":
                    RequireDev(); RequireReady();
                    float seconds = (float?)args["seconds"] ?? 3;
                    if (seconds < 1 || seconds > 15 || float.IsNaN(seconds)) throw new ArgumentException("seconds_1_to_15");
                    float realStart = Time.realtimeSinceStartup, scaledStart = Time.time;
                    Begin(seconds + 5, () => {
                        float elapsed = Time.realtimeSinceStartup - realStart;
                        return elapsed < seconds ? null : new JObject { ["wall_seconds"] = elapsed,
                            ["scaled_seconds"] = Time.time - scaledStart,
                            ["measured_multiplier"] = (Time.time - scaledStart) / elapsed,
                            ["time_scale"] = Time.timeScale, ["scope"] = "Unity_scaled_clock_not_all_game_subsystems" };
                    }); return null;
                case "action.execute":
                    RequirePlayer();
                    if ((long?)args["expected_state_version"] != stateVersion) throw new InvalidOperationException("stale_state");
                    var prior = (JObject)observation.DeepClone();
                    // UI callbacks can transform items. Pure UI navigation/moves retain evidence;
                    // native tooltip comparison and sleep hook still validate subsequent reads.
                    string actionKind = ((string)args["action_id"] ?? "").Split(':')[0];
                    if (actionKind == "machine_button" || actionKind == "item_activate" || actionKind == "item_use" || actionKind == "item_toggle")
                        surface.Workbench.InvalidateAll("native_processing_action_retest");
                    var vendingBefore = surface.Retail.VendingBalances();
                    if (!surface.Execute((string)args["action_id"], (string)args["value"])) throw new InvalidOperationException("action_unavailable");
                    surface.Retail.VendingCollected(vendingBefore);
                    bool domain = surface.HasDomainVerification;
                    Begin(8, () => {
                        if (!Ready) return new JObject { ["status"] = "outcome_unknown", ["reason"] = "scene_or_load_changed" };
                        Publish();
                        var verdict = ActionVerification.Evaluate(prior, observation, surface.Effect);
                        if (verdict != null) { verdict["effect"] = surface.Effect?.DeepClone(); return verdict; }
                        if (!domain) return new JObject { ["status"] = "invoked", ["effect"] = surface.Effect?.DeepClone(),
                            ["last_inspection"] = observation["last_inspection"]?.DeepClone(), ["business_completion_verified"] = false };
                        return null;
                    }); return null;
                case "application.quit":
                    RequireDev();
                    OperationBoundary.Touch(); Invoke("QuitGame", .6f);
                    return new JObject { ["status"] = "accepted", ["reason"] = "normal_quit_requested_verify_process_exit" };
                default: throw new ArgumentException("unknown_operation");
            }
        }
        private void QuitGame() { Application.Quit(); }
        private void RequireDev() { if (!developer()) throw new InvalidOperationException("developer_tools_disabled"); }
        private void RequireReady() { if (!Ready) throw new InvalidOperationException("game_not_ready"); }
        private void RequirePlayer() { RequireReady(); if (PlayerStore.Instance.devMode) throw new InvalidOperationException("disable_native_dev_mode_for_player_operations"); }
        private void Begin(float timeout, Func<JObject> poll) { check = poll; deadline = Time.realtimeSinceStartup + timeout; }
        private JObject Query(JObject args)
        {
            if (!Ready) return new JObject { ["available"] = false, ["reason"] = "game_not_ready" };
            if (PlayerStore.Instance.devMode) return new JObject { ["available"] = false, ["reason"] = "native_dev_mode_exposes_hidden_truth_player_projection_suspended" };
            string resource = (string)args["resource"] ?? "all";
            JToken data;
            switch (resource)
            {
                case "all": data = observation; break;
                case "finance": case "run": case "shop": data = observation["persistence"]?["domains"]?[resource]; break;
                case "containers": data = observation["inventory"]?["containers"]; break;
                case "stored_items": case "stored_containers": data = observation["inventory"]?[resource]; break;
                case "afterhours": case "trade": case "items": case "windows": case "texts": case "actions": case "inventory":
                case "last_inspection": case "displayed_evidence": data = observation[resource]; break;
                default: throw new ArgumentException("unknown_resource");
            }
            int offset = (int?)args["offset"] ?? 0, limit = (int?)args["limit"] ?? 128;
            if (offset < 0 || limit < 1 || limit > 2048) throw new ArgumentException("invalid_pagination");
            var rows = data as JArray;
            return new JObject { ["available"] = data != null && data.Type != JTokenType.Null,
                ["session_id"] = Session, ["state_version"] = stateVersion,
                ["identity_scope"] = observation["identity_scope"]?.DeepClone(),
                ["resource"] = resource, ["total"] = rows?.Count,
                ["data"] = rows == null ? data?.DeepClone() : new JArray(rows.Skip(offset).Take(limit).Select(x => x.DeepClone())),
                ["complete"] = rows == null || offset == 0 && limit >= rows.Count };
        }
        private JObject Capabilities()
        {
            return new JObject { ["mod_id"] = ModEntry.Id, ["version"] = ModEntry.Version,
                ["operations"] = new JArray("capabilities.list", "state.query", "items.detail", "items.targets", "items.use", "items.move", "water.inspect", "water.close", "developer.water.prepare", "machines.inspect", "saves.list", "saves.open", "saves.close", "saves.load", "saves.confirm", "saves.duplicate", "saves.new_test",
                    "developer.console.catalog", "developer.console.execute", "developer.f9.open", "developer.f9.catalog", "developer.f9.execute", "developer.ui", "developer.ui.action", "developer.close_windows",
                    "speed.get", "speed.set", "speed.restore", "speed.measure", "action.execute", "application.quit", "trade.order_deliver",
                    "trade.inspect", "trade.stage", "trade.select", "trade.buy", "trade.sell", "trade.wholesale", "shop.control", "shop.report", "developer.trade.enqueue", "developer.inspection.samples", "inspection.read", "inspection.close",
                    "storage.layout", "storage.open", "storage.accepts", "items.move.preview", "showcase.inspect", "showcase.move", "shop.ledger.start", "shop.ledger", "business.inspect", "knowledge.read", "bridge.stop", "bridge.resume",
                    "network.inspect", "network.select", "network.tab", "network.dial", "network.phone", "network.close", "network.purchase", "developer.network.prepare", "developer.test.checkpoint",
                    "afterhours.inspect", "afterhours.open", "afterhours.confirm_departure", "afterhours.choose_bag", "afterhours.close_map", "afterhours.select", "afterhours.travel", "afterhours.return", "afterhours.confirm_return",
                    "afterhours.commissary.open", "afterhours.commissary.close", "afterhours.commissary.select", "afterhours.commissary.buy", "afterhours.commissary.redeem", "afterhours.scavenge", "developer.afterhours.samples", "developer.tools.prepare", "developer.production.prepare", "developer.automation.prepare", "machines.catalog", "machines.controls", "machines.control", "chemistry.recipes", "chemistry.select_recipe", "power.inspect", "hoppers.inspect", "hoppers.open", "hoppers.configure", "hoppers.link", "hoppers.run", "hoppers.close", "vending.inspect", "vending.open", "vending.collect", "tools.catalog", "tools.read", "tools.genetics", "tools.close", "tools.match_label", "items.activate", "items.toggle", "items.confirmation", "items.confirm", "labels.inspect", "labels.set", "labels.close", "liquid.transfer"),
                ["resources"] = new JArray("all", "finance", "run", "shop", "trade", "afterhours", "items", "containers", "stored_items", "stored_containers", "windows", "texts", "actions", "inventory", "last_inspection", "displayed_evidence"),
                ["reused_modules"] = new JArray("PlayerSurface", "ItemSurface", "WindowSurface", "PanelSurface", "ObservationIndex", "PersistenceSurface", "ActionVerification"),
                ["tool_inspection"] = "native_water_magnifier_strip_chemical_plant_xray_and_enabled_gene_tooltip_after_actual_use", ["vision"] = false };
        }
        private void Finish(string status, JObject result)
        {
            if (active == null) return;
            string id = (string)active["request_id"];
            Write("res-" + id + ".json", new JObject { ["request_id"] = id, ["session_id"] = Session,
                ["operation"] = active["operation"]?.DeepClone(), ["request"] = active.DeepClone(),
                ["status"] = status, ["finished_at_ms"] = Now(), ["data"] = result });
            ModHelper.DeleteModDataFile(ModEntry.Id, "req-" + id + ".json");
            active = null; check = null; nextPublish = 0;
        }
        private static JObject Error(Exception ex)
        {
            var inner = ex.InnerException ?? ex;
            return new JObject { ["error"] = inner.Message, ["error_type"] = inner.GetType().Name };
        }
        private static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
        private static void Write(string name, JObject data) { ModHelper.WriteModDataFileText(ModEntry.Id, name, data.ToString(Formatting.None)); }
    }
}

