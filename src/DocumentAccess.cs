using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace APIbridge
{
    // Only open, rendered documents. Public PaperUI bindings identify native navigation;
    // closed books, page data, callbacks and document contents are never exported.
    internal static class DocumentAccess
    {
        private sealed class View
        {
            internal GameObject Root;
            internal int Page, Pages;
            internal List<Tuple<Button, string>> Controls = new List<Tuple<Button, string>>();
            internal string Id { get { return "document:" + Root.GetInstanceID(); } }
        }
        private static bool Visible(GameObject root) { return root != null && root.activeInHierarchy; }
        private static bool Ready(Button button)
        { Vector2 point; return button != null && Visible(button.gameObject) && button.IsInteractable() && WindowSurface.Point(button, false, out point); }
        private static IEnumerable<View> Views()
        {
            var papers = PaperBookRegistry.All.Select(e => e.open).Concat(
                UnityEngine.Object.FindObjectsOfType<PaperUIPanel>().Select(p => p.owner)).Where(p => p != null).Distinct();
            foreach (var paper in papers)
            {
                if (paper == null || !paper.IsAlive || !paper.IsVisible || !Visible(paper.Root) || paper.EditorMode) continue;
                var view = new View { Root = paper.Root, Page = paper.CurrentPage, Pages = paper.PageCount };
                foreach (var element in paper.Data.chrome)
                {
                    string action = element.action;
                    if (action != "close" && action != "flip_left" && action != "flip_right") continue;
                    var button = paper.GetBinding(element)?.button;
                    if (Ready(button)) view.Controls.Add(Tuple.Create(button, action));
                }
                yield return view;
            }
            var multi = MultiPageUIManager.Instance;
            if (multi != null && Visible(multi.panel))
            {
                var book = multi.books.SingleOrDefault(Visible);
                if (book != null)
                {
                    var pages = book.transform.Cast<Transform>().ToArray();
                    var view = new View { Root = multi.panel, Page = Array.FindIndex(pages, p => Visible(p.gameObject)), Pages = pages.Length };
                    foreach (var button in multi.panel.GetComponentsInChildren<Button>())
                    {
                        if (!Ready(button)) continue;
                        for (int n = 0; n < button.onClick.GetPersistentEventCount(); n++)
                        {
                            if (button.onClick.GetPersistentTarget(n) != multi) continue;
                            string method = button.onClick.GetPersistentMethodName(n);
                            string action = method == "CloseUI" ? "close" : method == "FlipLeftClicked" ? "flip_left" : method == "FlipRightClicked" ? "flip_right" : null;
                            if (action != null) view.Controls.Add(Tuple.Create(button, action));
                        }
                    }
                    yield return view;
                }
            }
            foreach (var special in new[] {
                Tuple.Create(ExchangeUIManager.Instance == null ? null : ExchangeUIManager.Instance.panel, (UnityEngine.Object)ExchangeUIManager.Instance, "ClosePanel"),
                Tuple.Create(LoanPanelUIManager.Instance == null ? null : LoanPanelUIManager.Instance.panel, (UnityEngine.Object)LoanPanelUIManager.Instance, "CloseUI") })
            {
                if (!Visible(special.Item1)) continue;
                var view = new View { Root = special.Item1, Page = 0, Pages = 1 };
                foreach (var button in special.Item1.GetComponentsInChildren<Button>())
                    if (Ready(button))
                        for (int n = 0; n < button.onClick.GetPersistentEventCount(); n++)
                            if (button.onClick.GetPersistentTarget(n) == special.Item2 && button.onClick.GetPersistentMethodName(n) == special.Item3)
                                view.Controls.Add(Tuple.Create(button, "close"));
                yield return view;
            }
            var old = PaperUIManager.Instance;
            if (old == null) yield break;
            foreach (var pair in new[] { Tuple.Create(old.panel, "CloseUI"), Tuple.Create(old.bookPanel, "CloseBook"),
                Tuple.Create(old.slipPanel, "CloseSlipUI"), Tuple.Create(old.generalSlipPanel, "CloseGeneralSlipUI"),
                Tuple.Create(old.secSlip, "CloseCard") })
            {
                if (!Visible(pair.Item1)) continue;
                var view = new View { Root = pair.Item1, Page = pair.Item1 == old.bookPanel ? old.bookCurrentPage : 0,
                    Pages = pair.Item1 == old.secSlip ? 1 : 0 };
                foreach (var button in pair.Item1.GetComponentsInChildren<Button>())
                {
                    if (!Ready(button)) continue;
                    for (int n = 0; n < button.onClick.GetPersistentEventCount(); n++)
                    {
                        if (button.onClick.GetPersistentTarget(n) != old) continue;
                        string method = button.onClick.GetPersistentMethodName(n);
                        string action = method == pair.Item2 ? "close" : pair.Item1 != old.bookPanel ? null :
                            method == "BookLeftClick" ? "flip_left" : method == "BookRightClick" ? "flip_right" : null;
                        if (action != null) view.Controls.Add(Tuple.Create(button, action));
                    }
                }
                yield return view;
            }
        }
        internal static JObject Capture()
        {
            return new JObject { ["entries"] = new JArray(Views().Select(v => new JObject {
                ["document_id"] = v.Id, ["current_page"] = v.Page, ["page_count"] = v.Pages > 0 ? new JValue(v.Pages) : JValue.CreateNull(),
                ["visible_texts"] = BusinessAccess.Texts(v.Root.transform),
                ["controls"] = new JArray(v.Controls.Select(c => new JObject { ["control_id"] = "document_button:" + c.Item1.GetInstanceID(), ["action"] = c.Item2 })) })),
                ["source"] = "currently_rendered_native_documents_and_reachable_navigation_only" };
        }
        internal static JObject Control(JObject args)
        {
            var store = PlayerStore.Instance;
            if (store.lockAllFlag > 0 || store.cinematicMode || Interactable.isPaused || NegociationUIManager.IsTradeLocked())
                throw new InvalidOperationException("shop_interaction_blocked");
            var view = Views().SingleOrDefault(v => v.Id == (string)args["document_id"]);
            if (view == null || args["expected_page"]?.Type != JTokenType.Integer || (int)args["expected_page"] != view.Page)
                throw new InvalidOperationException("document_closed_or_page_changed");
            var control = view.Controls.SingleOrDefault(c => "document_button:" + c.Item1.GetInstanceID() == (string)args["control_id"]);
            if (control == null || !Ready(control.Item1)) throw new InvalidOperationException("document_control_unreachable");
            OperationBoundary.Touch(); control.Item1.onClick.Invoke();
            var after = Views().SingleOrDefault(v => v.Id == view.Id);
            bool verified = control.Item2 == "close" ? after == null : after != null && after.Page == view.Page + (control.Item2 == "flip_right" ? 1 : -1);
            return new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                ["action"] = control.Item2, ["before_page"] = view.Page,
                ["after_page"] = after == null ? JValue.CreateNull() : new JValue(after.Page), ["documents"] = Capture() };
        }
    }
}
