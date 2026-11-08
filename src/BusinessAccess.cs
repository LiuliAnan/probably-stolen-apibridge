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
                ["calendar"] = new JObject { ["available"] = calendarOpen,
                    ["texts"] = calendarOpen ? Texts(calendar.UIPanel.transform) : new JArray(),
                    ["source"] = "active_native_calendar_status_or_report_section" },
                ["night_services"] = new JObject { ["available"] = end != null && end.IsOpen, ["rows"] = services,
                    ["texts"] = end != null && end.IsOpen ? Texts(end.UI.transform) : new JArray() },
                ["scope"] = "currently_displayed_information_open_relevant_panel_for_details" };
        }
    }
}
