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
        private Func<bool> bridgeEnabled, developer, legacyScan;
        private PlayerSurface surface = new PlayerSurface();
        private RunMemory memory;
        private readonly SaveAccess saves = new SaveAccess();
        private readonly NewGameAccess newGame = new NewGameAccess();
        private readonly DeveloperAccess tools = new DeveloperAccess();
        private readonly SpeedAccess speed = new SpeedAccess();
        private JObject observation = new JObject { ["ready"] = false };
        private JObject active;
        private Func<JObject> check;
        private float deadline, nextPoll, nextPublish, nextLegacyPoll, nextCheck;
        private int lastCaptureFrame = -1;
        private long stateVersion;
        private float observeUntil;
        private long projectionObservedAt;
        private string observationJson = "{\"ready\":false}";
        private bool hasObservation;
        private bool loaded, stopped, nativeDevMode, waitingNewGameIdentity;
        private long stopEpoch;
        internal bool Ready { get { return loaded && EmporiumEntry.Instance != null && PlayerStore.HasInstance && StoreUIManager.Instance != null; } }

        internal void Configure(ModLog logger, Func<bool> on, Func<bool> dev, Func<bool> legacy)
        {
            PerformanceMetrics.Reset();
            log = logger; bridgeEnabled = on; developer = dev; legacyScan = legacy;
            NativeExpenseObserver.Available = () => Ready && bridgeEnabled() && !PlayerStore.Instance.devMode && memory != null && memory.Error == null;
            NativeExpenseObserver.Record = expense => {
                try { surface.Trade.RecordNativeExpense(expense); Persist(); }
                catch (Exception ex) { if (memory != null) memory.Block(ex); log.Error("Expense observation preserved: " + ex.Message); }
            };
            SceneManager.activeSceneChanged += SceneChanged;
            Publish();
        }
        public void Loading() { newGame.Invalidate(); loaded = false; waitingNewGameIdentity = false; memory = null; ResetObservation(); }
        public void Loaded() { memory = new RunMemory(); surface = new PlayerSurface(); surface.RestoreMemory(memory); loaded = true; nextPublish = 0; saves.BindLoadedTest(); }
        public void NetworkUnlocked(string id) { if (Ready && !PlayerStore.Instance.devMode) surface.Network.Unlocked(id); }
        // OnNewGameStarted precedes assignment of runID/saveSlotId in REV13.
        // Wait for the assigned native identity before creating any per-run data.
        public void NewGame(string scenario) { Loading(); waitingNewGameIdentity = true; }
        public void NightlyBefore() { if (Ready && !PlayerStore.Instance.devMode) { surface.Retail.NightBefore(); Persist(); } }
        public void NightlyAfter() { if (Ready && !PlayerStore.Instance.devMode) { surface.Retail.NightAfter(); Persist(); } }
        public void SleepBefore() { if (Ready && !PlayerStore.Instance.devMode) { surface.Workbench.InvalidateAll("native_sleep_processing_or_decay_retest"); surface.Retail.SleepBefore(); Persist(); } }
        public void SleepAfter() { if (Ready && !PlayerStore.Instance.devMode) { surface.Retail.SleepAfter(); Persist(); } }
        private void Persist()
        {
            if (memory == null || memory.Error != null) return;
            try { memory.Flush(surface); }
            catch (Exception ex) { memory.Block(ex); log.Error("Run memory preserved: " + ex.Message); }
        }
        private void SceneChanged(Scene from, Scene to) { loaded = false; memory = null; ResetObservation(); }
        private void ResetObservation()
        {
            surface = new PlayerSurface(); if (memory != null) surface.RestoreMemory(memory); hasObservation = false; lastCaptureFrame = -1;
            observation = new JObject { ["ready"] = false }; observationJson = observation.ToString(Formatting.None); projectionObservedAt = 0; stateVersion++;
        }
        internal void Shutdown()
        {
            NativeExpenseObserver.Available = null; NativeExpenseObserver.Record = null;
            if (active != null) Finish("outcome_unknown", new JObject { ["reason"] = "mod_stopped_after_dispatch_do_not_replay" });
            speed.Restore();
            SceneManager.activeSceneChanged -= SceneChanged;
            Write("state.json", new JObject { ["online"] = false, ["session_id"] = Session });
        }
        private void Update()
        {
            PerformanceMetrics.Frame();
            if (waitingNewGameIdentity && PlayerStore.HasInstance &&
                PlayerStore.Instance.saveSlotId >= 0 && !String.IsNullOrWhiteSpace(PlayerStore.Instance.runID) &&
                EmporiumEntry.Instance != null && StoreUIManager.Instance != null)
            { waitingNewGameIdentity = false; Loaded(); }
            if (!KeyBindHelper.SuppressHotkeys && Input.GetKeyDown(KeyCode.F11))
            {
                stopped = true;
                stopEpoch++;
                if (active != null) Finish("outcome_unknown", new JObject { ["reason"] = "player_stopped_pending_operation" });
                speed.Restore();
            }
            if (!KeyBindHelper.SuppressHotkeys && Input.GetKeyDown(KeyCode.F10)) stopped = false;
            if (active != null && check != null && Time.realtimeSinceStartup >= nextCheck)
            {
                try
                {
                    nextCheck = Time.realtimeSinceStartup + .1f;
                    using var checkTiming = PerformanceMetrics.Measure("verification_check");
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
                try
                {
                    ReadObserverLease();
                    PublishState(bridgeEnabled() && !stopped && (active != null || Time.realtimeSinceStartup < observeUntil), "capture_periodic");
                } catch (Exception ex) { log.Error("State publish: " + ex.Message); }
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
                if (!legacyScan() || Time.realtimeSinceStartup < nextLegacyPoll) return;
                nextLegacyPoll = Time.realtimeSinceStartup + 10f;
                using var legacyTiming = PerformanceMetrics.Measure("legacy_scan");
                foreach (string name in ModHelper.ListModDataFiles(ModEntry.Id).Where(n => RequestName.IsMatch(n)).Take(32))
                { Process(name); if (active != null) break; }
            }
            catch (Exception ex) { log.Error("Request poll: " + ex.Message); }
        }

        private void ReadObserverLease()
        {
            if (!bridgeEnabled() || stopped) return;
            try
            {
                if (!ModHelper.ModDataFileExists(ModEntry.Id, "observer.json")) return;
                var lease = JObject.Parse(ModHelper.ReadModDataFileText(ModEntry.Id, "observer.json"));
                long expires = (long?)lease["expires_at_ms"] ?? 0;
                long now = Now();
                if ((string)lease["session_id"] == Session && expires >= now && expires <= now + 5000)
                    observeUntil = Time.realtimeSinceStartup + Math.Min(3f, (expires - now) / 1000f);
            }
            catch { /* A malformed/partial lease cannot stop the heartbeat or authorize observation. */ }
        }

        public void Publish() { PublishState(bridgeEnabled(), "capture_explicit"); }
        private void PublishForAction() { PublishState(bridgeEnabled(), "capture_action"); }
        private void PublishState(bool capture, string reason)
        {
            using var timing = PerformanceMetrics.Measure("publish");
            if (Ready)
            {
                bool currentDevMode = PlayerStore.Instance.devMode;
                if (nativeDevMode != currentDevMode) { Persist(); nativeDevMode = currentDevMode; ResetObservation(); }
                if (capture && lastCaptureFrame != Time.frameCount) try
                {
                    using var captureTiming = PerformanceMetrics.Measure(reason);
                    JObject current;
                    using (PerformanceMetrics.Measure("capture_exclusions")) tools.RefreshExclusions();
                    current = nativeDevMode ? new JObject { ["ready"] = false,
                        ["reason"] = "native_dev_mode_exposes_hidden_truth_player_projection_suspended" } : surface.Capture();
                    using (PerformanceMetrics.Measure("observation_compare"))
                        if (!hasObservation || !ObservationComparison.Equal(current, observation)) stateVersion++;
                    hasObservation = true;
                    lastCaptureFrame = Time.frameCount;
                    nextPublish = Time.realtimeSinceStartup + .5f;
                    observation = current;
                    using (PerformanceMetrics.Measure("projection_serialize")) observationJson = observation.ToString(Formatting.None);
                    projectionObservedAt = Now();
                }
                catch (Exception ex)
                {
                    ResetObservation(); observation["error"] = ex.Message; observationJson = observation.ToString(Formatting.None);
                }
            }
            var state = new JObject {
                ["online"] = true, ["mod_id"] = ModEntry.Id, ["mod_version"] = ModEntry.Version,
                ["protocol"] = 1, ["session_id"] = Session, ["state_version"] = stateVersion,
                ["observed_at_ms"] = Now(), ["projection_observed_at_ms"] = projectionObservedAt,
                ["observation_mode"] = "on_demand", ["projection_live"] = capture && Ready, ["light_state_query"] = true,
                ["bridge_enabled"] = bridgeEnabled(), ["legacy_request_scan"] = legacyScan(), ["scene"] = SceneManager.GetActiveScene().name,
                ["game_version"] = PlayerStore.VERSION, ["ready"] = Ready,
                ["stopped"] = stopped, ["developer_enabled"] = developer(),
                ["stop_epoch"] = stopEpoch,
                ["native_dev_mode"] = Ready && PlayerStore.Instance.devMode,
                ["run_memory"] = memory?.Inspect(),
                ["load_menu_open"] = LoadGameUI.IsOpen, ["load_dialog"] = saves.Dialog(), ["speed"] = speed.Read()
            };
            state["approved_sale_v1"] = true;
            if (Ready)
            {
                state["slot_id"] = PlayerStore.Instance.saveSlotId; state["run_id"] = PlayerStore.Instance.runID;
                state["approved_sale_test_name"] = saves.BoundTestName;
            }
            // Reuse the serialized projection for idle heartbeats; its timestamp stays explicit.
            string payload;
            using (PerformanceMetrics.Measure("state_envelope"))
            {
                string header = state.ToString(Formatting.None);
                payload = header.Substring(0, header.Length - 1) + ",\"state\":" + observationJson + "}";
            }
            PerformanceMetrics.StateCharacters += payload.Length;
            using (PerformanceMetrics.Measure("state_file_write")) ModHelper.WriteModDataFileText(ModEntry.Id, "state.json", payload);
        }

        private void Process(string name)
        {
            JObject request;
            try
            {
                using var timing = PerformanceMetrics.Measure("request_read_parse");
                request = JObject.Parse(ModHelper.ReadModDataFileText(ModEntry.Id, name));
            }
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
            if (stopped && op != "state.query" && op != "capabilities.list" && op != "bridge.stop" && op != "bridge.resume" &&
                op != "performance.inspect" && op != "performance.reset")
            { Finish("rejected", new JObject { ["reason"] = "player_stopped_press_F10_to_resume" }); return; }
            if (!PassiveRequest(request)) observeUntil = Time.realtimeSinceStartup + 3f;
            // Durable dispatch intent is written before touching game state.
            using (PerformanceMetrics.Measure("dispatch_file"))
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
                case "performance.inspect": return PerformanceMetrics.Read();
                case "performance.reset": PerformanceMetrics.Reset(); return new JObject { ["reset"] = true };
                case "bridge.stop": OperationBoundary.Touch(); stopped = true; stopEpoch++; speed.Restore(); Publish(); return new JObject { ["stopped"] = true, ["stop_epoch"] = stopEpoch };
                case "bridge.resume": OperationBoundary.Touch(); stopped = false; Publish(); return new JObject { ["stopped"] = false, ["task_auto_resume"] = false };
                case "state.query":
                    if (LightCapture(args)) return QueryLight(args);
                    Publish(); return Query(args);
                case "persistence.inspect": RequireReady(); return memory == null ? new JObject { ["available"] = false } : memory.Inspect();
                case "persistence.fork":
                    RequireDev(); RequireReady();
                    if (PlayerStore.Instance.devMode) throw new InvalidOperationException("disable_native_dev_mode_for_player_operations");
                    if (new[] { 209, 210, 283, 285 }.Contains(PlayerStore.Instance.saveSlotId))
                        throw new InvalidOperationException("protected_slot_cannot_fork");
                    saves.EnsureNamedTest();
                    if (memory == null) throw new InvalidOperationException("run_memory_not_loaded");
                    memory = memory.Fork(args, candidate => { var validation = new PlayerSurface(); validation.RestoreMemory(candidate); });
                    ResetObservation(); Publish(); return memory.Inspect();
                case "items.identities": RequirePlayer(); Publish(); return surface.Identities(args);
                case "business.inspect": RequirePlayer(); Publish(); return BusinessAccess.Capture();
                case "documents.inspect":
                    RequirePlayer(); Publish();
                    var documents = DocumentAccess.Capture(); documents["state_version"] = stateVersion; return documents;
                case "documents.control":
                    RequirePlayer(); PublishForAction();
                    if ((long?)args["expected_state_version"] != stateVersion) throw new InvalidOperationException("stale_state");
                    return DocumentAccess.Control(args);
                case "marketplace.inspect": RequirePlayer(); return surface.Marketplace.Inspect();
                case "marketplace.open": RequirePlayer(); return surface.Marketplace.Open();
                case "marketplace.close": RequirePlayer(); return surface.Marketplace.Close();
                case "marketplace.quote": RequirePlayer(); Publish(); return surface.Marketplace.Quote(args);
                case "marketplace.cancel": RequirePlayer(); return surface.Marketplace.Cancel(args);
                case "marketplace.deliver":
                    RequirePlayer(); Publish();
                    var marketplaceSale = surface.Marketplace.Deliver(args);
                    surface.Trade.RecordNativeExpense(marketplaceSale);
                    return marketplaceSale;
                case "developer.marketplace.prepare":
                    RequireDev(); RequirePlayer(); saves.EnsureNamedTest(); return surface.Marketplace.Prepare(args);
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
                case "developer.test.checkpoint": RequireDev(); RequirePlayer(); memory.Flush(surface); return saves.CheckpointTest();
                case "developer.power.blackout":
                    RequireDev(); RequirePlayer();
                    if (PlayerStore.Instance.saveSlotId == 283) throw new InvalidOperationException("blackout_fixture_requires_independent_test_not_283");
                    saves.EnsureNamedTest(); return tools.BlackoutFixture(args);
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
                case "storage.organize.preview":
                case "storage.organize.apply":
                    RequirePlayer(); PublishForAction();
                    if (!hasObservation || lastCaptureFrame != Time.frameCount) throw new InvalidOperationException("fresh_full_observation_required");
                    return op == "storage.organize.preview"
                        ? surface.Layout.Organizer.Preview(args, surface.Workbench, stateVersion, stopEpoch)
                        : surface.Layout.Organizer.Apply(args, surface.Workbench, stateVersion, stopEpoch);
                case "storage.open": RequirePlayer(); Publish(); return surface.Layout.Open(args);
                case "storage.accepts": RequirePlayer(); Publish(); return surface.Layout.Accepts(args);
                case "showcase.inspect": RequirePlayer(); Publish(); return surface.Retail.Inspect();
                case "showcase.move": RequirePlayer(); Publish(); return surface.Retail.Move(args, surface.Workbench);
                case "shop.ledger.start": RequirePlayer(); Publish(); return surface.Retail.StartLedger();
                case "shop.ledger": RequirePlayer(); Publish(); return surface.Retail.Ledger();
                case "water.fill":
                case "water.drain":
                    RequirePlayer(); PublishForAction();
                    if (!hasObservation || args["expected_state_version"]?.Type != JTokenType.Integer ||
                        (long)args["expected_state_version"] != stateVersion) throw new InvalidOperationException("stale_state");
                    return surface.Workbench.Plumbing.Use(args, op == "water.fill");
                case "water.inspect": RequirePlayer(); Publish(); return surface.Workbench.InspectWater(args);
                case "water.close": RequirePlayer(); return surface.Workbench.CloseWater();
                case "inspection.read": RequirePlayer(); Publish(); return surface.Workbench.Inspection.Read(args);
                case "inspection.close": RequirePlayer(); return surface.Workbench.Inspection.Close();
                case "trade.inspect": RequirePlayer(); Publish(); return surface.Trade.Capture();
                case "trade.appraisal.inspect": RequirePlayer(); Publish(); return surface.Trade.AppraisalInspect();
                case "trade.appraisal.quote": RequirePlayer(); Publish(); return surface.Trade.AppraisalQuote(args);
                case "trade.appraisal.submit": RequirePlayer(); Publish(); Begin(5, surface.Trade.AppraisalSubmit(args)); return null;
                case "trade.appraisal.cancel": RequirePlayer(); Publish(); return surface.Trade.AppraisalCancel(args);
                case "trade.barter.inspect": RequirePlayer(); Publish(); return surface.Trade.BarterInspect();
                case "trade.barter.quote": RequirePlayer(); Publish(); return surface.Trade.BarterQuote(args);
                case "trade.barter.submit": RequirePlayer(); Publish(); return surface.Trade.BarterSubmit(args);
                case "trade.barter.cancel": RequirePlayer(); Publish(); return surface.Trade.BarterCancel(args);
                case "trade.barter.select": RequirePlayer(); Publish(); return surface.Trade.BarterSelect(args);
                case "trade.stage": RequirePlayer(); Publish(); return surface.Trade.Stage(args);
                case "trade.select": RequirePlayer(); Publish(); return surface.Trade.Select(args);
                case "trade.buy": RequirePlayer(); Publish(); return surface.Trade.Settle(args, "buy");
                case "trade.sell": RequirePlayer(); Publish(); return surface.Trade.Settle(args, "sell");
                case "trade.sell.approved":
                    RequirePlayer(); PublishForAction();
                    if (!hasObservation || lastCaptureFrame != Time.frameCount || LoadGameUI.IsOpen || saves.DialogOpen ||
                        memory == null || args.Count != 5 || !(args["guard"] is JObject guard) ||
                        args["item_id"]?.Type != JTokenType.String || args["customer_id"]?.Type != JTokenType.String ||
                        args["item_token"]?.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)args["item_token"]) ||
                        args["expected_price"]?.Type != JTokenType.Integer)
                        throw new InvalidOperationException("approved_sale_requires_complete_fresh_observation_and_token");
                    var saleTrade = observation["trade"] as JObject;
                    var saleReady = saleTrade?["readiness"] as JObject;
                    if ((bool?)saleTrade?["arrived"] != true || (bool?)saleTrade?["dialogue_active"] != false ||
                        (bool?)saleReady?["counter_goods_complete"] != true || (bool?)saleReady?["dialogue_flow_pending"] != false)
                        throw new InvalidOperationException("approved_sale_native_negotiation_not_ready");
                    var saleStore = PlayerStore.Instance;
                    int saleSlot = saleStore.saveSlotId;
                    string saleName = saves.BoundTestName;
                    if (saleName == null || SaveUIManager.GetPreview(saleSlot)?.customName != saleName)
                        throw new InvalidOperationException("approved_sale_test_name_changed");
                    return surface.Trade.Settle(args, "sell", (row, cash, price) => ApprovedSaleGuard.Verify(guard,
                        new JObject { ["slot_id"] = saleSlot, ["run_id"] = saleStore.runID, ["stop_epoch"] = stopEpoch,
                            ["lineage"] = memory.Data?["lineage"]?.DeepClone(), ["identity_scope"] = observation["identity_scope"]?.DeepClone(),
                            ["test_name"] = saleName, ["day"] = StoreStation.Instance.dayCounter,
                            ["cash"] = cash, ["rent"] = saleStore.isPayingMortgage ? saleStore.mortgageWeeklyPayment :
                                saleStore.IsPropertyPaid ? 0 : saleStore.GetRentValue(),
                            ["label"] = row["label"].DeepClone(), ["count"] = row["count"].DeepClone() }, Now(), price));
                case "trade.wholesale": RequirePlayer(); Publish(); return surface.Trade.Settle(args, "wholesale");
                case "trade.order_deliver": RequirePlayer(); Publish(); return surface.Trade.DeliverOrder(args);
                case "shop.control": RequirePlayer(); Publish(); return surface.Trade.Control(args);
                case "shop.report": RequirePlayer(); Publish(); return surface.Trade.Report();
                case "shop.recover_open_ui": RequirePlayer(); Publish(); Begin(8, surface.RecoverOpenUI()); return null;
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
                    RequirePlayer(); PublishForAction();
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
                case "saves.inspect": return saves.Inspect();
                case "saves.open": saves.Open(); return new JObject { ["open"] = LoadGameUI.IsOpen };
                case "saves.close": saves.Close(); return new JObject { ["open"] = LoadGameUI.IsOpen };
                case "saves.load":
                    int slot = (int)args["slot_id"];
                    saves.Load(slot);
                    Begin(60, () => saves.PollLoad(Ready)); return null;
                case "saves.confirm":
                    if (args["accept"]?.Type != JTokenType.Boolean) throw new ArgumentException("accept_boolean_required");
                    saves.Confirm((bool?)args["accept"] == true);
                    if ((bool?)args["accept"] != true) return new JObject { ["cancelled"] = true };
                    Begin(60, () => saves.PollLoad(Ready));
                    return null;
                case "saves.duplicate": RequireDev(); return saves.Duplicate((int)args["slot_id"], (string)args["name"]);
                case "saves.new_options":
                    if (args.Count != 0) throw new ArgumentException("new_options_takes_no_arguments");
                    return newGame.Options(stopEpoch);
                case "saves.new_test":
                    RequireDev();
                    if (args.Count == 1 && args["name"]?.Type == JTokenType.String)
                    {
                        saves.NewTest((string)args["name"]);
                        Begin(60, () => Ready ? saves.VerifyNewTest() : null); return null;
                    }
                    var selection = newGame.Validate(args, stopEpoch);
                    saves.NewTest((string)args["name"], () => newGame.Start(selection));
                    Begin(60, () => Ready ? saves.VerifyNewTest(selection, NewGameAccess.ActualSelection) : null); return null;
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
                    RequirePlayer(); PublishForAction();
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
                        PublishForAction();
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
        private void RequirePlayer() { RequireReady(); if (PlayerStore.Instance.devMode) throw new InvalidOperationException("disable_native_dev_mode_for_player_operations"); memory?.RequireValid(); }
        private void Begin(float timeout, Func<JObject> poll) { nextCheck = 0; check = poll; deadline = Time.realtimeSinceStartup + timeout; }
        private static bool LightCapture(JObject args)
        { return args?["capture"]?.Type == JTokenType.String && (string)args["capture"] == "light"; }

        private static bool PassiveRequest(JObject request)
        {
            string op = (string)request["operation"];
            return op == "performance.inspect" || op == "performance.reset" || op == "saves.new_options" ||
                (op == "state.query" && LightCapture(request["args"] as JObject));
        }

        private JObject QueryLight(JObject args)
        {
            using var timing = PerformanceMetrics.Measure("light_query");
            string resource = (string)args["resource"];
            if (resource != "finance" && resource != "run" && resource != "shop")
                throw new ArgumentException("unsupported_light_resource");
            ValidatePagination(args);
            bool devMode = Ready && PlayerStore.Instance.devMode;
            var result = new JObject { ["available"] = Ready && !devMode, ["capture"] = "light",
                ["resource"] = resource, ["session_id"] = Session, ["sampled_at_ms"] = Now(),
                ["state_version"] = JValue.CreateNull(), ["usable_action_version"] = false, ["complete"] = false };
            if (!Ready || devMode)
            {
                result["reason"] = devMode ? "native_dev_mode_exposes_hidden_truth_player_projection_suspended" : "game_not_ready";
                return result;
            }
            var store = PlayerStore.Instance;
            result["run_id"] = store.runID; result["slot_id"] = store.saveSlotId;
            result["data"] = PersistenceSurface.CaptureDomain(resource, store, StoreStation.Instance);
            result["complete"] = true;
            return result;
        }

        private static (int offset, int limit) ValidatePagination(JObject args)
        {
            int offset = (int?)args["offset"] ?? 0, limit = (int?)args["limit"] ?? 128;
            if (offset < 0 || limit < 1 || limit > 2048) throw new ArgumentException("invalid_pagination");
            return (offset, limit);
        }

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
            var (offset, limit) = ValidatePagination(args);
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
                ["light_state_query"] = true, ["light_state_resources"] = new JArray("finance", "run", "shop"),
                ["operations"] = new JArray("performance.inspect", "performance.reset", "developer.power.blackout", "persistence.inspect", "persistence.fork", "items.identities", "capabilities.list", "state.query", "items.detail", "items.targets", "items.use", "items.move", "water.inspect", "water.close", "water.fill", "water.drain", "developer.water.prepare", "machines.inspect", "saves.list", "saves.inspect", "saves.open", "saves.close", "saves.load", "saves.confirm", "saves.duplicate", "saves.new_test", "saves.new_options",
                    "developer.console.catalog", "developer.console.execute", "developer.f9.open", "developer.f9.catalog", "developer.f9.execute", "developer.ui", "developer.ui.action", "developer.close_windows",
                    "speed.get", "speed.set", "speed.restore", "speed.measure", "action.execute", "application.quit", "trade.order_deliver",
                    "trade.inspect", "trade.appraisal.inspect", "trade.appraisal.quote", "trade.appraisal.submit", "trade.appraisal.cancel", "trade.barter.inspect", "trade.barter.quote", "trade.barter.submit", "trade.barter.cancel", "trade.barter.select", "trade.stage", "trade.select", "trade.buy", "trade.sell", "trade.sell.approved", "trade.wholesale", "shop.control", "shop.report", "developer.trade.enqueue", "developer.inspection.samples", "inspection.read", "inspection.close",
                    "storage.layout", "storage.open", "storage.accepts", "storage.organize.preview", "storage.organize.apply", "items.move.preview", "showcase.inspect", "showcase.move", "shop.ledger.start", "shop.ledger", "shop.recover_open_ui", "business.inspect", "documents.inspect", "documents.control", "knowledge.read", "bridge.stop", "bridge.resume",
                    "network.inspect", "network.select", "network.tab", "network.dial", "network.phone", "network.close", "network.purchase", "developer.network.prepare", "developer.test.checkpoint",
                    "marketplace.inspect", "marketplace.open", "marketplace.close", "marketplace.quote", "marketplace.cancel", "marketplace.deliver", "developer.marketplace.prepare",
                    "afterhours.inspect", "afterhours.open", "afterhours.confirm_departure", "afterhours.choose_bag", "afterhours.close_map", "afterhours.select", "afterhours.travel", "afterhours.return", "afterhours.confirm_return",
                    "afterhours.commissary.open", "afterhours.commissary.close", "afterhours.commissary.select", "afterhours.commissary.buy", "afterhours.commissary.redeem", "afterhours.scavenge", "developer.afterhours.samples", "developer.tools.prepare", "developer.production.prepare", "developer.automation.prepare", "machines.catalog", "machines.controls", "machines.control", "chemistry.recipes", "chemistry.select_recipe", "power.inspect", "hoppers.inspect", "hoppers.open", "hoppers.configure", "hoppers.link", "hoppers.run", "hoppers.close", "vending.inspect", "vending.open", "vending.collect", "tools.catalog", "tools.read", "tools.genetics", "tools.close", "tools.match_label", "items.activate", "items.toggle", "items.confirmation", "items.confirm", "labels.inspect", "labels.set", "labels.close", "liquid.transfer"),
                ["resources"] = new JArray("all", "finance", "run", "shop", "trade", "afterhours", "items", "containers", "stored_items", "stored_containers", "windows", "texts", "actions", "inventory", "last_inspection", "displayed_evidence"),
                ["reused_modules"] = new JArray("PlayerSurface", "ItemSurface", "WindowSurface", "PanelSurface", "ObservationIndex", "PersistenceSurface", "ActionVerification"),
                ["run_persistence_operations"] = new JArray("persistence.inspect", "persistence.fork", "items.identities"),
                ["tool_inspection"] = "native_water_magnifier_strip_chemical_plant_xray_and_enabled_gene_tooltip_after_actual_use", ["vision"] = false };
        }
        private void Finish(string status, JObject result)
        {
            if (active == null) return;
            string id = (string)active["request_id"];
            bool passive = PassiveRequest(active);
            // These requests cannot change game/ledger state. Do not export run memory just to answer a read.
            if (!passive && Ready && !PlayerStore.Instance.devMode && memory != null && memory.Error == null)
            {
                try
                {
                    var marker = (status == "completed" || status == "invoked" || status == "accepted") && OperationBoundary.Invoked ? new JObject {
                        ["request_id"] = id, ["session_id"] = Session, ["operation"] = (string)active["operation"],
                        ["status"] = status } : null;
                    using (PerformanceMetrics.Measure("request_memory_flush")) memory.Flush(surface, marker);
                }
                catch (Exception ex)
                {
                    memory.Block(ex); status = "outcome_unknown";
                    result = new JObject { ["reason"] = "run_memory_write_failed_after_possible_effect_no_replay", ["error"] = ex.Message,
                        ["original_result"] = result };
                }
            }
            using (PerformanceMetrics.Measure("receipt_file")) Write("res-" + id + ".json", new JObject { ["request_id"] = id, ["session_id"] = Session,
                ["operation"] = active["operation"]?.DeepClone(), ["request"] = active.DeepClone(),
                ["status"] = status, ["finished_at_ms"] = Now(), ["data"] = result });
            ModHelper.DeleteModDataFile(ModEntry.Id, "req-" + id + ".json");
            active = null; check = null;
            if (!passive) nextPublish = 0;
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

