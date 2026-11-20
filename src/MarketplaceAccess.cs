using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;

namespace APIbridge
{
    internal sealed class MarketplaceAccess
    {
        private readonly ItemSurface items;
        private StoreRequestElement quotedRow;
        private GameItem[] quotedItems;
        private JObject quotedTerms;
        private string quoteId;

        internal MarketplaceAccess(ItemSurface items) { this.items = items; }

        private static PCUIManager Panel { get { return PCUIManager.Instance; } }
        private static bool IsOpen { get { return Panel != null && Panel.panel != null && Panel.panel.activeInHierarchy; } }
        private static bool Unlocked { get { return NetworkUpgrade.IsMarketplaceRequestsUnlocked(); } }
        private static string RowId(StoreRequestElement row) { return "marketplace:" + row.GetInstanceID(); }
        private static string Text(TMP_Text text)
        { return text != null && text.gameObject.activeInHierarchy ? text.text : null; }

        private static StoreRequestElement[] Rows()
        {
            if (!IsOpen || !Unlocked) return Array.Empty<StoreRequestElement>();
            return Panel.panel.GetComponentsInChildren<StoreRequestElement>()
                .Where(r => r.storeRequest != null && r.gameObject.activeInHierarchy).ToArray();
        }

        private static bool CanSubmit(StoreRequestElement row)
        {
            Vector2 point;
            return row.acceptButton != null && row.acceptButton.gameObject.activeInHierarchy &&
                row.acceptButton.IsInteractable() && WindowSurface.Point(row.acceptButton, false, out point);
        }

        private static JObject Terms(StoreRequestElement row)
        {
            var request = row.storeRequest;
            return new JObject {
                ["row_id"] = RowId(row), ["title"] = Text(row.title), ["requester"] = Text(row.requester),
                ["faction"] = Text(row.faction), ["description"] = Text(row.description),
                ["goods_text"] = Text(row.requestedItem), ["duration_text"] = Text(row.duration),
                ["reward_text"] = Text(row.reward), ["day"] = StoreStation.Instance.dayCounter,
                ["required_item_count"] = request.requiredItemCount, ["remaining_days"] = request.duration,
                ["credit_reward"] = request.creditReward
            };
        }

        internal JObject Inspect()
        {
            return new JObject { ["available"] = IsOpen && Unlocked, ["unlocked"] = Unlocked,
                ["rows"] = new JArray(Rows().Select(r => {
                    var row = Terms(r);
                    row["can_submit"] = CanSubmit(r);
                    return row;
                })), ["source"] = "current_native_marketplace_panel_and_visible_request_rows" };
        }

        private static void RequireInteraction()
        {
            var store = PlayerStore.Instance;
            var ui = StoreUIManager.Instance;
            var dialogue = DialogUIManager.Instance;
            if (!Unlocked || Panel == null || Panel.storePC == null || !Panel.storePC.gameObject.activeInHierarchy ||
                store.lockAllFlag > 0 || store.cinematicMode || Interactable.isPaused ||
                ui == null || ui.isShootingMode || ui.isMagnifyingMode ||
                dialogue != null && dialogue.isConversationActiveFlag > 0)
                throw new InvalidOperationException("native_marketplace_interaction_unavailable");
        }

        internal JObject Open()
        {
            RequireInteraction();
            if (!IsOpen)
            {
                OperationBoundary.Touch();
                Panel.storePC.OnClick();
            }
            return Inspect();
        }

        private void ClearQuote()
        {
            quoteId = null;
            quotedRow = null;
            quotedItems = null;
            quotedTerms = null;
        }

        internal JObject Close()
        {
            if (IsOpen)
            {
                OperationBoundary.Touch();
                Panel.HideUI();
            }
            ClearQuote();
            return new JObject { ["closed"] = !IsOpen };
        }

        private static StoreRequestElement Current(JObject args)
        {
            var row = Rows().SingleOrDefault(r => RowId(r) == (string)args["row_id"]);
            if (row == null || !PlayerStore.Instance.storeRequests.Contains(row.storeRequest) || row.storeRequest.duration <= 0)
                throw new InvalidOperationException("current_unexpired_marketplace_row_required");
            return row;
        }

