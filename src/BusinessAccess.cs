using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;

namespace APIbridge
{
    // Fixed REV12 read adapter. Only active native UI text, no customer budget/market hidden state.
    internal static class BusinessAccess
    {
        private static bool Active(Component c) { return c != null && c.gameObject.activeInHierarchy; }
        internal static JArray Texts(Component c)
        { return !Active(c) ? new JArray() : new JArray(c.GetComponentsInChildren<TMP_Text>().Where(Active).Select(t => t.text).Where(t => !string.IsNullOrWhiteSpace(t))); }
        internal static JObject Negotiation()
        {
            var ui = NegociationUIManager.Instance;
            if (ui == null || !ui.IsOpen) return new JObject { ["available"] = false, ["reason"] = "open_current_negotiation_UI" };
            var frame = (NegotiationTabletFrame)typeof(NegociationUIManager).GetField("frame", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ui);
            var selected = (GameItem)typeof(NegociationUIManager).GetField("selectedItem", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ui);
            var expanded = frame.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "SelectedRow" && Active(t));
            return new JObject { ["available"] = true, ["needs_and_restrictions_texts"] = Texts(frame.infoHost),
                ["selected_item_name"] = selected == null ? null : selected.GetDisplayName(true),
                ["selected_quote_breakdown_texts"] = Texts(expanded),
                ["customer_budget"] = null, ["budget_source"] = "unknown_unless_stated_in_displayed_text",
                ["displayed_texts"] = Texts(frame), ["source"] = "active_native_negotiation_UI",
                ["hidden_budget_or_future_market_read"] = false };
        }
        internal static JObject Capture()
        {
            var calendar = AdvCalendarUIManager.Instance; var end = EndOfDayUIManager.Instance;
            var store = PlayerStore.Instance; var loan = LoanPanelUIManager.Instance;
            var reputation = ReputationUIManager.Instance; var paper = PaperUIManager.Instance;
            var bargain = BargainUIManager.Instance; var exchange = ExchangeUIManager.Instance;
            bool calendarOpen = calendar != null && calendar.UIPanel != null && calendar.UIPanel.activeInHierarchy;
            var services = new JArray();
            if (end != null && end.IsOpen)
            {
                var rows = (List<ValueTuple<StoreService, TabletCheckbox>>)typeof(EndOfDayUIManager).GetField("rows", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(end);
                foreach (var row in rows.Where(r => Active(r.Item2)))
                    services.Add(new JObject { ["service_id"] = row.Item1.id, ["displayed_texts"] = Texts(row.Item2.transform.parent),
                        ["selected"] = row.Item2.IsOn, ["can_toggle"] = row.Item2.button != null && row.Item2.button.IsInteractable(),
                        ["toggle_action_id"] = row.Item2.button == null ? null : "button:" + row.Item2.button.GetInstanceID(),
                        ["source"] = "active_native_closing_UI_row" });
            }
            return new JObject { ["negotiation"] = Negotiation(),
                ["bargaining"] = new JObject { ["available"] = bargain != null && bargain.IsOpen,
                    ["texts"] = bargain == null || !bargain.IsOpen ? new JArray() : Texts(bargain.uiObject.transform),
                    ["source"] = "active_native_bargain_panel_only_no_hidden_success_or_leave_rolls" },
                ["underground_exchange"] = new JObject { ["directive_open"] = exchange != null && exchange.panel != null && Active(exchange.panel.transform),
                    ["directive_texts"] = exchange == null || exchange.panel == null ? new JArray() : Texts(exchange.panel.transform),
                    ["source"] = "currently_open_native_exchange_directive_no_future_rewards_or_hidden_matching" },
                ["calendar"] = new JObject { ["available"] = calendarOpen,
                    ["texts"] = calendarOpen ? Texts(calendar.UIPanel.transform) : new JArray(),
                    ["source"] = "active_native_calendar_status_or_report_section" },
                ["night_services"] = new JObject { ["available"] = end != null && end.IsOpen, ["rows"] = services,
                    ["texts"] = end != null && end.IsOpen ? Texts(end.UI.transform) : new JArray() },
                ["obligations"] = new JObject { ["property_paid"] = store.IsPropertyPaid,
                    ["paying_mortgage"] = store.isPayingMortgage,
                    ["rent"] = new JObject { ["active"] = store.IsPayingRent(), ["weekly_amount"] = store.rentValue,
                        ["arrears"] = store.temporaryRent, ["current_total"] = store.GetRentValue(),
                        ["cycle_days_remaining"] = store.GetRentDayCounter(), ["calendar_notice_counter"] = store.dayUntilRent,
                        ["source"] = "native_GetRentDayCounter_and_current_contract_calendar_notice_counter_is_separate" },
                    ["mortgage"] = new JObject { ["active"] = store.isPayingMortgage,
                        ["weekly_payment"] = store.isPayingMortgage ? new JValue(store.mortgageWeeklyPayment) : JValue.CreateNull(),
                        ["weeks_remaining"] = store.isPayingMortgage ? new JValue(store.mortgageWeekLeft) : JValue.CreateNull(),
                        ["cycle_days_remaining"] = store.isPayingMortgage ? new JValue(store.GetRentDayCounter()) : JValue.CreateNull(),
                        ["contract_open"] = loan != null && loan.panel != null && Active(loan.panel.transform),
                        ["contract_texts"] = loan == null || loan.panel == null ? new JArray() : Texts(loan.panel.transform),
                        ["source"] = "current_native_mortgage_contract_and_repayment_state" },
                    ["property_buy_price"] = store.IsPropertyPaid ? JValue.CreateNull() : new JValue(store.GetStoreBuyPrice()),
                    ["credit_loan"] = new JObject { ["amount_recorded"] = store.loanValue, ["days_counter"] = store.GetLoanDayCounter(),
                        ["actionable_obligation_verified"] = false,
                        ["source"] = "REV13_legacy_record_GetLoan_and_PaidLoan_are_empty_not_an_active_loan_contract" },
                    ["scope"] = "current_player_obligations_not_future_visitors_or_hidden_credit_decisions" },
                ["business_permit"] = new JObject { ["held"] = store.hasBusinessPermit,
                    ["source"] = "native_current_player_business_entitlement_not_offer" },
                ["ending"] = EndingObservation.Inspect(),
                ["permits"] = new JObject { ["firearm_i"] = PermitHelper.IsGunPermitI(), ["firearm_ii"] = PermitHelper.IsGunPermitII(),
                    ["firearm_iii"] = PermitHelper.IsGunPermitIII(), ["source"] = "native_current_player_entitlements" },
                ["reputation"] = new JObject { ["available"] = reputation != null && reputation.uiPanel != null && Active(reputation.uiPanel.transform),
                    ["texts"] = reputation == null || reputation.uiPanel == null ? new JArray() : Texts(reputation.uiPanel.transform),
                    ["notification_texts"] = reputation == null || reputation.reputationNotifier == null ? new JArray() : Texts(reputation.reputationNotifier.transform),
                    ["source"] = "currently_active_native_reputation_panel_and_notification" },
                ["health"] = new JObject { ["known_starting_conditions"] = new JObject {
                    ["nicotine_addiction"] = HealthData.IsNicotineAddicted(), ["alcohol_addiction"] = HealthData.IsAlcoholAddicted(),
                    ["narcotic_addiction"] = HealthData.IsNarcoticAddicted(), ["gambling_addiction"] = HealthData.IsGamblingAddicted(),
                    ["sentinel"] = HealthData.IsSentinel() },
                    ["visible_feedback"] = reputation == null || reputation.reputationNotifier == null ? new JArray() : Texts(reputation.reputationNotifier.transform),
                    ["source"] = "player_selected_starting_conditions_and_current_native_notifications_only",
                    ["hidden_health_counters_or_risk_rolls_read"] = false },
                ["documents"] = new JObject { ["paper_texts"] = paper == null || paper.panel == null ? new JArray() : Texts(paper.panel.transform),
                    ["open_documents"] = DocumentAccess.Capture()["entries"],
                    ["book_texts"] = paper == null || paper.bookPanel == null ? new JArray() : Texts(paper.bookPanel.transform),
                    ["slip_texts"] = paper == null || paper.slipPanel == null ? new JArray() : Texts(paper.slipPanel.transform),
                    ["general_slip_texts"] = paper == null || paper.generalSlipPanel == null ? new JArray() : Texts(paper.generalSlipPanel.transform),
                    ["security_report_texts"] = paper == null || paper.secSlip == null ? new JArray() : Texts(paper.secSlip.transform),
                    ["source"] = "currently_open_native_documents_only" },
                ["scope"] = "currently_displayed_information_open_relevant_panel_for_details" };
        }
    }
}
