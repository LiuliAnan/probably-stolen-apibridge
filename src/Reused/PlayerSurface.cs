using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace APIbridge
{
    // White list of player-facing surfaces. No serialization of game object graphs or hidden item tags.
    internal sealed class PlayerSurface
    {
        private sealed class Target
        {
            public Component Owner;
            public Func<string, bool> Invoke;
        }
        private readonly Dictionary<string, Target> targets = new Dictionary<string, Target>();
        private readonly List<RaycastResult> hits = new List<RaycastResult>();
        private JObject lastInspection;
        private JObject lastEffect;
        private Func<JObject> observeEffect;
        internal bool HasDomainVerification { get; private set; }
        private readonly WindowSurface windows = new WindowSurface();
        private readonly ItemSurface inventorySurface = new ItemSurface();
        private WorkbenchAccess workbench;
        internal WorkbenchAccess Workbench { get { return workbench ?? (workbench = new WorkbenchAccess(inventorySurface, Reachable)); } }
        private TradeAccess trade;
        internal TradeAccess Trade { get { return trade ?? (trade = new TradeAccess(inventorySurface, Workbench)); } }
        private LayoutAccess layout;
        internal LayoutAccess Layout { get { return layout ?? (layout = new LayoutAccess(inventorySurface)); } }
        private RetailAccess retail;
        internal RetailAccess Retail { get { return retail ?? (retail = new RetailAccess(inventorySurface, Trade)); } }
        internal void RestoreMemory(RunMemory memory)
        {
            if (memory.Error != null) return;
            try
            {
                Workbench.Knowledge.Restore((JArray)memory.Data["knowledge"]);
                Trade.Restore((JArray)memory.Data["transactions"]);
                Retail.Restore(memory.Data["ledger"] as JObject);
            }
            catch (Exception ex) { memory.Block(ex); }
        }
        internal void ExportMemory(JObject data)
        {
            if (workbench != null) data["knowledge"] = Workbench.Knowledge.Export();
            if (trade != null) data["transactions"] = Trade.Export();
            if (retail != null) data["ledger"] = Retail.Export();
        }
        internal JObject Identities(JObject args) { return inventorySurface.Identities(args); }
        internal Func<JObject> RecoverOpenUI() { return ShopPresentationAccess.Recover(inventorySurface); }
        private NetworkAccess network;
        internal NetworkAccess Network { get { return network ?? (network = new NetworkAccess(inventorySurface)); } }
        private MarketplaceAccess marketplace;
        internal MarketplaceAccess Marketplace { get { return marketplace ?? (marketplace = new MarketplaceAccess(inventorySurface)); } }
        private AfterhoursAccess afterhours;
        internal AfterhoursAccess Afterhours { get { return afterhours ?? (afterhours = new AfterhoursAccess(inventorySurface, Reachable)); } }
        internal JObject Effect { get { return lastEffect ?? windows.Effect; } }
        internal JObject Inspect(string id, string token)
        {
            lastInspection = inventorySurface.Inspect(id, token);
            var result = (JObject)lastInspection.DeepClone();
            var item = inventorySurface.Resolve(id, token);
            result["water_measurement"] = Workbench.Measurement(item);
            result["water_appearance"] = WaterAppearance.Read(item, (string)result["text"]);
            result["water_memory"] = Workbench.WaterMemory.Read(item);
            result["magnifier"] = Workbench.Inspection.Read(item);
            result["appearance"] = Workbench.Knowledge.Appearance(item);
            result["knowledge"] = Workbench.Knowledge.Read(new JObject { ["item_id"] = id });
            return result;
        }

        internal JObject Capture()
        {
            using var timing = PerformanceMetrics.Measure("capture");
            using var capture = new UiCapture();
            var uiTiming = PerformanceMetrics.Measure("surface_ui");
            targets.Clear();
            var texts = new JArray(); var actions = new JArray(); var items = new JArray();
            var store = PlayerStore.Instance;
            foreach (var text in capture.Texts)
            {
                if (!Visible(text) || text.color.a < 0.02f) continue;
                string rendered = Rendered(text);
                if (rendered.Length == 0) continue;
                texts.Add(new JObject { ["id"] = "text:" + text.GetInstanceID(), ["text"] = rendered });
            }
            bool blocked = Interactable.isPaused || store.cinematicMode || store.lockAllFlag > 0;
            // Native modal/tutorial buttons stay usable while world input is paused/locked.
            {
                foreach (var button in capture.Discovery.Buttons)
                {
                    if (!Visible(button) || !button.IsInteractable() || !Reachable(button)) continue;
                    var choice = button.GetComponentInParent<DialogChoiceBubble>();
                    if (choice != null && !choice.IsInteractable()) continue;
                    Add(actions, "button", button, Label(button), "click", _ => {
                        if (!button.IsInteractable() || !Reachable(button)) return false;
                        button.onClick.Invoke(); return true;
                    });
                }
                foreach (var input in capture.Discovery.TmpInputs)
                {
                    if (!Visible(input) || !input.IsInteractable() || input.readOnly || !Reachable(input)) continue;
                    Add(actions, "input", input, Label(input), "text", value => {
                        if (value == null || value.Length > 256 || !input.IsInteractable() || !Reachable(input)) return false;
                        input.text = value; input.onEndEdit.Invoke(input.text); return true;
                    });
                }
                foreach (var input in capture.Discovery.LegacyInputs)
                {
                    if (!Visible(input) || !input.IsInteractable() || input.readOnly || !Reachable(input)) continue;
                    Add(actions, "legacy_input", input, Label(input), "text", value => {
                        if (value == null || value.Length > 256 || !input.IsInteractable() || !Reachable(input)) return false;
                        input.text = value; input.onEndEdit.Invoke(input.text); return true;
                    });
                }
                foreach (var slider in capture.Discovery.Sliders)
                {
                    if (!Visible(slider) || !slider.IsInteractable() || !Reachable(slider)) continue;
                    string range = String.Format(CultureInfo.InvariantCulture, " [数值 {0}，范围 {1}..{2}]", slider.value, slider.minValue, slider.maxValue);
                    Add(actions, "slider", slider, Label(slider) + range, "text", value => {
                        float number;
                        if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) ||
                            float.IsNaN(number) || float.IsInfinity(number) || number < slider.minValue || number > slider.maxValue ||
                            !slider.IsInteractable() || !Reachable(slider)) return false;
                        slider.value = number; return true;
                    });
                }
                foreach (var toggle in capture.Discovery.Toggles)
                {
                    if (!Visible(toggle) || !toggle.IsInteractable() || !Reachable(toggle)) continue;
                    Add(actions, "toggle", toggle, Label(toggle) + (toggle.isOn ? " [已勾选]" : " [未勾选]"), "click", _ => {
                        if (!toggle.IsInteractable() || !Reachable(toggle)) return false;
                        toggle.isOn = !toggle.isOn; return true;
                    });
                }
                foreach (var node in capture.Nodes)
                {
                    // Decorative Pixel nodes have no callable action; do not raycast every sprite/text child.
                    bool actionable = (node.element is GameItemElement gi && gi.handler == node) ||
                        node.element is MachineryButton || node.element is MachineryTabs ||
                        (node.element is RichTextElement && node.eventHandler != null &&
                         node.eventHandler.mouseClickFunc != null && node.eventHandler.mouseClickFunc.Count > 0);
                    if (!actionable || !Visible(node) || !Reachable(node)) continue;
                    var machineButton = node.element as MachineryButton;
                    if (machineButton != null && !machineButton.isDisabled && !machineButton.isHidden && !machineButton.requiresHold)
                        Add(actions, "machine_button", node, machineButton.text + " " + machineButton.description, "click", _ => {
                            if (!Reachable(node) || machineButton.isDisabled || machineButton.isHidden || machineButton.requiresHold) return false;
                            machineButton.Hover(); machineButton.Press(); return machineButton.Select();
                        });
                    var machineTabs = node.element as MachineryTabs;
                    if (machineTabs != null)
                        for (int tabIndex = 0; tabIndex < machineTabs.count; tabIndex++)
                        {
                            int selectedTab = tabIndex;
                            Add(actions, "machine_tab_" + tabIndex, node, "切换页：" + machineTabs.GetCaption(tabIndex), "click", _ => {
                                if (!Reachable(node) || selectedTab >= machineTabs.count) return false;
                                machineTabs.Select(selectedTab, true); return true;
                            });
                        }
                    // Pixel UI is not Unity Button UI. Invoke its own pointer callback with a real hit position.
                    if (node.element is RichTextElement && node.eventHandler != null &&
                        node.eventHandler.mouseClickFunc != null && node.eventHandler.mouseClickFunc.Count > 0)
                        Add(actions, "pixel_button", node, Label(node), "click", _ => {
                            if (!Reachable(node) || EventSystem.current == null) return false;
                            node.OnPointerClick(new PointerEventData(EventSystem.current) {
                                position = ScreenPoint(node), button = PointerEventData.InputButton.Left, clickCount = 1
                            });
                            return true;
                        });
                    if (!(node.element is GameItemElement item) || item.handler != node || item.IsDestroyed()) continue;
                    if (item.parentInventory is GameSlotInventory hidden && hidden.isHidden) continue;
                    if (blocked || store.lockAllInventoryFlag > 0) continue;
                    if (item.HasTooltip())
                        Add(actions, "item_inspect", node, "查看此可见物品的原版提示", "click", _ => {
                            if (item.IsDestroyed() || !item.HasTooltip() || !Reachable(node)) return false;
                            var inspection = new JObject { ["item_handle"] = "item:" + node.GetInstanceID(),
                                ["source"] = "原版普通悬停提示（查询时）", ["text"] = item.GetTooltip().nakedText,
                                ["read_at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
                            inventorySurface.BindInspection(inspection, item); lastInspection = inspection;
                            return true;
                        });
                    bool itemBlocked = store.lockAllInventoryFlag > 0 || ItemPinHelper.BlocksClicks ||
                        (ItemSelectHandler.current != null && ItemSelectHandler.current.IsEquipped) ||
                        (ItemMouseDragHandler.current != null && ItemMouseDragHandler.current.IsDraggingItem);
                    if (!itemBlocked && !GeneralHelper.IsDisplayOnly(item))
                    {
                        if (item.contentWindow != null && ItemMouseDoubleClickHandler.current != null)
                            Add(actions, "item_open", node, "打开/关闭容器：" + item.GetDisplayName(true), "click", _ => {
                                if (item.IsDestroyed() || !Reachable(node)) return false;
                                var content = item.contentWindow;
                                bool beforeOpen = content.IsVisible();
                                observeEffect = () => new JObject { ["kind"] = "container_toggle",
                                    ["item_id"] = inventorySurface.Identity(item),
                                    ["item_handle"] = "item:" + node.GetInstanceID(), ["open_before"] = beforeOpen,
                                    ["desired_open"] = !beforeOpen, ["open_after"] = content.IsVisible(),
                                    ["target_valid"] = !item.IsDestroyed() && item.contentWindow == content };
                                if (beforeOpen) item.CloseContentWindow(false);
                                else ItemMouseDoubleClickHandler.current.OpenContentAction(item, ScreenPoint(node));
                                lastEffect = observeEffect();
                                return true;
                            });
                        if (item.examineWindow != null && !item.examineWindow.IsVisible() && ItemMouseDoubleClickHandler.current != null)
                            Add(actions, "item_examine", node, "打开检查/阅读窗口：" + item.GetDisplayName(true), "click", _ => {
                                if (item.IsDestroyed() || !Reachable(node)) return false;
                                ItemMouseDoubleClickHandler.current.OpenExamineAction(item, ScreenPoint(node)); return true;
                            });
                        AddTransfers(actions, node, item);
                    }
                    if (!itemBlocked && !GeneralHelper.IsDisplayOnly(item) && item.MayActivateSlotItem() && item.CanActivateSlotItem())
                        Add(actions, "item_activate", node, "使用/激活此物品（效果以物品提示为准）", "click", _ => {
                            if (item.IsDestroyed() || !Reachable(node) || !item.MayActivateSlotItem() || !item.CanActivateSlotItem()) return false;
                            item.ActivateSlotItem(); return true;
                        });
                }
                // World controls use Interactable.HandleClick, preserving original availability/hold checks.
                if (!blocked)
                {
                foreach (var phone in capture.Discovery.Phones)
                    AddWorld(actions, phone, "打开/关闭电话", "phone");
                if (store.isVendingMachineUnlocked && StoreVendingMachine.Instance != null)
                    AddWorld(actions, StoreVendingMachine.Instance, "打开自动售货机", "vending_machine");
                if (store.isVendingFountainUnlocked && StoreVendingFountain.Instance != null)
                    AddWorld(actions, StoreVendingFountain.Instance, "打开自动售水机", "vending_fountain");
                foreach (var newspaper in capture.Discovery.Newspapers)
                {
                    // NewsPaper has its own OnClick path and need not have an Interactable component.
                    if (!NewspaperReady(newspaper)) continue;
                    Add(actions, "newspaper", newspaper, "打开/关闭报纸", "click", _ => {
                        if (Interactable.isPaused || !NewspaperReady(newspaper)) return false;
                        newspaper.OnClick(); return true;
                    });
                }
                if (!BusyForHints()) Add(actions, "control_hints", StoreUIManager.Instance.primaryCanvas,
                    "打开/关闭操作提示", "click", _ => {
                        if (BusyForHints()) return false;
                        StoreUIManager.Instance.ToggleControlHintOverlay(); return true;
                    });
                foreach (var bell in capture.Discovery.Bells)
                {
                    bool canBell = store.lockNextBellFlag <= 0 && (int)store.storeState == 1 &&
                        (!store.IsClientPresent() || store.IsClientDimissable());
                    if (canBell) AddWorld(actions, bell, "呼叫/送走顾客", "bell");
                }
                var shutter = StoreShutterButton.Instance;
                bool canShutter = store.lockShutterButtonFlag <= 0 && !store.isClientBeingArrested && !store.isHandlingShootout &&
                    (((int)store.storeState == 2 && store.CanStartDay()) || ((int)store.storeState == 1 && store.CanEndDay()));
                if (canShutter && shutter != null) AddWorld(actions, shutter, "卷帘门", "shutter");
                if ((int)store.storeState == 0)
                    foreach (var bedroll in capture.Discovery.Bedrolls)
                        if (bedroll.IsTooltipEnabled()) AddWorld(actions, bedroll, "睡觉：打开每日结算", "bedroll");
                if (StoreClientMono.Instance != null && store.lockClientClickFlag <= 0 && !StoreClientMono.Instance.IsMoving())
                    AddWorld(actions, StoreClientMono.Instance, "当前顾客", "client");
                }
                var dialog = DialogUIManager.Instance;
                if (dialog != null && dialog.isWaitingForManualAdvance && !dialog.IsChoice())
                    Add(actions, "advance", dialog, "继续当前对话", "click", _ => {
                        if (!dialog.isWaitingForManualAdvance || dialog.IsChoice()) return false;
                        dialog.OnAdvancePressed(); return true;
                    });
            }
            uiTiming.Dispose();
            using var tailTiming = PerformanceMetrics.Measure("capture_tail");
            var windowState = windows.Capture((kind, owner, label, input, callback) => Add(actions, kind, owner, label, input, callback));
            var inventoryState = inventorySurface.Capture(windows, windowState, texts, actions);
            using (PerformanceMetrics.Measure("trade_speech")) Trade.ObserveSpeech();
            inventorySurface.ValidateInspection(lastInspection);
            if (observeEffect != null) lastEffect = observeEffect();
            JObject tradeState;
            using (PerformanceMetrics.Measure("trade_capture")) tradeState = Trade.Capture();
            return new JObject { ["ready"] = true, ["cash"] = store.playerCash,
                ["day_text"] = StoreUIManager.Instance.storeCalendar != null ? Rendered(StoreUIManager.Instance.storeCalendar.dayTMP) : "",
                ["store_state"] = (int)store.storeState, ["paused"] = Interactable.isPaused,
                ["cinematic"] = store.cinematicMode, ["world_input_blocked"] = blocked,
                ["texts"] = texts, ["actions"] = actions, ["items"] = inventoryState["items"], ["windows"] = windowState,
                ["inventory"] = inventoryState, ["identity_scope"] = inventorySurface.Scope,
                ["trade"] = tradeState, ["network"] = Network.Capture(), ["afterhours"] = Afterhours.Capture(),
                ["persistence"] = PersistenceSurface.Capture(store, StoreStation.Instance),
                ["displayed_evidence"] = new JObject { ["source"] = "currently_rendered_text",
                    ["text_ids"] = new JArray(texts.OfType<JObject>().Select(t => t["id"].DeepClone())),
                    ["semantics"] = "unclassified_including_displayed_people_commitments_and_risks_no_hidden_inference" },
                ["last_inspection"] = lastInspection == null ? null : lastInspection.DeepClone(),
                ["last_effect"] = Effect == null ? null : Effect.DeepClone(),
                ["coverage"] = new JObject { ["inventory_semantics"] = false, ["trade_settlement"] = false,
                    ["visible_ui"] = "development_unverified", ["vision"] = false } };
        }

        private void AddTransfers(JArray actions, TreeNodeRender node, GameItemElement item)
        {
            var entry = EmporiumEntry.Instance;
            if (entry == null || !item.MayRemove() || item.IsTag(GameCharacterItem.TAG_NOT_PURCHASED)) return;
            var destinations = new[] {
                Tuple.Create("stock", "玩家库存", entry.invWindow),
                Tuple.Create("showcase", "展示柜", entry.showcaseWindow),
                Tuple.Create("back", "玩家侧柜台", entry.backInvWindow),
                Tuple.Create("front", "顾客侧柜台", entry.frontInvWindow) };
            foreach (var destination in destinations)
            {
                var window = destination.Item3;
                if (window == null || !window.IsVisible() || node.FindParentWindow() == window) continue;
                Add(actions, "item_to_" + destination.Item1, node, "将「" + item.GetDisplayName(true) + "」移到" +
                    destination.Item2 + "（value 填数量 1.." + item.unitCount + "）", "text", value => {
                        int count;
                        if (!Int32.TryParse(value, out count) || count <= 0 || item.IsDestroyed() || count > item.unitCount ||
                            !Reachable(node) || !window.IsVisible() || !item.MayRemove() ||
                            item.IsTag(GameCharacterItem.TAG_NOT_PURCHASED) || !GraphUtils.CanAccept(window, item)) return false;
                        int before = item.unitCount;
                        string source = ItemLocation(node);
                        // GraphUtils.TryAcceptOnce selects one native SlotMarker then calls this same method.
                        // Retain that exact slot so receipts can prove instance membership, including splits/stacks.
                        var slot = window.TryFindOneValidInventorySlot(item);
                        var sourceInventory = item.parentInventory;
                        // Stacking slots can carry targetItem without an inventory field.
                        var destinationInventory = slot == null ? null : slot.targetItem == null ? slot.inventory : slot.targetItem.parentInventory;
                        if (destinationInventory == null || sourceInventory == null || sourceInventory == destinationInventory) return false;
                        Func<GameItem, string> identity = inventorySurface.Identity;
                        string selected = identity(item), stackTarget = slot.targetItem == null ? null : identity(slot.targetItem);
                        var sourceWindow = node.FindParentWindow();
                        var sourceBefore = InventoryLedger(sourceInventory, sourceWindow, identity);
                        var destBefore = InventoryLedger(destinationInventory, window, identity);
                        if (sourceBefore == null || destBefore == null) return false;
                        OperationBoundary.Touch();
                        int moved = slot.TryAcceptOnce(count);
                        int remaining = count - moved;
                        lastEffect = new JObject { ["kind"] = "inventory_transfer", ["item_handle"] = "item:" + node.GetInstanceID(),
                            ["item_id"] = selected, ["source_container_id"] = inventorySurface.ContainerIdentity(sourceInventory),
                            ["destination_container_id"] = inventorySurface.ContainerIdentity(destinationInventory),
                            ["source"] = source, ["destination"] = destination.Item1, ["requested"] = count,
                            ["source_count_before"] = before, ["remaining"] = remaining,
                            ["moved"] = moved, ["complete"] = remaining == 0 };
                        var effect = lastEffect;
                        observeEffect = () => {
                            var sourceAfter = InventoryLedger(sourceInventory, sourceWindow, identity);
                            var destAfter = InventoryLedger(destinationInventory, window, identity);
                            effect["selected_instance"] = selected; effect["stack_target"] = stackTarget;
                            effect["source_before"] = sourceBefore; effect["destination_before"] = destBefore;
                            effect["source_after"] = sourceAfter; effect["destination_after"] = destAfter;
                            effect["verified"] = ActionVerification.TransferVerified(sourceBefore, sourceAfter, destBefore,
                                destAfter, selected, stackTarget, count, remaining);
                            return effect;
                        };
                        lastEffect = observeEffect();
                        if (remaining < 0 || remaining > count)
                            throw new InvalidOperationException("Unexpected inventory remainder after native transfer");
                        return true; // A native no-op is a verified no_effect, never a pre-execution rejection.
                    });
            }
        }

        private static JObject InventoryLedger(GameInventory inventory, PixelWindow window, Func<GameItem, string> identity)
        {
            if (window == null || !window.IsVisible()) return null;
            var result = new JObject();
            foreach (var child in inventory.childItems)
            {
                // Do not inspect nested/hidden inventories or equate two same-name items.
                var element = child as GameItemElement;
                if (element == null || element.handler == null || !Visible(element.handler) || element.handler.FindParentWindow() != window) return null;
                result[identity(child)] = child.unitCount;
            }
            return result;
        }

        private static bool BusyForHints()
        { return StoreUIManager.Instance == null || StoreUIManager.Instance.IsTyping() || KeyBindHelper.SuppressHotkeys; }

        private bool NewspaperReady(NewsPaper newspaper)
        {
            var control = newspaper == null ? null : newspaper.GetComponent<Interactable>();
            return newspaper != null && newspaper.IsTooltipEnabled() && Visible(newspaper) && Reachable(newspaper) &&
                (control == null || control.isAvailable);
        }

        internal static string ItemLocation(TreeNodeRender node)
        {
            var entry = EmporiumEntry.Instance;
            if (entry == null || node == null) return "unknown";
            var window = node.FindParentWindow();
            if (window == entry.invWindow) return "stock";
            if (window == entry.showcaseWindow) return "showcase";
            if (window == entry.backInvWindow) return "back";
            if (window == entry.frontInvWindow) return "front";
            return "other_visible_container";
        }

        private void AddWorld(JArray actions, Component control, string label, string kind)
        {
            var interactable = control.GetComponent<Interactable>();
            if (interactable == null || !interactable.isAvailable || !Visible(control) || !Reachable(control)) return;
            Add(actions, kind, control, label, "click", _ => {
                if (!interactable.isAvailable || Interactable.isPaused || !Reachable(control)) return false;
                interactable.HandleClick(); return true;
            });
        }
        private void Add(JArray actions, string kind, Component owner, string label, string input, Func<string, bool> callback)
        {
            using var timing = UiCapture.Current != null ? PerformanceMetrics.Measure("ui_action_binding") : default;
            string id = kind + ":" + owner.GetInstanceID();
            targets[id] = new Target { Owner = owner, Invoke = callback };
            var point = ScreenPoint(owner);
            actions.Add(new JObject { ["id"] = id, ["target_handle"] = "visible_object:" + owner.GetInstanceID(),
                ["label"] = label, ["input"] = input, ["screen_x"] = point.x / Math.Max(1, Screen.width),
                ["screen_y"] = point.y / Math.Max(1, Screen.height) });
            if (kind.StartsWith("item_to_", StringComparison.Ordinal))
                actions[actions.Count - 1]["admission_checked"] = false;
        }
        internal bool Execute(string id, string value)
        {
            lastEffect = null; observeEffect = null; windows.BeginAction();
            string kind = id == null ? "" : id.Split(':')[0];
            HasDomainVerification = new[] { "window_close", "window_move", "window_focus", "panel_close", "panel_move", "item_open" }.Contains(kind) || kind.StartsWith("item_to_");
            Target target;
            if (id == null || !targets.TryGetValue(id, out target) || target.Owner == null || !Visible(target.Owner)) return false;
            // Transfer candidates perform all placement checks before marking their native mutation.
            if (!kind.StartsWith("item_to_", StringComparison.Ordinal)) OperationBoundary.Touch();
            return target.Invoke(value);
        }
        internal static string Label(Component component)
        {
            using var timing = UiCapture.Current != null ? PerformanceMetrics.Measure("ui_action_label") : default;
            // Runtime-built icon has no persistent listener or text. Identify only
            // this audited visible native control, never arbitrary object names.
            var negotiation = NegociationUIManager.Instance;
            if (component is Button && negotiation != null && negotiation.IsOpen)
            {
                var frame = (NegotiationTabletFrame)typeof(NegociationUIManager).GetField("frame", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(negotiation);
                if (frame != null && component == frame.bargainButton) return "打开/关闭议价";
            }
            var parts = component.GetComponentsInChildren<TMP_Text>().Where(Visible).Select(Rendered).Where(s => s.Length > 0);
            string label = String.Join(" | ", parts);
            if (label.Length == 0 && component is Button button)
                for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                    if (new[] { "CloseUI", "Close", "ClosePanel", "CloseWindow", "OnClose" }
                        .Contains(button.onClick.GetPersistentMethodName(i))) return "关闭窗口（原版按钮）";
            // Object names can disclose internal answer keys. Unlabelled controls remain opaque handles.
            return label.Length == 0 ? "无文字控件（语义待核验）" : label;
        }
        internal static string Rendered(TMP_Text text)
        {
            if (text == null) return "";
            using var timing = UiCapture.Current != null ? PerformanceMetrics.Measure("ui_text_render") : default;
            // Typewriter animations can hide vertices without changing TMP's full source text.
            // Wait for the real renderer rather than forcing a mesh update or exposing the unrevealed line.
            var typewriter = text.GetComponentInParent<Febucci.UI.Core.TypewriterCore>();
            if (typewriter != null && (typewriter.isShowingText || typewriter.isHidingText ||
                !typewriter.TextAnimator.allLettersShown)) return "";
            var info = text.textInfo;
            var output = new System.Text.StringBuilder();
            int max = Math.Min(info.characterCount, text.maxVisibleCharacters);
            for (int i = 0; i < max; i++)
            {
                var ch = info.characterInfo[i];
                if ((ch.isVisible && ch.color.a > 0) || Char.IsWhiteSpace(ch.character)) output.Append(ch.character);
            }
            return output.ToString().Trim();
        }
        internal static bool Visible(Component component)
        {
            if (component == null) return false;
            bool value;
            var capture = UiCapture.Current;
            if (capture != null && capture.Visibility.TryGetValue(component, out value)) return value;
            using (capture != null ? PerformanceMetrics.Measure("ui_visibility") : default) value = VisibleNow(component);
            if (capture != null) capture.Visibility[component] = value;
            return value;
        }
        private static bool VisibleNow(Component component)
        {
            if (component == null || !component.gameObject.activeInHierarchy) return false;
            if (component is Behaviour behaviour && !behaviour.isActiveAndEnabled) return false;
            if (!HierarchyVisible(component.transform)) return false;
            var rect = VisualRect(component);
            if (rect != null)
            {
                var canvas = component.GetComponentInParent<Canvas>();
                if (canvas == null || !canvas.isActiveAndEnabled) return false;
                var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                var center = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
                if (center.x < 0 || center.x > Screen.width || center.y < 0 || center.y > Screen.height) return false;
                foreach (var mask in component.GetComponentsInParent<RectMask2D>())
                    if (mask.enabled && !RectTransformUtility.RectangleContainsScreenPoint(mask.rectTransform, center, camera)) return false;
            }
            else
            {
                var renderer = component.GetComponent<Renderer>();
                if (renderer == null || !renderer.enabled || !renderer.isVisible) return false;
            }
            return true;
        }
        private static bool HierarchyVisible(Transform node)
        {
            if (node == null) return true;
            var capture = UiCapture.Current;
            bool value;
            if (capture != null && capture.HierarchyVisibility.TryGetValue(node, out value)) return value;
            string name = node.name;
            value = !DeveloperAccess.IsDeveloperRoot(node) &&
                name.IndexOf("debug", StringComparison.OrdinalIgnoreCase) < 0 &&
                name.IndexOf("quantum", StringComparison.OrdinalIgnoreCase) < 0 &&
                name.IndexOf("console", StringComparison.OrdinalIgnoreCase) < 0 &&
                name.IndexOf("developer", StringComparison.OrdinalIgnoreCase) < 0 &&
                name.IndexOf("deepspaceautonomy", StringComparison.OrdinalIgnoreCase) < 0;
            if (value) foreach (var group in node.GetComponents<CanvasGroup>()) if (group.alpha < 0.02f) { value = false; break; }
            if (value) value = HierarchyVisible(node.parent);
            if (capture != null) capture.HierarchyVisibility[node] = value;
            return value;
        }
        internal bool Reachable(Component component)
        {
            using var timing = UiCapture.Current != null ? PerformanceMetrics.Measure("ui_reachability") : default;
            if (EventSystem.current == null) return false;
            var point = ScreenPoint(component);
            var hit = UiCapture.TopHit(point);
            hits.Clear();
            if (hit != null) hits.Add(new RaycastResult { gameObject = hit.gameObject });
            return hit != null && (hit == component.transform || hit.IsChildOf(component.transform));
        }

        internal static Vector2 ScreenPoint(Component component)
        {
            Vector2 point;
            var capture = UiCapture.Current;
            if (capture != null && capture.Points.TryGetValue(component, out point)) return point;
            point = ScreenPointNow(component);
            if (capture != null) capture.Points[component] = point;
            return point;
        }
        private static Vector2 ScreenPointNow(Component component)
        {
            if (component is StoreBedroll || component is StoreDoor)
            {
                // This world sprite uses an origin far from its clickable artwork.
                // Sample the actual native collider through the EventSystem raycaster.
                var collider = component.GetComponent<Collider2D>();
                if (collider == null || !collider.enabled || Camera.main == null) return new Vector2(-1, -1);
                var a = Camera.main.WorldToScreenPoint(collider.bounds.min);
                var b = Camera.main.WorldToScreenPoint(collider.bounds.max);
                float left = Math.Max(0, Math.Min(a.x, b.x)), right = Math.Min(Screen.width, Math.Max(a.x, b.x));
                float bottom = Math.Max(0, Math.Min(a.y, b.y)), top = Math.Min(Screen.height, Math.Max(a.y, b.y));
                if (right <= left || top <= bottom) return new Vector2(-1, -1);
                foreach (float y in new[] { .5f, .2f, .8f, .05f, .95f })
                    foreach (float x in new[] { .5f, .2f, .8f, .05f, .95f })
                    {
                        var point = new Vector2(left + (right - left) * x, bottom + (top - bottom) * y);
                        Transform blocker;
                        if (WindowSurface.Hit(component, point, out blocker)) return point;
                    }
                return new Vector2(-1, -1);
            }
            var rect = VisualRect(component);
            if (rect != null)
            {
                var canvas = component.GetComponentInParent<Canvas>();
                var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
                return RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
            }
            return Camera.main == null ? new Vector2(-1, -1) : (Vector2)Camera.main.WorldToScreenPoint(component.transform.position);
        }
        internal static RectTransform VisualRect(Component component)
        {
            RectTransform rect;
            var capture = UiCapture.Current;
            if (capture != null && capture.VisualRects.TryGetValue(component, out rect)) return rect;
            rect = VisualRectNow(component);
            if (capture != null) capture.VisualRects[component] = rect;
            return rect;
        }
        private static RectTransform VisualRectNow(Component component)
        {
            // Pixel UI roots may be zero-sized positioning anchors; their inner node owns the visible rectangle.
            var node = component as TreeNodeRender;
            // Quantity text can have a much larger rectangle than the item. Use its native sprite, not that label.
            var item = node == null ? null : node.element as GameItemElement;
            if (item != null && item.handler == node && item.background != null && item.background.image != null &&
                item.background.image.isActiveAndEnabled && item.background.rectTransform.rect.width > 0 && item.background.rectTransform.rect.height > 0)
                return item.background.rectTransform;
            if (node != null && node.element != null && node.element.handler == node && node.element.inner != null)
            {
                var inner = node.element.inner.rectTransform;
                if (inner.rect.width > 0 && inner.rect.height > 0) return inner;
                // Items also use zero-sized inner anchors. Pick an actually rendered sprite rectangle.
                var graphic = node.GetComponentsInChildren<Graphic>()
                    .Where(g => g.isActiveAndEnabled && g.color.a > 0.02f && g.rectTransform.rect.width > 0 && g.rectTransform.rect.height > 0)
                    .OrderByDescending(g => g.rectTransform.rect.width * g.rectTransform.rect.height).FirstOrDefault();
                if (graphic != null) return graphic.rectTransform;
                return inner;
            }
            return component.transform as RectTransform;
        }
        internal JObject Probe()
        {
            return new JObject { ["pixel_roots"] = new JArray(UnityEngine.Object.FindObjectsOfType<TreeNodeRender>()
                .Where(n => n.element != null && n.element.handler == n).Take(200).Select(n => new JObject {
                    ["id"] = n.GetInstanceID(), ["type"] = n.element.GetType().Name, ["enabled"] = n.enabled,
                    ["visible"] = Visible(n), ["reachable"] = Reachable(n),
                    ["root_rect"] = ((RectTransform)n.transform).rect.ToString(),
                    ["visual_rect"] = VisualRect(n).rect.ToString(), ["point"] = ScreenPoint(n).ToString(),
                    ["hit"] = hits.Count == 0 ? "none" : hits[0].gameObject.name
                })), ["newspapers"] = new JArray(UnityEngine.Object.FindObjectsOfType<NewsPaper>().Take(8).Select(n => new JObject {
                    ["id"] = n.GetInstanceID(), ["enabled"] = n.isActiveAndEnabled,
                    ["visible"] = Visible(n), ["reachable"] = Reachable(n),
                    ["components"] = new JArray(n.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().Name))
                })) };
        }
    }
}
