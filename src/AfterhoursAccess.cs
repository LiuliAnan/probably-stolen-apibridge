using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace APIbridge
{
    // MOD-17 supplies location/state/return semantics. Fixed REV12 native UI callbacks fill
    // remote-control gaps; no location unlock, RNG roll, stock spawn or payment is replaced.
    internal sealed class AfterhoursAccess
    {
        private readonly ItemSurface items;
        private readonly Func<Component, bool> reachable;
        private string quoteId, quoteKind, quoteTarget, quoteSignature;
        private string returnId, returnLocation, returnBody, returnGround;
        private int returnVisits;
        private string departureId, departureText;
        private int departureDay, departureFrame;
        private bool bagPending;
        internal AfterhoursAccess(ItemSurface surface, Func<Component, bool> canReach) { items = surface; reachable = canReach; }
        private static MapUIManager Map { get { return MapUIManager.Instance; } }
        private static EmporiumEntry Entry { get { return EmporiumEntry.Instance; } }
        private static PlayerStore Store { get { return PlayerStore.Instance; } }
        private static bool Active(Component c) { return c != null && c.gameObject.activeInHierarchy; }
        private static T Transit<T>(string name) { return (T)typeof(TransitUI).GetField(name, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null); }
        private static CustomUIWindow LocationPanel { get { return (CustomUIWindow)typeof(MapUIManager).GetField("locationPanel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(Map); } }
        private static Component LocationRoot
        {
            get
            {
                if (Map == null || Map.Current == null) return null;
                var native = Map.Current.PanelObject;
                if (native != null && native.activeInHierarchy) return native.transform;
                var panel = LocationPanel;
                return panel != null && panel.IsVisible ? panel.root.transform : null;
            }
        }
        private static void Check()
        {
            if (Map == null || Map.IsInTransit || Store.cinematicMode || Store.lockAllFlag > 0 || Interactable.isPaused)
                throw new InvalidOperationException("afterhours_transition_or_world_locked");
        }
        private static void Outside(string id = null)
        {
            Check();
            if (!ModHelper.IsOutsideStore() || (id != null && ModHelper.GetCurrentAfterhourLocationId() != id))
                throw new InvalidOperationException("required_afterhours_location_not_active");
        }
        private Button Ready(Button b)
        {
            if (!Active(b) || !b.IsInteractable() || !reachable(b))
                throw new InvalidOperationException("native_afterhours_button_not_reachable");
            return b;
        }
        private Button NamedButton(Component root, string label)
        {
            var buttons = root == null ? new Button[0] : root.GetComponentsInChildren<Button>()
                .Where(b => b.GetComponentsInChildren<TMP_Text>().Any(t => Active(t) && t.text == label)).ToArray();
            if (buttons.Length != 1) throw new InvalidOperationException("native_afterhours_button_not_unique");
            return Ready(buttons[0]);
        }
        private static string UI(string key) { return LocHelper.GetLocalizedUI(key, new object[0]); }
        private Button LocationButton(string nativeMethod, string fallbackKey)
        {
            var root = LocationRoot;
            if (root == null) throw new InvalidOperationException("native_location_panel_not_open");
            var buttons = root.GetComponentsInChildren<Button>().Where(b => Active(b) &&
                Enumerable.Range(0, b.onClick.GetPersistentEventCount()).Any(i => b.onClick.GetPersistentMethodName(i) == nativeMethod)).ToArray();
            return buttons.Length == 1 ? Ready(buttons[0]) : NamedButton(root, UI(fallbackKey));
        }
        private void CancelQuote() { quoteId = quoteKind = quoteTarget = quoteSignature = null; }
        private string Bind(string kind, string target, string signature)
        { quoteId = Guid.NewGuid().ToString("N"); quoteKind = kind; quoteTarget = target; quoteSignature = signature; return quoteId; }
        private void Consume(JObject args, string kind, string target, string signature)
        {
            if (quoteId == null || (string)args["quote_id"] != quoteId || quoteKind != kind || quoteTarget != target)
                throw new InvalidOperationException("fresh_afterhours_single_use_quote_required");
            if (signature != quoteSignature) { CancelQuote(); throw new InvalidOperationException("afterhours_quote_changed_reselect"); }
            CancelQuote();
        }
        private JObject Container(GameInventory inventory)
        {
            if (inventory == null) return null;
            return new JObject { ["container_id"] = items.ContainerIdentity(inventory),
                ["items"] = new JArray(inventory.childItems.Where(GeneralHelper.IsItemEffectivelyOwned).Select(Item)) };
        }
        private JObject Item(GameItem item)
        { return new JObject { ["item_id"] = items.Identity(item), ["label"] = item.GetDisplayName(true), ["count"] = item.unitCount }; }
        private string GroundSignature()
        { return string.Join("|", Entry.afterhourInventory.childItems.Select(i => items.Identity(i) + ":" + i.unitCount).OrderBy(s => s)); }
        private static HashSet<GameItem> OutsideGoods()
        {
            return new HashSet<GameItem>(Entry.GetAllAfterhourOwnedItems().Concat(Entry.afterhourInventory.childItems)
                .Concat(Entry.frontInvinvElement.childItems).Concat(Entry.backInvinvElement.childItems)
                .Where(GeneralHelper.IsItemEffectivelyOwned));
        }
        private string TravelSignature(AfterhourLocation location)
        { return location.Id + ":" + StoreStation.Instance.dayCounter + ":" + Store.visitLeftTonight + ":" + TransitUI.Root.GetInstanceID() + ":" + (Entry.selectedBackpack == null ? "none" : items.Identity(Entry.selectedBackpack)) + ":" + location.IsAvailable(); }
        private static CommissaryElement[] Products()
        {
            var ui = CommissaryUIManager.Instance;
            return ui == null || !ui.panel.activeInHierarchy ? new CommissaryElement[0] : ui.panel.GetComponentsInChildren<CommissaryElement>().Where(Active).ToArray();
        }
        private IEnumerable<GameItem> BagChoices()
        {
            if (!bagPending || ModHelper.IsOutsideStore() || TransitUI.IsOpen ||
                !(Entry.responseWindow.IsVisible() || Entry.responseWindowClosable.IsVisible())) return new GameItem[0];
            return Entry.choices.Select(c => c.Item1).Where(i => items.Find(i) != null &&
                (i.parentInventory == Entry.responseInventory || i.parentInventory == Entry.responseInventoryClosable));
        }
        private string ProductSignature(CommissaryElement product)
        {
            var row = Store.commissaryData.GetItemData(product.id);
            return StoreStation.Instance.dayCounter + ":" + product.GetInstanceID() + ":" + row.price + ":" + row.StockCount + ":" + Store.commissaryData.redeemedCredit;
        }
        internal JObject Capture()
        {
            var cards = new JArray(); bool mapOpen = TransitUI.IsOpen;
            if (mapOpen)
                foreach (var card in Transit<List<TransitCardView>>("cards").Where(Active))
                    cards.Add(new JObject { ["location_id"] = card.location.Id, ["title"] = card.location.GetTitle(),
                        ["available"] = card.available && card.location.IsAvailable(), ["selected"] = Transit<AfterhourLocation>("selected") == card.location,
                        ["displayed_texts"] = BusinessAccess.Texts(card) });
            var door = UnityEngine.Object.FindObjectOfType<StoreDoor>();
            var panel = Map == null ? null : LocationPanel;
            var shop = new JArray();
            foreach (var product in Products())
                shop.Add(new JObject { ["product_id"] = product.id, ["name"] = product.productName.text,
                    ["price_text"] = product.price.text, ["stock_text"] = product.stock.text,
                    ["price"] = Store.commissaryData.GetItemData(product.id).price,
                    ["stock"] = Store.commissaryData.GetItemData(product.id).StockCount,
                    ["can_buy"] = product.buyButton.IsInteractable() && CommissaryUIManager.CanBuy(product.id) });
            bool outside = ModHelper.IsOutsideStore();
            if (!mapOpen && quoteKind == "travel" || Products().Length == 0 && quoteKind == "commissary") CancelQuote();
            return new JObject { ["outside"] = outside, ["location_id"] = ModHelper.GetCurrentAfterhourLocationId(),
                ["in_transit"] = Map != null && Map.IsInTransit, ["visits_left_tonight"] = Store.visitLeftTonight,
                ["door_text"] = door == null ? null : door.GetTooltip(), ["map_open"] = mapOpen,
                ["locations"] = cards, ["map_texts"] = mapOpen ? BusinessAccess.Texts(TransitUI.Root.transform) : new JArray(),
                ["selected_backpack"] = Entry.selectedBackpack == null ? null : Item(Entry.selectedBackpack),
                ["bag_choices"] = new JArray(BagChoices().Select(i => { var row = Item(i); row["can_choose"] = i.MayActivateSlotItem() && i.CanActivateSlotItem(); return row; })),
                ["ground"] = outside ? Container(Entry.afterhourInventory) : null,
                ["pocket_left"] = outside ? Container(Entry.afterhourPocketSlotInvLeft) : null,
                ["pocket_backpack"] = outside ? Container(Entry.afterhourPocketSlotInvBackpack) : null,
                ["pocket_right"] = outside ? Container(Entry.afterhourPocketSlotInvRight) : null,
                ["location_texts"] = BusinessAccess.Texts(LocationRoot),
                ["scavenging"] = outside && ModHelper.GetCurrentAfterhourLocationId() == AfterhourLocation.DUMPING_GROUND ?
                    new JObject { ["attempts_left"] = ScavHelper.GetScavTimeLeft(), ["can_search"] = ScavHelper.CanScavenge(),
                        ["texts"] = BusinessAccess.Texts(LocationRoot),
                        ["fresh_wound"] = Store.healthData.isWoundedFresh } : null,
                ["commissary"] = new JObject { ["open"] = shop.Count > 0, ["products"] = shop,
                    ["balance"] = Store.commissaryData.redeemedCredit,
                    ["balance_text"] = shop.Count > 0 ? CommissaryUIManager.Instance.redeemedCredit.text : null },
                ["return_confirmation"] = ReturnConfirmation(),
                ["departure_confirmation"] = DepartureConfirmation(),
                ["source"] = "official_afterhour_state_and_current_native_cards_panels_and_owned_inventory; no_future_rolls_or_hidden_item_truth" };
        }
        internal JObject Open()
        {
            Check();
            if (ModHelper.IsOutsideStore() || TransitUI.IsOpen || !Store.isAfterhoursIntroduced || (int)Store.storeState != 0 || Store.visitLeftTonight <= 0 ||
                HealthData.IsSeriouslyWounded() || StartingPerkContent.IsAgoraphobiaResting() || StoreStation.Instance.storeEventManager.IsEventActive("crackdown"))
                throw new InvalidOperationException("native_afterhours_door_unavailable");
            var door = UnityEngine.Object.FindObjectOfType<StoreDoor>();
            var control = door == null ? null : door.GetComponent<Interactable>();
            if (!Active(door) || control == null || !control.isAvailable || !reachable(door))
                throw new InvalidOperationException("native_afterhours_door_not_reachable");
            if (Map.confirmationPanel.activeInHierarchy) throw new InvalidOperationException("resolve_existing_native_departure_confirmation_first");
            CancelQuote(); departureId = null; OperationBoundary.Touch(); door.OnClick(); bagPending = true;
            if (Map.confirmationPanel.activeInHierarchy)
            {
                departureId = Guid.NewGuid().ToString("N"); departureDay = StoreStation.Instance.dayCounter;
                departureFrame = Time.frameCount; departureText = null;
            }
            return new JObject { ["status"] = "invoked", ["departure_confirmation"] = DepartureConfirmation(),
                ["next"] = "resolve_native_departure_warning_if_present_then_select_current_backpack_response_choice" };
        }
        private JObject DepartureConfirmation()
        {
            bool scope = departureId != null && Map.confirmationPanel.activeInHierarchy &&
                !ModHelper.IsOutsideStore() && departureDay == StoreStation.Instance.dayCounter;
            // LocTMP replaces the prefab's English text on the following native update.
            // Only offer a confirmation after that update; subsequent text changes require a fresh id.
            bool pending = scope && Time.frameCount > departureFrame + 1;
            if (pending)
            {
                string text = BusinessAccess.Texts(Map.confirmationPanel.transform).ToString();
                if (departureText != null && departureText != text) departureId = Guid.NewGuid().ToString("N");
                departureText = text;
            }
            return new JObject { ["pending"] = pending, ["confirmation_id"] = pending ? departureId : null,
                ["awaiting_native_panel"] = scope && !pending,
                ["texts"] = pending ? BusinessAccess.Texts(Map.confirmationPanel.transform) : new JArray() };
        }
        internal JObject ConfirmDeparture(JObject args)
        {
            if ((bool)DepartureConfirmation()["pending"] != true || (string)args["confirmation_id"] != departureId || args["accept"]?.Type != JTokenType.Boolean)
                throw new InvalidOperationException("departure_confirmation_changed_or_explicit_accept_required");
            var buttons = Map.confirmationPanel.GetComponentsInChildren<Button>().Where(Active).ToArray();
            var yes = buttons.SingleOrDefault(b => Enumerable.Range(0, b.onClick.GetPersistentEventCount()).Any(i => b.onClick.GetPersistentMethodName(i) == "OnGoOutsideConfirm"));
            if (yes == null || buttons.Length != 2) throw new InvalidOperationException("native_departure_buttons_not_unique");
            bool accept = (bool)args["accept"]; var button = Ready(accept ? yes : buttons.Single(b => b != yes));
            departureId = null; bagPending = accept; OperationBoundary.Touch(); button.onClick.Invoke();
            return new JObject { ["status"] = "invoked", ["accepted"] = accept, ["next"] = accept ? "select_current_native_backpack_choice" : "departure_cancelled" };
        }
        internal JObject ChooseBag(JObject args)
        {
            var choice = BagChoices().SingleOrDefault(i => items.Identity(i) == (string)args["choice_id"]);
            if (choice == null || !choice.MayActivateSlotItem() || !choice.CanActivateSlotItem())
                throw new InvalidOperationException("native_backpack_choice_unavailable");
            var element = choice as GameItemElement;
            if (element == null || !reachable(element.handler)) throw new InvalidOperationException("native_backpack_choice_not_reachable");
            bagPending = false; OperationBoundary.Touch(); choice.ActivateSlotItem();
            return new JObject { ["status"] = "invoked", ["next"] = "wait_for_native_transit_map" };
        }
        internal JObject CloseMap()
        {
            Check(); if (!TransitUI.IsOpen) throw new InvalidOperationException("transit_map_not_open");
            var frame = Transit<TransitFrame>("frame"); var b = Ready(frame.closeButton);
            CancelQuote(); OperationBoundary.Touch(); b.onClick.Invoke();
            return new JObject { ["status"] = "invoked", ["visits_left_tonight"] = Store.visitLeftTonight };
        }
        internal JObject Select(JObject args)
        {
            Check(); if (!TransitUI.IsOpen) throw new InvalidOperationException("transit_map_not_open");
            string id = (string)args["location_id"];
            var card = Transit<List<TransitCardView>>("cards").SingleOrDefault(c => Active(c) && c.location.Id == id);
            if (card == null) throw new InvalidOperationException("location_not_on_current_native_map_page");
            if (!card.available || !card.location.IsAvailable()) throw new InvalidOperationException("native_location_unavailable");
            if (!reachable(card)) throw new InvalidOperationException("native_location_card_not_reachable");
            OperationBoundary.Touch(); TransitUI.Select(card.location);
            string quote = Bind("travel", id, TravelSignature(card.location));
            var result = Capture(); result["quote_id"] = quote; return result;
        }
        internal Func<JObject> Travel(JObject args)
        {
            Check(); if (!TransitUI.IsOpen || ModHelper.IsOutsideStore() || Store.visitLeftTonight <= 0)
                throw new InvalidOperationException("native_travel_unavailable");
            var selected = Transit<AfterhourLocation>("selected");
            if (selected == null || selected.Id != (string)args["location_id"] || !selected.IsAvailable())
                throw new InvalidOperationException("native_selected_location_changed");
            var button = Ready(Transit<TransitFrame>("frame").travelButton);
            string id = selected.Id; int visits = ModHelper.GetAfterhourVisits(id), left = Store.visitLeftTonight;
            Consume(args, "travel", id, TravelSignature(selected));
            OperationBoundary.Touch(); button.onClick.Invoke();
            return () => !Map.IsInTransit && ModHelper.IsOutsideStore() && ModHelper.GetCurrentAfterhourLocationId() == id ?
                new JObject { ["status"] = ModHelper.GetAfterhourVisits(id) == visits + 1 && Store.visitLeftTonight == left ? "completed" : "outcome_unknown",
                    ["verified"] = ModHelper.GetAfterhourVisits(id) == visits + 1 && Store.visitLeftTonight == left,
                    ["location_id"] = id, ["visits_before"] = visits, ["visits_after"] = ModHelper.GetAfterhourVisits(id),
                    ["visits_left_tonight"] = Store.visitLeftTonight, ["source"] = "native_travel_button_and_official_current_location_visit_state" } : null;
        }
        private JObject ReturnConfirmation()
        {
            var ui = GenericConfirmationUIManager.Instance;
            bool pending = returnId != null && ui != null && ui.panel.activeInHierarchy && returnLocation == ModHelper.GetCurrentAfterhourLocationId() && returnBody == ui.bodyTMP.text;
            return new JObject { ["pending"] = pending, ["confirmation_id"] = pending ? returnId : null,
                ["text"] = pending ? ui.bodyTMP.text : null, ["ground_signature"] = pending ? returnGround : null,
                ["confirm_label"] = pending ? ui.confirmButtonTMP.text : null, ["cancel_label"] = pending ? ui.cancelButtonTMP.text : null };
        }
        internal Func<JObject> Return()
        {
            Outside();
            var generic = GenericConfirmationUIManager.Instance;
            if (generic.panel.activeInHierarchy) throw new InvalidOperationException("resolve_existing_native_confirmation_first");
            if (LocationRoot == null) throw new InvalidOperationException("native_location_panel_not_open");
            string id = ModHelper.GetCurrentAfterhourLocationId(); string ground = GroundSignature(); int left = Store.visitLeftTonight;
            string method = id == AfterhourLocation.DUMPING_GROUND ? "LeaveScavenging" : id == AfterhourLocation.COMMISSARY ? "LeaveCommissary" : "LeaveUpgradeMerchant";
            var button = LocationButton(method, "afterhour_return_action");
            CancelQuote(); returnId = null; OperationBoundary.Touch(); button.onClick.Invoke();
            if (generic.panel.activeInHierarchy)
            {
                returnId = Guid.NewGuid().ToString("N"); returnLocation = id; returnGround = ground; returnBody = generic.bodyTMP.text; returnVisits = left;
                return () => new JObject { ["status"] = "invoked", ["return_confirmation"] = ReturnConfirmation(),
                    ["next"] = "confirm_or_cancel_exact_native_return_warning; belongings_not_yet_returned" };
            }
            return ReturnPoll(id, left);
        }
        internal Func<JObject> ConfirmReturn(JObject args)
        {
            if ((bool)ReturnConfirmation()["pending"] != true || (string)args["confirmation_id"] != returnId || returnGround != GroundSignature() || Store.visitLeftTonight != returnVisits || args["accept"]?.Type != JTokenType.Boolean)
                throw new InvalidOperationException("return_confirmation_changed_or_expired");
            var ui = GenericConfirmationUIManager.Instance; bool accept = (bool?)args["accept"] == true;
            var b = Ready((accept ? ui.confirmButton : ui.cancelButton).GetComponent<Button>());
            string id = returnLocation; returnId = null; OperationBoundary.Touch(); b.onClick.Invoke();
            return accept ? ReturnPoll(id, returnVisits) : (Func<JObject>)(() => new JObject { ["cancelled"] = true, ["outside"] = ModHelper.IsOutsideStore() });
        }
        private Func<JObject> ReturnPoll(string id, int left)
        {
            return () => !Map.IsInTransit && !ModHelper.IsOutsideStore() && !Store.cinematicMode ?
                new JObject { ["status"] = Store.visitLeftTonight == left - 1 ? "completed" : "outcome_unknown",
                    ["verified"] = Store.visitLeftTonight == left - 1, ["returned_from"] = id, ["visits_left_tonight"] = Store.visitLeftTonight,
                    ["source"] = "native_shared_return_finished; inspect_owned_inventory_for_exact_delivery" } : null;
        }
        internal JObject CommissaryOpen()
        {
            Outside(AfterhourLocation.COMMISSARY);
            var b = LocationButton("CommissaryTradeButton", "afterhour_trade_action");
            OperationBoundary.Touch(); b.onClick.Invoke(); return new JObject { ["status"] = "invoked" };
        }
        internal JObject CommissaryClose()
        {
            Outside(AfterhourLocation.COMMISSARY);
            if (Products().Length == 0) throw new InvalidOperationException("commissary_shop_not_open");
            CancelQuote(); OperationBoundary.Touch(); CommissaryUIManager.Instance.CloseUI(); return Capture();
        }
        internal JObject SelectProduct(JObject args)
        {
            Outside(AfterhourLocation.COMMISSARY);
            var product = Products().SingleOrDefault(p => p.id == (string)args["product_id"]);
            if (product == null) throw new InvalidOperationException("product_not_in_active_commissary_UI");
            string quote = Bind("commissary", product.id, ProductSignature(product));
            var result = Capture(); result["quote_id"] = quote; return result;
        }
        internal JObject Buy(JObject args)
        {
            Outside(AfterhourLocation.COMMISSARY);
            var p = Products().SingleOrDefault(x => x.id == (string)args["product_id"]);
            if (p == null) throw new InvalidOperationException("product_not_in_active_commissary_UI");
            var button = Ready(p.buyButton); var stock = Store.commissaryData.GetItemData(p.id);
            if (!CommissaryUIManager.CanBuy(p.id)) throw new InvalidOperationException("commissary_balance_or_stock_insufficient");
            int balance = Store.commissaryData.redeemedCredit, count = stock.StockCount, price = stock.price, cash = Store.GetCash();
            var before = OutsideGoods(); Consume(args, "commissary", p.id, ProductSignature(p));
            OperationBoundary.Touch(); button.onClick.Invoke();
            var added = OutsideGoods().Where(i => !before.Contains(i)).ToArray();
            bool verified = Store.commissaryData.redeemedCredit == balance - price && stock.StockCount == count - 1 && Store.GetCash() == cash && added.Length == 1;
            return new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                ["product_id"] = p.id, ["balance_before"] = balance, ["balance_after"] = Store.commissaryData.redeemedCredit,
                ["price"] = price, ["stock_before"] = count, ["stock_after"] = stock.StockCount, ["cash_before"] = cash, ["cash_after"] = Store.GetCash(),
                ["delivered_items"] = new JArray(added.Select(Item)), ["source"] = "native_CommissaryElement_buy_button_and_owned_delivery_reconciliation" };
        }
        internal JObject Redeem(JObject args)
        {
            Outside(AfterhourLocation.COMMISSARY);
            if (Products().Length == 0 || args["expected_balance"] == null || (int)args["expected_balance"] != Store.commissaryData.redeemedCredit)
                throw new InvalidOperationException("open_commissary_and_supply_current_balance");
            // This is the player's native Redeem All action. Counterfeit detection stays inside
            // the original action; it is never projected as item knowledge by this adapter.
            var ui = CommissaryUIManager.Instance;
            var all = ui.panel.GetComponentsInChildren<Button>().Where(b => Active(b) && b.onClick.GetPersistentEventCount() > 0 &&
                Enumerable.Range(0, b.onClick.GetPersistentEventCount()).Any(i => b.onClick.GetPersistentMethodName(i) == "OnRedeemAllButtonClick")).ToArray();
            if (all.Length != 1) throw new InvalidOperationException("native_redeem_button_not_unique");
            var button = Ready(all[0]); int balance = Store.commissaryData.redeemedCredit, cash = Store.GetCash();
            CancelQuote(); OperationBoundary.Touch(); button.onClick.Invoke();
            return new JObject { ["balance_before"] = balance, ["balance_after"] = Store.commissaryData.redeemedCredit,
                ["redeemed_amount"] = Store.commissaryData.redeemedCredit - balance, ["cash_unchanged"] = Store.GetCash() == cash,
                ["source"] = "native_redeem_all_callback; zero_delta_does_not_identify_ticket_authenticity" };
        }
        internal JObject Scavenge(JObject args)
        {
            Outside(AfterhourLocation.DUMPING_GROUND);
            if (args["expected_attempts"] == null || (int)args["expected_attempts"] != ScavHelper.GetScavTimeLeft())
                throw new InvalidOperationException("scavenging_attempts_changed_reobserve");
            if (!ScavHelper.CanScavenge()) throw new InvalidOperationException("native_scavenging_unavailable");
            var b = LocationButton("ScavengeButtonClick", "afterhour_scavenge_action");
            int left = ScavHelper.GetScavTimeLeft(); var before = OutsideGoods(); int wound = Store.healthData.woundState;
            OperationBoundary.Touch(); b.onClick.Invoke();
            bool verified = ScavHelper.GetScavTimeLeft() == left - 1;
            return new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                ["attempts_before"] = left, ["attempts_after"] = ScavHelper.GetScavTimeLeft(),
                ["fresh_wound"] = Store.healthData.isWoundedFresh, ["wound_changed"] = Store.healthData.woundState != wound,
                ["found_items"] = new JArray(OutsideGoods().Where(i => !before.Contains(i)).Select(Item)),
                ["next"] = "inspect_current_result_and_pack_desired_items; do_not_predict_or_replay_random_search",
                ["source"] = "native_scavenge_button_and_observed_attempt_result" };
        }
        internal JObject PrepareStamps()
        {
            Check();
            if (ModHelper.IsOutsideStore() || TransitUI.IsOpen) throw new InvalidOperationException("prepare_test_stamps_inside_store");
            OperationBoundary.Touch();
            var stamps = new[] { PreBuiltItemHelper.CreateRealStamp(160), PreBuiltItemHelper.CreateFakeStamp() };
            foreach (var stamp in stamps) ModHelper.MoveItemToInventory(ModHelper.SetItemOwnerShip(stamp, true));
            if (stamps.Any(i => i.parentInventory == null)) throw new InvalidOperationException("test_stamp_delivery_incomplete_inspect_before_retry");
            return new JObject { ["development_fixture"] = true, ["count"] = 2,
                ["factories"] = new JArray("CreateRealStamp(160)", "CreateFakeStamp"), ["items"] = new JArray(stamps.Select(Item)),
                ["player_knowledge_granted"] = false, ["next"] = "actual_tool_inspection_or_native_redeem; do_not_project_fixture_truth_as_normal_knowledge" };
        }
    }
}
