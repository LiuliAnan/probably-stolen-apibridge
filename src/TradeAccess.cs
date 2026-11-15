using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;

namespace APIbridge
{
    // REV12 negotiation UI adapter. Fixed fields only; settlement always uses original UI callbacks.
    internal sealed class TradeAccess
    {
        private readonly ItemSurface items;
        private readonly WorkbenchAccess workbench;
        private readonly List<JObject> transactions = new List<JObject>();
        internal IReadOnlyList<JObject> Transactions { get { return transactions; } }
        private readonly Dictionary<string, List<string>> customerSpeech = new Dictionary<string, List<string>>();
        internal void ObserveSpeech()
        {
            if (ClientId == null || !PlayerStore.Instance.isClientArrived) return;
            List<string> lines;
            if (!customerSpeech.TryGetValue(ClientId, out lines)) customerSpeech[ClientId] = lines = new List<string>();
            var bubble = DialogUIManager.Instance.clientBubble;
            if (bubble == null || !bubble.gameObject.activeInHierarchy) return;
            foreach (var t in bubble.GetComponentsInChildren<TMP_Text>())
                if (t.gameObject.activeInHierarchy && !string.IsNullOrWhiteSpace(t.text) && !lines.Contains(t.text)) lines.Add(t.text);
        }
        internal TradeAccess(ItemSurface i, WorkbenchAccess w) { items = i; workbench = w; }
        private static T Field<T>(object owner, string name)
        { return (T)typeof(NegociationUIManager).GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(owner); }
        private static StoreClient Client { get { return PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(); } }
        private static NegociationUIManager UI { get { return NegociationUIManager.Instance; } }
        private static string ClientId { get { return PlayerStore.Instance.currentClientInstance == null ? null : "customer:" + PlayerStore.Instance.currentClientInstance.GetHashCode(); } }
        private static void Check(JObject args, bool trade = true, bool requireUI = true)
        {
            var s = PlayerStore.Instance;
            if (s.lockAllFlag > 0 || s.cinematicMode || Interactable.isPaused || NegociationUIManager.IsTradeLocked())
                throw new InvalidOperationException("shop_interaction_blocked");
            if (trade && (Client == null || !s.isClientArrived || Client.isBusinessComplete || requireUI && (UI == null || !UI.IsOpen) || DialogUIManager.Instance.isConversationActiveFlag > 0))
                throw new InvalidOperationException("customer_or_negotiation_not_ready");
            if (trade && args["customer_id"] == null) throw new InvalidOperationException("customer_id_required");
            if (args["customer_id"] != null && (string)args["customer_id"] != ClientId)
                throw new InvalidOperationException("stale_customer");
        }
        private static JArray Texts(Component root)
        { return root == null ? new JArray() : new JArray(root.GetComponentsInChildren<TMP_Text>().Where(t => t.gameObject.activeInHierarchy).Select(t => t.text).Where(t => !string.IsNullOrWhiteSpace(t))); }
        private JObject Button(string field)
        {
            var b = UI == null || !UI.IsOpen ? null : Field<TabletButton>(UI, field);
            return new JObject { ["available"] = b != null && b.gameObject.activeInHierarchy && b.Interactable && b.button.IsInteractable(), ["label"] = b?.label?.text };
        }
        private TabletButton ReadyButton(string field)
        {
            var b = Field<TabletButton>(UI, field);
            if (b == null || !b.gameObject.activeInHierarchy || !b.Interactable || !b.button.IsInteractable())
                throw new InvalidOperationException("native_trade_button_disabled");
            return b;
        }
        internal JObject Capture()
        {
            var s = PlayerStore.Instance; var e = EmporiumEntry.Instance; var c = Client;
            var goods = new JArray();
            foreach (var inv in new[] { e.frontInvinvElement, e.backInvinvElement })
                foreach (var item in inv.childItems)
                {
                    var visible = items.Find(item); if (visible == null) continue;
                    bool owned = GeneralHelper.IsItemOwned(item), back = inv == e.backInvinvElement;
                    var row = new JObject { ["item_id"] = items.Identity(item), ["label"] = visible["label"].DeepClone(),
                        ["count"] = item.unitCount, ["side"] = back ? "back" : "front", ["owned"] = owned,
                        ["item_token"] = visible["observation"]["token"].DeepClone() };
                    if (back && c != null && UI != null && UI.IsOpen)
                    {
                        string refusal = owned ? UI.GetNotBuyingReason(item) : null;
                        row["offer"] = string.IsNullOrEmpty(refusal) ? new JValue(UI.GetFinalOfferValue(item)) : JValue.CreateNull();
                        row["refusal"] = refusal;
                        row["source"] = "native_counter_negotiation_UI";
                    }
                    goods.Add(row);
                }
            var containers = new JObject();
            foreach (var pair in new[] { Tuple.Create("stock", (GameInventory)e.invElement), Tuple.Create("front", (GameInventory)e.frontInvinvElement), Tuple.Create("back", (GameInventory)e.backInvinvElement) })
            { try { items.ResolveContainer(items.ContainerIdentity(pair.Item2)); containers[pair.Item1] = items.ContainerIdentity(pair.Item2); } catch (InvalidOperationException) { } }
            var frame = UI == null || !UI.IsOpen ? null : Field<NegotiationTabletFrame>(UI, "frame");
            bool blocked = s.lockAllFlag > 0 || s.cinematicMode || Interactable.isPaused || NegociationUIManager.IsTradeLocked();
            bool bell = s.lockNextBellFlag > 0, dialogue = DialogUIManager.Instance.isConversationActiveFlag > 0;
            // Native item placement can finish before its visibility animation/projection catches up.
            // Compare only merchandise already on the current counter, never queued customer goods.
            bool counterGoodsComplete = e.GetAllNonOwnedItem().All(item => items.Find(item) != null);
            // The public conversation flag can clear before the final scheduled item-placement action.
            // Observe flow readiness only; never expose the pending dialogue's contents or choices.
            var dialog = DialogUIManager.Instance;
            bool dialoguePending = dialog.currentDialog != null ||
                (bool)typeof(DialogUIManager).GetField("isEndPending", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(dialog) ||
                (bool)typeof(DialogUIManager).GetField("isAutoAdvancePending", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(dialog);
            var readiness = new JObject { ["bell_locked"] = bell, ["interaction_blocked"] = blocked,
                ["dialogue_flow_pending"] = dialoguePending,
                ["counter_goods_complete"] = counterGoodsComplete,
                ["can_greet"] = !blocked && !bell && c != null && s.isClientArrived && s.lockClientClickFlag <= 0 && !dialogue && !StoreUIManager.Instance.isShootingMode && !StoreUIManager.Instance.isMagnifyingMode,
                ["can_close_trade"] = !blocked && !bell, ["negotiation_open"] = UI != null && UI.IsOpen,
                ["can_arrange"] = !blocked && !bell && s.lockAllInventoryFlag <= 0,
                ["wait_reason"] = blocked ? "native_interaction_locked" : bell ? "customer_arrival_or_departure" : c != null && !s.isClientArrived ? "customer_arriving" : dialogue || dialoguePending ? "native_dialogue_and_scheduled_effects" : "ready" };
            return new JObject { ["store_state"] = (int)s.storeState, ["cash"] = s.GetCash(),
                ["readiness"] = readiness,
                ["queue_count"] = s.GetClientInQueueCount(), ["customer_id"] = ClientId,
                ["arrived"] = s.isClientArrived, ["greeting_started"] = c != null && c.isMainDialogueStarted,
                ["customer_name"] = c != null && s.isClientArrived ? c.displayName : null,
                ["intent"] = c != null && s.isClientArrived ? c.clientIntent.ToString() : null,
                ["observed_customer_speech"] = ClientId != null && customerSpeech.ContainsKey(ClientId) ? new JArray(customerSpeech[ClientId]) : new JArray(),
                ["dialogue_history"] = new JArray(s.dialogHistory),
                ["header"] = frame == null ? null : frame.clientSubtitle.text,
                ["negotiation_texts"] = Texts(frame),
                ["can_call"] = s.lockNextBellFlag <= 0 && (int)s.storeState == 1 && s.CanNextClient(),
                ["can_dismiss"] = c != null && s.isClientArrived && s.CanDismissCurrentClient(),
                ["can_close"] = (int)s.storeState == 1 && s.CanEndDay(), ["dialogue_active"] = DialogUIManager.Instance.isConversationActiveFlag > 0,
                ["primary"] = Button("primaryButton"), ["wholesale"] = Button("secondaryButton"),
                ["wholesale_total"] = c != null && UI != null && UI.IsOpen && c.isOfferWholesale ? new JValue(s.GetWholesalePrice()) : JValue.CreateNull(),
                ["goods"] = goods, ["containers"] = containers,
                ["transactions"] = new JArray(transactions.Select(x => x.DeepClone())), ["source"] = "current_customer_and_native_negotiation_UI_no_future_queue_identities" };
        }
        internal JObject Stage(JObject args)
        {
            Check(args, true, false);
            var item = items.Resolve((string)args["item_id"], (string)args["item_token"]);
            var e = EmporiumEntry.Instance;
            if (GeneralHelper.IsItemOwned(item) || (item.parentInventory != e.frontInvinvElement && item.parentInventory != e.backInvinvElement))
                throw new InvalidOperationException("stage_requires_current_unowned_counter_goods");
            string side = (string)args["side"] ?? "back";
            if (side != "back" && side != "front") throw new ArgumentException("side_front_or_back");
            var move = (JObject)args.DeepClone();
            move["container_id"] = items.ContainerIdentity(side == "back" ? e.backInvinvElement : e.frontInvinvElement);
            return workbench.Move(move, true);
        }
        internal JObject Select(JObject args)
        {
            Check(args); var item = items.Resolve((string)args["item_id"], (string)args["item_token"]);
            var rows = Field<List<GameItem>>(UI, "listedItems");
            if (!rows.Contains(item) || item.parentInventory != EmporiumEntry.Instance.backInvinvElement)
                throw new InvalidOperationException("item_not_in_current_negotiation_rows");
            if (Field<GameItem>(UI, "selectedItem") != item)
            {
                OperationBoundary.Touch();
                typeof(NegociationUIManager).GetMethod("OnRowClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(UI, new object[] { item });
            }
            return new JObject { ["selected_item_id"] = items.Identity(item), ["status"] = "invoked" };
        }
        internal JObject Settle(JObject args, string mode)
        {
            Check(args); var s = PlayerStore.Instance; var e = EmporiumEntry.Instance; var c = Client;
            bool buy = mode != "sell", wholesale = mode == "wholesale";
            int intent = (int)c.clientIntent;
            if (buy ? (intent != 2 && intent != 3 && intent != 13) : (intent != 1 && intent != 3))
                throw new InvalidOperationException("customer_intent_not_supported_for_operation");
            List<GameItem> targets;
            if (wholesale)
            {
                if (!c.isOfferWholesale) throw new InvalidOperationException("no_native_wholesale_offer");
                targets = e.GetAllNonOwnedItem();
                // Native SwapInv precedes settlement. Require all front goods already staged to avoid partial swap.
                if (targets.Any(i => i.parentInventory != e.backInvinvElement)) throw new InvalidOperationException("stage_all_wholesale_goods_to_back_first");
            }
            else if (buy) targets = e.backInvinvElement.childItems.Where(i => !GeneralHelper.IsItemOwned(i)).ToList();
            else targets = UI.GetSellableItem().Where(i => i.parentInventory == e.backInvinvElement).ToList();
            if (targets.Count == 0 || targets.Any(i => items.Find(i) == null)) throw new InvalidOperationException("trade_goods_not_exposed");
            if (!wholesale)
            {
                var item = items.Resolve((string)args["item_id"], (string)args["item_token"]);
                if (targets.Count != 1 || targets[0] != item) throw new InvalidOperationException("single_trade_requires_only_requested_item_on_back_counter");
                if (!buy && (!s.CanSellThisItem(item, false) || !string.IsNullOrEmpty(UI.GetNotBuyingReason(item))))
                    throw new InvalidOperationException("customer_rejects_selected_item");
            }
            var button = ReadyButton(wholesale ? "secondaryButton" : "primaryButton");
            int price = wholesale ? s.GetWholesalePrice() : targets.Sum(i => UI.GetFinalOfferValue(i));
            if (price < 0 || buy && !s.CanPay(price)) throw new InvalidOperationException("insufficient_funds_or_invalid_quote");
            if (args["expected_price"] == null || (int)args["expected_price"] != price) throw new InvalidOperationException("expected_price_required_or_quote_changed");
            var before = new JArray(targets.Select(i => new JObject { ["item_id"] = items.Identity(i), ["count"] = i.unitCount, ["label"] = items.Find(i)["label"].DeepClone() }));
            int cash = s.GetCash(); string customer = ClientId;
            string customerHeader = UI.IsOpen ? Field<NegotiationTabletFrame>(UI, "frame").clientSubtitle.text : null;
            OperationBoundary.Touch(); button.button.onClick.Invoke();
            bool money = s.GetCash() == cash + (buy ? -price : price);
            bool ownership = targets.All(i => (i as GameItemElement)?.IsDestroyed() == true || GeneralHelper.IsItemOwned(i) == buy);
            var result = new JObject { ["status"] = money && ownership ? "completed" : "outcome_unknown",
                ["verified"] = money && ownership, ["mode"] = mode, ["customer_id"] = customer,
                ["price"] = price, ["cash_before"] = cash, ["cash_after"] = s.GetCash(), ["goods"] = before,
                  ["customer_header"] = customerHeader,
                ["day"] = StoreStation.Instance.dayCounter,
                ["native_callback"] = wholesale ? "OnWholesaleClick" : buy ? "OnBuyAllClick_single_staged_item" : "OnSellAllClick_single_staged_item" };
            transactions.Add((JObject)result.DeepClone()); return result;
        }
        internal JObject DeliverOrder(JObject args)
        {
            Check(args);
            var client = Client; var store = PlayerStore.Instance;
            if (client.clientIntent != StoreClient.ClientIntent.GUNSMITH || client.gunOrderData == null)
                throw new InvalidOperationException("current_gunsmith_order_required");
            var item = items.Resolve((string)args["item_id"], (string)args["item_token"]);
            if (GunOrderData.ResolveOrderGun() != item || !client.gunOrderData.IsAccepted())
                throw new InvalidOperationException("requested_counter_gun_must_meet_displayed_order");
            var button = ReadyButton("primaryButton");
            // This is the exact value rendered by BuildGunOrder's visible reward footer.
            int reward = client.gunOrderData.GetTotalReward(item);
            if ((int?)args["expected_reward"] != reward) throw new InvalidOperationException("expected_reward_required_or_quote_changed");
            var before = new JObject { ["item_id"] = items.Identity(item), ["count"] = item.unitCount, ["label"] = items.Find(item)["label"].DeepClone() };
            var texts = Capture()["negotiation_texts"].DeepClone();
            int cash = store.GetCash(); string customer = ClientId;
            OperationBoundary.Touch(); button.button.onClick.Invoke();
            bool verified = store.GetCash() == cash + reward && (item as GameItemElement)?.IsDestroyed() == true;
            var result = new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                ["mode"] = "gun_order", ["customer_id"] = customer, ["price"] = reward,
                ["cash_before"] = cash, ["cash_after"] = store.GetCash(), ["goods"] = new JArray(before),
                ["displayed_order"] = texts, ["day"] = StoreStation.Instance.dayCounter,
                ["delivery_completed"] = verified, ["customer_business_complete"] = client.isBusinessComplete,
                ["native_callback"] = "current_primary_button_OnOfferAcceptClick", ["next"] = "observe_native_followup_or_customer_departure" };
            transactions.Add((JObject)result.DeepClone()); return result;
        }
        internal JObject Control(JObject args)
        {
            Check(args, false); var s = PlayerStore.Instance; string action = (string)args["action"];
            if (s.lockNextBellFlag > 0) throw new InvalidOperationException("shop_bell_locked");
            if (action == "call")
            {
                if ((int)s.storeState != 1 || !s.CanNextClient()) throw new InvalidOperationException("cannot_call_next_customer");
                OperationBoundary.Touch(); s.TryCallNextClient();
            }
            else if (action == "dismiss")
            {
                if ((int)s.storeState != 1 || Client == null || !s.isClientArrived || !s.CanDismissCurrentClient()) throw new InvalidOperationException("cannot_dismiss_customer");
                OperationBoundary.Touch(); s.TryPlayerDismissCurrentClient(true);
            }
            else if (action == "open" || action == "close")
            {
                if (s.lockShutterButtonFlag > 0) throw new InvalidOperationException("shutter_locked");
                if (action == "open" ? (int)s.storeState != 2 || !s.CanStartDay() : (int)s.storeState != 1 || !s.CanEndDay())
                    throw new InvalidOperationException("shutter_action_unavailable");
                OperationBoundary.Touch(); StoreShutterButton.Instance.OnClick();
            }
            else if (action == "close_trade")
            {
                if (UI != null && UI.IsOpen) { OperationBoundary.Touch(); UI.CloseUI(); }
            }
            else if (action == "greet")
            {
                if (Client == null || !s.isClientArrived || s.lockClientClickFlag > 0 || DialogUIManager.Instance.isConversationActiveFlag > 0 || StoreUIManager.Instance.isShootingMode || StoreUIManager.Instance.isMagnifyingMode)
                    throw new InvalidOperationException("customer_interaction_not_ready");
                if (UI == null || !UI.IsOpen) { OperationBoundary.Touch(); StoreClientMono.Instance.OnClick(); }
            }
            else throw new ArgumentException("action_open_call_greet_close_trade_dismiss_close");
            return new JObject { ["status"] = "invoked", ["action"] = action, ["next"] = "observe_native_transition_or_confirmation" };
        }
        internal JObject Fixture(JObject args)
        {
            string kind = (string)args["kind"]; Func<StoreClient> factory;
            switch (kind)
            {
                case "food_supplier": factory = StoreClientListSupplier.CreateScavFoodSeller; break;
                case "hungry_buyer": factory = StoreClientListTier.CreateHungrySpacer; break;
                case "stamp_seller": factory = StoreClientList.CreateStampSeller; break;
                default: throw new ArgumentException("fixture_kind_food_supplier_hungry_buyer_stamp_seller");
            }
            OperationBoundary.Touch(); var c = factory(); ModHelper.SetClientSource(c, ModEntry.Id); sAdd(c);
            return new JObject { ["development_fixture"] = true, ["kind"] = kind, ["queue_count"] = PlayerStore.Instance.GetClientInQueueCount(), ["natural_queue_preserved"] = true };
        }
        private static void sAdd(StoreClient client) { PlayerStore.Instance.storeClientManager.AddNextClient(client); }
        internal JObject InspectionSamples(JObject args)
        {
            if (Client == null || (int)Client.clientIntent != 2 || !PlayerStore.Instance.isClientArrived)
                throw new InvalidOperationException("samples_require_current_original_seller");
            string family = (string)args["family"] ?? "food_stamp";
            if (family != "food_stamp" && family != "cigarette") throw new ArgumentException("sample_family_food_stamp_cigarette");
            if (family == "cigarette" && !DirectoryMaster.Has<GameItem>("packet_red_cigarette")) throw new InvalidOperationException("native_cigarette_factory_not_registered");
            OperationBoundary.Touch();
            var samples = family == "food_stamp" ? new[] { PreBuiltItemHelper.CreateRealStamp(160), PreBuiltItemHelper.CreateFakeStamp() } :
                new[] { DirectoryMaster.Item("packet_red_cigarette", true), DirectoryMaster.Item("packet_red_cigarette", true) };
            if (family == "cigarette")
            {
                foreach (var item in samples) InsCigaretteHelper.InitCigarette(item);
                InsCigaretteHelper.SetGenuine(samples[0]); InsCigaretteHelper.SetConterfeit(samples[1]);
                // Native prepurchase confrontation requires the same feature as ordinary sellers.
                samples[0].AddItemFeature(ItemFeatureList.CigaretteAuthenticity());
                samples[1].AddItemFeature(ItemFeatureList.CigaretteFakeAuthenticity());
            }
            foreach (var item in samples)
                if (!PlayerStore.Instance.TryAddDirectSellingItemToTable(item, false, false, false, 0))
                    throw new InvalidOperationException("native_sample_placement_failed_check_counter_before_retry");
            return new JObject { ["development_fixture"] = true, ["family"] = family,
                ["factories"] = family == "food_stamp" ? new JArray("CreateRealStamp(160)", "CreateFakeStamp") : new JArray("InitCigarette+SetGenuine", "InitCigarette+SetConterfeit"),
                ["count"] = 2, ["player_knowledge_granted"] = false, ["next"] = "use_actual_magnifier_on_each_unowned_sample" };
        }
        internal JObject Report()
        {
            var closing = EndOfDayUIManager.Instance; var calendar = AdvCalendarUIManager.Instance;
            bool closingOpen = closing != null && closing.IsOpen;
            // REV12 displays the morning report in the calendar's selected report section.
            var reportRoot = calendar == null ? null : calendar.nightlyReportSection;
            bool morningOpen = calendar != null && calendar.UIPanel != null && calendar.UIPanel.activeInHierarchy
                && reportRoot != null && reportRoot.activeInHierarchy;
            return new JObject { ["store_state"] = (int)PlayerStore.Instance.storeState, ["cash"] = PlayerStore.Instance.GetCash(),
                ["closing_panel_open"] = closingOpen, ["night_report_open"] = morningOpen,
                ["closing_texts"] = closingOpen ? Texts(closing.UI.transform) : new JArray(),
                ["night_report_texts"] = morningOpen ? Texts(reportRoot.transform) : new JArray(),
                ["transactions_this_session"] = new JArray(transactions.Select(t => t.DeepClone())),
                ["source"] = "native_active_closing_and_morning_UI_plus_bridge_receipts",
                ["ledger_scope"] = "only_transactions_executed_by_this_bridge_session_not_full_game_accounting" };
        }
    }
}

