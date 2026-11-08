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
    // Official runtime query + native UI callback adapter for REV12. Never call Unlock directly.
    internal sealed class NetworkAccess
    {
        private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
        private static object UI(string name) { return typeof(WildNetworkUI).GetField(name, Static).GetValue(null); }
        private static WildNetworkFrame Frame { get { return UI("frame") as WildNetworkFrame; } }
        private string quoteId;
        private JObject quote;
        private NetworkUpgrade quotedUpgrade;
        private WildNetworkFrame quotedFrame;
        private int eventSequence;
        private string lastEvent;
        private readonly ItemSurface items;
        internal NetworkAccess(ItemSurface surface) { items = surface; }
        internal void Unlocked(string id) { eventSequence++; lastEvent = id; }
        private void CancelQuote() { quoteId = null; quote = null; quotedUpgrade = null; quotedFrame = null; }
        private static void RequireOpen()
        {
            if (!WildNetworkUI.IsOpen || Frame == null || !Frame.gameObject.activeInHierarchy)
                throw new InvalidOperationException("open_network_through_native_card_or_phone_first");
        }
        private static IEnumerable<WildNetworkSlot> Slots()
        {
            return Frame.gridContent.GetComponentsInChildren<WildNetworkSlot>()
                .Where(slot => slot.gameObject.activeInHierarchy);
        }
        private static Button[] Tabs()
        { return Frame.tabBar.GetComponentsInChildren<Button>().Where(b => b.gameObject.activeInHierarchy).ToArray(); }
        private static NetworkUpgrade Resolve(string id)
        {
            RequireOpen();
            if (String.IsNullOrEmpty(id) || !Slots().Any(s => s.id == id))
                throw new InvalidOperationException("upgrade_not_in_current_native_tab");
            var upgrade = ModHelper.GetNetworkUpgrade(id);
            if (upgrade == null) throw new InvalidOperationException("upgrade_no_longer_available");
            return upgrade;
        }
        private static string Text(TMP_Text text) { return text != null && text.gameObject.activeInHierarchy ? text.text : null; }
        private static JObject Premise(NetworkUpgrade upgrade)
        {
            var store = PlayerStore.Instance;
            return new JObject { ["upgrade_id"] = upgrade.id, ["cost"] = upgrade.GetCost(),
                ["cash"] = store.playerCash, ["favor"] = store.wildFavor,
                ["unlocked"] = ModHelper.IsNetworkUpgradeUnlocked(upgrade.id),
                ["ready"] = upgrade.IsReady(), ["prerequisites_met"] = upgrade.IsHavePrerequisite(),
                ["cooldown_remaining"] = upgrade.cooldownCurrent, ["day"] = StoreStation.Instance.dayCounter };
        }
        private static JObject Permits()
        {
            return new JObject { ["source"] = "native_current_player_permit_entitlements_PermitHelper",
                ["firearm_i"] = PermitHelper.IsGunPermitI(), ["firearm_ii"] = PermitHelper.IsGunPermitII(),
                ["firearm_iii"] = PermitHelper.IsGunPermitIII(),
                ["semantics"] = "currently_held_entitlement_separate_from_network_purchase_and_future_issue_requirements" };
        }
        internal JObject Capture()
        {
            if (!WildNetworkUI.IsOpen || Frame == null)
            { CancelQuote(); return new JObject { ["available"] = false, ["reason"] = "open_native_network_UI", ["phone"] = Phone(), ["permits"] = Permits() }; }
            var frame = Frame; string selected = UI("selectedId") as string;
            var rows = new JArray();
            foreach (var slot in Slots())
            {
                string id = slot.id; var u = ModHelper.GetNetworkUpgrade(id);
                if (u == null || rows.OfType<JObject>().Any(r => (string)r["upgrade_id"] == id)) continue;
                rows.Add(new JObject { ["upgrade_id"] = id, ["title"] = u.GetLocalizedTitle(),
                    ["category"] = u.GetLocalizedSubtitle(), ["cost"] = u.GetCost(),
                    ["unlocked"] = ModHelper.IsNetworkUpgradeUnlocked(id), ["selected"] = id == selected,
                    ["repeatable"] = u.isRepeatable, ["prerequisites_met"] = u.IsHavePrerequisite(),
                    ["ready"] = u.IsReady(), ["cooldown_remaining"] = u.cooldownCurrent,
                    ["affordable"] = (long)u.GetCost() <= (long)PlayerStore.Instance.playerCash + PlayerStore.Instance.wildFavor });
            }
            var tabs = new JArray(); int index = 0;
            foreach (var tab in Tabs())
                tabs.Add(new JObject { ["index"] = index++, ["label"] = Text(tab.GetComponentInChildren<TMP_Text>()) });
            var detail = new JObject { ["upgrade_id"] = selected, ["title"] = Text(frame.infoTitle),
                ["category"] = Text(frame.infoSubtitle), ["description"] = Text(frame.infoDescription),
                ["cooldown_text"] = Text(frame.infoCooldown), ["message"] = Text(frame.infoMessage),
                ["price_text"] = Text(frame.usePrice), ["can_purchase"] = frame.useButton != null &&
                    frame.useButton.gameObject.activeInHierarchy && frame.useButton.IsInteractable() };
            bool quoteCurrent = quote != null && quotedFrame == frame && selected == (string)quote["upgrade_id"] &&
                JObject.DeepEquals(quote, Premise(quotedUpgrade));
            return new JObject { ["available"] = true, ["source"] = "current_native_network_tab_slots_and_selected_detail",
                ["tab_index"] = (int)UI("currentTab"), ["tabs"] = tabs, ["upgrades"] = rows,
                ["selected"] = detail, ["cash"] = PlayerStore.Instance.playerCash, ["favor"] = PlayerStore.Instance.wildFavor,
                ["cash_text"] = Text(frame.fundsValue), ["favor_text"] = Text(frame.favorValue),
                ["quote_id"] = quoteCurrent ? quoteId : null,
                ["quote"] = quoteCurrent ? quote.DeepClone() : null,
                ["phone"] = Phone(), ["permits"] = Permits(), ["payment_order"] = "native_favor_first_then_cash", ["hidden_definitions_read"] = false };
        }
        private static JObject Phone()
        {
            var phone = PhoneUIManager.Instance;
            bool open = phone != null && phone.phonePanel != null && phone.phonePanel.activeInHierarchy;
            return new JObject { ["open"] = open, ["contacts"] = !open ? new JArray() :
                new JArray(phone.phonePanel.GetComponentsInChildren<ContactElement>().Where(c => c.gameObject.activeInHierarchy)
                .Select(c => new JObject { ["number"] = c.number, ["title"] = Text(c.titleTMP), ["status"] = Text(c.statusTMP) })),
                ["status_text"] = open ? Text(phone.statusDisplay) : null, ["number_display"] = open ? Text(phone.numberDisplay) : null };
        }
        internal JObject Dial(JObject args)
        {
            var phone = PhoneUIManager.Instance; long number = (long?)args["number"] ?? -1;
            if (phone == null || phone.phonePanel == null || !phone.phonePanel.activeInHierarchy)
                throw new InvalidOperationException("open_native_phone_first");
            if ((bool)typeof(PhoneUIManager).GetField("isTalking", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(phone) ||
                (bool)typeof(PhoneUIManager).GetField("isCalling", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(phone))
                throw new InvalidOperationException("phone_call_already_in_progress");
            var contact = phone.phonePanel.GetComponentsInChildren<ContactElement>()
                .SingleOrDefault(c => c.gameObject.activeInHierarchy && c.number == number);
            string cardId = (string)args["card_item_id"];
            if (cardId != null)
            {
                var card = items.Resolve(cardId, (string)args["card_item_token"]);
                if (card.identifier != "joe_card" || !items.StoredItems.Any(p => System.Object.ReferenceEquals(p.Key, card)) ||
                    PaperUIManager.Instance == null || !PaperUIManager.Instance.JoeWildBusinessCard.activeInHierarchy)
                    throw new InvalidOperationException("read_owned_Joe_card_before_dialling");
                if (number != StorePhoneClient.WILD_CLIENT_NUMBER) throw new InvalidOperationException("number_does_not_match_card");
                if (!PhoneUIManager.WillAnswerCall(number)) throw new InvalidOperationException("native_phone_contact_unavailable");
                OperationBoundary.Touch(); phone.AutoCall(number);
                return new JObject { ["status"] = "invoked", ["number"] = number, ["source"] = "native_AutoCall_for_open_owned_Joe_card",
                    ["next"] = "wait_and_choose_native_displayed_dialogue_option" };
            }
            Vector2 point;
            var button = contact == null ? null : contact.GetComponentInChildren<Button>();
            if (button == null || !button.IsInteractable() || !WindowSurface.Point(button, false, out point))
                throw new InvalidOperationException("contact_not_currently_reachable_in_phonebook");
            OperationBoundary.Touch(); contact.OnQuickDial();
            return new JObject { ["status"] = "invoked", ["number"] = number, ["phone"] = Phone(),
                ["next"] = "wait_for_native_dialogue_then_choose_displayed_option" };
        }
        internal JObject PhoneControl(JObject args)
        {
            var phone = PhoneUIManager.Instance;
            if (phone == null) throw new InvalidOperationException("native_phone_unavailable");
            if (PlayerStore.Instance.cinematicMode || PlayerStore.Instance.lockAllFlag > 0 || Interactable.isPaused)
                throw new InvalidOperationException("native_world_interaction_blocked");
            bool open = (bool?)args["open"] ?? true;
            if (open)
            {
                var world = UnityEngine.Object.FindObjectsOfType<StorePhoneObject>().FirstOrDefault(p => p.gameObject.activeInHierarchy);
                if (world == null) throw new InvalidOperationException("native_phone_object_unavailable");
                var interactable = world.GetComponent<Interactable>();
                if (interactable != null && !interactable.isAvailable) throw new InvalidOperationException("native_phone_interaction_unavailable");
                if (!phone.phonePanel.activeInHierarchy) { OperationBoundary.Touch(); world.OnClick(); }
            }
            else if (phone.phonePanel.activeInHierarchy) { OperationBoundary.Touch(); phone.CloseUI(); }
            return Phone();
        }
        internal JObject Tab(JObject args)
        {
            RequireOpen(); int index = (int?)args["index"] ?? -1;
            var tabs = Tabs();
            if (index < 0 || index >= tabs.Length) throw new ArgumentException("unknown_native_tab");
            var button = tabs[index]; Vector2 point;
            if (button == null || !button.IsInteractable() || !WindowSurface.Point(button, false, out point))
                throw new InvalidOperationException("native_tab_unreachable");
            CancelQuote(); OperationBoundary.Touch(); button.onClick.Invoke();
            return Capture();
        }
        internal JObject Select(JObject args)
        {
            var upgrade = Resolve((string)args["upgrade_id"]);
            // Slot hit validation preserves cover/modal restrictions, without simulating a click.
            var slot = Slots().First(s => s.id == upgrade.id); Vector2 point;
            var icon = slot;
            var rect = slot.transform as RectTransform;
            var scroll = Frame.scroll;
            // The original grid is scrollable. Bring the requested existing slot into view.
            if (!WindowSurface.Point(icon, false, out point) && rect != null && scroll != null)
            {
                Vector2 oldPosition = scroll.content.anchoredPosition;
                float max = Math.Max(0, scroll.content.rect.height - scroll.viewport.rect.height);
                Vector3 inContent = scroll.content.InverseTransformPoint(rect.TransformPoint(Vector3.zero));
                float y = Math.Max(0, Math.Min(max, -inContent.y - 40));
                OperationBoundary.Touch(); scroll.content.anchoredPosition = new Vector2(oldPosition.x, y);
                Canvas.ForceUpdateCanvases();
            }
            if (!WindowSurface.Point(icon, false, out point)) throw new InvalidOperationException("native_slot_unreachable");
            CancelQuote(); OperationBoundary.Touch();
            slot.onClick(upgrade.id);
            quotedFrame = Frame; quotedUpgrade = upgrade; quote = Premise(upgrade); quoteId = Guid.NewGuid().ToString("N");
            return Capture();
        }
        internal JObject Purchase(JObject args)
        {
            var upgrade = Resolve((string)args["upgrade_id"]);
            string id = (string)args["quote_id"];
            if (String.IsNullOrEmpty(id) || id != quoteId || quote == null || quotedFrame != Frame ||
                !System.Object.ReferenceEquals(upgrade, quotedUpgrade) || (UI("selectedId") as string) != upgrade.id)
                throw new InvalidOperationException("fresh_selected_single_use_quote_required");
            if (!JObject.DeepEquals(quote, Premise(upgrade))) throw new InvalidOperationException("network_quote_changed_reselect");
            if (upgrade.IsUnlocked()) throw new InvalidOperationException("network_upgrade_already_unlocked");
            if (!upgrade.IsHavePrerequisite()) throw new InvalidOperationException("network_prerequisites_not_met");
            if (!upgrade.IsReady()) throw new InvalidOperationException("network_upgrade_not_ready_or_cooldown");
            long cost = upgrade.GetCost(); var store = PlayerStore.Instance;
            if (cost < 0 || cost > (long)store.playerCash + store.wildFavor) throw new InvalidOperationException("network_insufficient_funds");
            var button = Frame.useButton; Vector2 point;
            if (button == null || !button.gameObject.activeInHierarchy || !button.IsInteractable() || !WindowSurface.Point(button, false, out point))
                throw new InvalidOperationException("native_network_payment_button_unavailable");
            int cash = store.playerCash, favor = store.wildFavor, sequence = eventSequence;
            long favorSpent = Math.Min(favor, cost), cashSpent = cost - favorSpent;
            string usedQuote = quoteId; CancelQuote();
            // Consume before invoking. Any subsequent error is unknown, and can never reuse this quote.
            OperationBoundary.Touch(); button.onClick.Invoke();
            bool verified = eventSequence == sequence + 1 && lastEvent == upgrade.id &&
                cash - store.playerCash == cashSpent && store.wildFavor == favor - favorSpent &&
                (upgrade.IsUnlocked() || upgrade.cooldownCurrent > 0);
            return new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                ["upgrade_id"] = upgrade.id, ["quote_id"] = usedQuote, ["cash_before"] = cash, ["cash_after"] = store.playerCash,
                ["favor_before"] = favor, ["favor_after"] = store.wildFavor, ["cash_spent"] = cashSpent,
                ["favor_spent"] = favorSpent, ["unlocked"] = ModHelper.IsNetworkUpgradeUnlocked(upgrade.id),
                ["cooldown_remaining"] = upgrade.cooldownCurrent, ["official_unlock_event_observed"] = eventSequence == sequence + 1 && lastEvent == upgrade.id,
                ["source"] = "native_useButton_callback_plus_official_OnNetworkUpgradeUnlocked_and_payment_reconciliation",
                ["next"] = "inspect_owned_inventory_and_native_service_phone_or_permit_UI_for_effect_do_not_replay" };
        }
        internal JObject Close()
        {
            RequireOpen(); CancelQuote(); OperationBoundary.Touch(); ModHelper.CloseWildNetwork();
            return new JObject { ["closed"] = !WildNetworkUI.IsOpen, ["quote_cancelled"] = true };
        }
        internal static JObject Prepare(JObject args)
        {
            int cash = (int?)args["cash"] ?? 10000, favor = (int?)args["favor"] ?? 0;
            if (cash < 0 || cash > 1000000 || favor < 0 || favor > 1000000) throw new ArgumentException("fixture_balance_0_to_1000000");
            OperationBoundary.Touch(); PlayerStore.Instance.playerCash = cash; PlayerStore.Instance.wildFavor = favor;
            return new JObject { ["development_fixture"] = true, ["cash"] = cash, ["favor"] = favor,
                ["unlocks_modified"] = false, ["player_knowledge_granted"] = false };
        }
    }
}