        private GameItem[] Selection(StoreRequestElement row)
        {
            var request = row.storeRequest;
            if (!CanSubmit(row) || !request.CanFillRequest() || request.requiredItemCount < 1)
                throw new InvalidOperationException("marketplace_goods_insufficient_or_native_button_unreachable");
            // FillRequest consumes owned instances in reverse native inventory order.
            var selected = EmporiumEntry.Instance.GetAllOwnedItems().AsEnumerable().Reverse()
                .Where(request.CanThisItemFillRequest).Take(request.requiredItemCount).ToArray();
            if (selected.Length != request.requiredItemCount || selected.Distinct().Count() != selected.Length ||
                selected.Any(item => !items.StoredItems.Any(entry => entry.Key == item)))
                throw new InvalidOperationException("marketplace_selection_not_fully_observable");
            return selected;
        }

        private JArray Goods(GameItem[] selected)
        {
            return new JArray(selected.Select(item => new JObject { ["item_id"] = items.Identity(item),
                ["label"] = item.GetDisplayName(true), ["count"] = item.unitCount }));
        }

        private JObject Premise(StoreRequestElement row, GameItem[] selected)
        {
            var terms = Terms(row);
            terms["goods"] = Goods(selected);
            terms["cash"] = PlayerStore.Instance.GetCash();
            return terms;
        }

        internal JObject Quote(JObject args)
        {
            RequireInteraction();
            var row = Current(args);
            var selected = Selection(row);
            quotedTerms = Premise(row, selected);
            quotedRow = row;
            quotedItems = selected;
            quoteId = Guid.NewGuid().ToString("N");
            return new JObject { ["quote_id"] = quoteId, ["premise"] = quotedTerms.DeepClone(),
                ["selection"] = "native_order_exact_owned_instances_confirm_once" };
        }

        private StoreRequestElement RequireQuote(JObject args)
        {
            var row = Current(args);
            if (quoteId == null || (string)args["quote_id"] != quoteId || row != quotedRow)
                throw new InvalidOperationException("marketplace_quote_expired_or_already_consumed");
            return row;
        }

        internal JObject Cancel(JObject args)
        {
            RequireQuote(args);
            ClearQuote();
            return new JObject { ["cancelled"] = true, ["delivered"] = false };
        }

        internal JObject Deliver(JObject args)
        {
            RequireInteraction();
            var row = RequireQuote(args);
            var selected = Selection(row);
            if (!selected.SequenceEqual(quotedItems) || !JObject.DeepEquals(Premise(row, selected), quotedTerms))
                throw new InvalidOperationException("marketplace_quote_changed");
            var store = PlayerStore.Instance;
            var request = row.storeRequest;
            int cash = store.GetCash(), credit = request.creditReward;
            var terms = quotedTerms;
            ClearQuote();
            OperationBoundary.Touch();
            row.acceptButton.onClick.Invoke();
            bool removed = !store.storeRequests.Contains(request);
            var remaining = EmporiumEntry.Instance.GetAllOwnedItems();
            bool transferred = selected.All(item => !remaining.Contains(item));
            int after = store.GetCash();
            bool verified = removed && transferred && (long)after - cash == credit;
            return new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                ["mode"] = "marketplace_request", ["day"] = StoreStation.Instance.dayCounter,
                ["terms"] = terms, ["price"] = credit, ["cash_before"] = cash, ["cash_after"] = after,
                ["request_removed"] = removed, ["items_transferred"] = transferred,
                ["source"] = "native_StoreRequestElement_OnClick_and_owned_inventory_cash_postcondition" };
        }

        internal JObject Prepare(JObject args)
        {
            if (!Unlocked) throw new InvalidOperationException("unlock_native_marketplace_first");
            string fixture = (string)args["fixture"];
            StoreRequest request;
            if (fixture == "landlord_scrap") request = StoreRequestList.LandlordSpecial();
            else if (fixture == "lun_food") request = StoreRequestList.LunSnackBar();
            else throw new ArgumentException("native_fixture_landlord_scrap_or_lun_food");
            if (!StoreRequest.CanActivateRequest(request))
                throw new InvalidOperationException("native_marketplace_fixture_already_present_or_used");
            OperationBoundary.Touch();
            StoreRequest.ActivateRequest(request);
            if (IsOpen) Panel.OnChange();
            return new JObject { ["development_fixture"] = true, ["verified"] = StoreRequest.IsRequestActive(request),
                ["fixture"] = fixture };
        }
    }
}
