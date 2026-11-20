using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    internal sealed partial class TradeAccess
    {
        private string barterQuoteId;
        private JObject barterQuote;
        private JObject BarterPremise()
        {
            var trade = Capture();
            return new JObject { ["customer_id"] = ClientId, ["day"] = StoreStation.Instance.dayCounter,
                ["cash"] = PlayerStore.Instance.GetCash(), ["goods"] = trade["goods"].DeepClone(),
                ["displayed_terms"] = trade["negotiation_texts"].DeepClone(), ["primary"] = Button("primaryButton") };
        }
        private void CheckBarter(JObject args)
        {
            Check(args);
            if (Client.clientIntent != StoreClient.ClientIntent.BARTER || Client.barterOffer == null || !Client.isIntroduced)
                throw new InvalidOperationException("current_introduced_barter_customer_required");
        }
        internal JObject BarterInspect()
        {
            bool active = Client != null && Client.clientIntent == StoreClient.ClientIntent.BARTER && UI != null && UI.IsOpen;
            return new JObject { ["available"] = active, ["premise"] = active ? BarterPremise() : null,
                ["quote_id"] = active && barterQuote != null && JObject.DeepEquals(barterQuote, BarterPremise()) ? barterQuoteId : null,
                ["scope"] = "current_visible_barter_terms_and_native_accept_button_no_hidden_requirements" };
        }
        internal JObject BarterQuote(JObject args)
        {
            CheckBarter(args); var e = EmporiumEntry.Instance;
            var rewards = e.frontInvinvElement.childItems.ToArray(); var offered = e.backInvinvElement.childItems.ToArray();
            if (rewards.Length == 0 || rewards.Any(GeneralHelper.IsItemOwned) || offered.Any(i => !GeneralHelper.IsItemOwned(i)) ||
                rewards.Concat(offered).Any(i => items.Find(i) == null))
                throw new InvalidOperationException("barter_requires_only_visible_rewards_front_and_owned_offer_back_secure_other_items_first");
            var button = ReadyButton("primaryButton"); Vector2 point;
            if (!WindowSurface.Point(button.button, false, out point)) throw new InvalidOperationException("native_barter_button_unreachable");
            barterQuote = BarterPremise(); barterQuoteId = Guid.NewGuid().ToString("N");
            return new JObject { ["quote_id"] = barterQuoteId, ["premise"] = barterQuote.DeepClone(),
                ["native_selects_matching_back_items"] = true, ["next"] = "submit_this_exact_exchange_or_cancel_retained_items_reported_separately" };
        }
        internal JObject BarterSubmit(JObject args)
        {
            CheckBarter(args);
            if (barterQuote == null || (string)args["quote_id"] != barterQuoteId || !JObject.DeepEquals(barterQuote, BarterPremise()))
                throw new InvalidOperationException("barter_quote_expired_or_terms_changed");
            var button = ReadyButton("primaryButton"); Vector2 point;
            if (!WindowSurface.Point(button.button, false, out point)) throw new InvalidOperationException("native_barter_button_unreachable");
            var e = EmporiumEntry.Instance; var rewards = e.frontInvinvElement.childItems.ToArray(); var offered = e.backInvinvElement.childItems.ToArray();
            var counts = rewards.Concat(offered).Select(i => i.unitCount).ToArray();
            int cash = PlayerStore.Instance.GetCash(); var client = Client; var premise = barterQuote;
            barterQuote = null; barterQuoteId = null;
            OperationBoundary.Touch(); button.button.onClick.Invoke();
            // Native OnItemsSold archives the submitted instances; their OWNED tag remains.
            // Compare only these exact offered references, never enumerate the sold archive.
            var given = offered.Where(i => i.parentInventory == e.soldElement).ToArray();
            var retained = offered.Where(i => i.parentInventory == e.backInvinvElement).ToArray();
            bool verified = client.isBusinessComplete && PlayerStore.Instance.GetCash() == cash &&
                rewards.All(GeneralHelper.IsItemOwned) && given.Length + retained.Length == offered.Length &&
                rewards.Concat(offered).Select(i => i.unitCount).SequenceEqual(counts);
            var result = new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                ["mode"] = "barter", ["price"] = 0, ["cash_before"] = cash, ["cash_after"] = PlayerStore.Instance.GetCash(),
                ["customer_id"] = premise["customer_id"].DeepClone(), ["day"] = premise["day"].DeepClone(),
                ["goods"] = premise["goods"].DeepClone(), ["displayed_terms"] = premise["displayed_terms"].DeepClone(),
                ["received_item_ids"] = new JArray(rewards.Select(items.Identity)), ["given_item_ids"] = new JArray(given.Select(items.Identity)),
                ["retained_back_item_ids"] = new JArray(retained.Select(items.Identity)),
                ["customer_business_complete"] = client.isBusinessComplete, ["native_callback"] = "current_primary_button_OnOfferAcceptClick_barter",
                ["next"] = "observe_native_followup_secure_owned_rewards_never_replay_unknown" };
            transactions.Add((JObject)result.DeepClone()); return result;
        }
        internal JObject BarterSelect(JObject args)
        {
            CheckBarter(args);
            string direction = (string)args["direction"];
            if (direction != "previous" && direction != "next") throw new ArgumentException("direction_previous_or_next_required");
            var button = Field<UnityEngine.UI.Button>(UI, direction == "next" ? "selectorNext" : "selectorPrev");
            Vector2 point;
            if (button == null || !button.gameObject.activeInHierarchy || !button.IsInteractable() || !WindowSurface.Point(button, false, out point))
                throw new InvalidOperationException("native_barter_selector_unreachable");
            barterQuote = null; barterQuoteId = null;
            OperationBoundary.Touch(); button.onClick.Invoke();
            return new JObject { ["status"] = "invoked", ["next"] = "observe_new_visible_offer_and_quote_again" };
        }
        internal JObject BarterCancel(JObject args)
        {
            CheckBarter(args);
            if (barterQuote == null || (string)args["quote_id"] != barterQuoteId || !JObject.DeepEquals(barterQuote, BarterPremise()))
                throw new InvalidOperationException("barter_quote_expired_or_terms_changed");
            barterQuote = null; barterQuoteId = null;
            OperationBoundary.Touch(); UI.CloseUI();
            return new JObject { ["status"] = "completed", ["cancelled"] = true, ["exchange_submitted"] = false,
                ["staged_items_retained"] = true, ["next"] = "explicitly_retrieve_your_back_counter_items_or_reopen_and_quote" };
        }
    }
}
