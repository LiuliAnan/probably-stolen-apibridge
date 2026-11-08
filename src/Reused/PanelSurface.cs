using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

namespace APIbridge
{
    // Native Canvas panels are not PixelWindow objects. Only current UI roots and rendered text.
    internal sealed class PanelSurface
    {
        private sealed class Panel
        {
            internal RectTransform Root;
            internal string Role = "unclassified_panel", Title = "原版面板";
            internal UIDragHandler Drag;
            internal Action Close;
            internal PaperUI Paper;
        }
        private readonly Dictionary<RectTransform, string> ids = new Dictionary<RectTransform, string>();
        private readonly Dictionary<RectTransform, Panel> current = new Dictionary<RectTransform, Panel>();
        private readonly Dictionary<RectTransform, UIDragHandler> knownDrags = new Dictionary<RectTransform, UIDragHandler>();
        private int generation;
        internal int Total { get; private set; }
        private JObject effect;
        private Action refreshEffect;
        internal JObject Effect { get { if (refreshEffect != null) refreshEffect(); return effect; } private set { effect = value; } }
        internal void BeginAction() { Effect = null; refreshEffect = null; }
        internal string Resolve(Transform hit)
        {
            for (var node = hit; node != null; node = node.parent)
            {
                if (node is RectTransform rect && ids.ContainsKey(rect) && current.ContainsKey(rect)) return ids[rect];
                foreach (var panel in current.Values)
                    if (panel.Drag != null && panel.Drag.transform == node && ids.ContainsKey(panel.Root)) return ids[panel.Root];
            }
            return null;
        }
        private Panel Add(GameObject root, string role = null, string title = null, Action close = null)
        {
            if (root == null || !root.activeInHierarchy || !(root.transform is RectTransform rect) || !PlayerSurface.Visible(rect)) return null;
            Panel panel;
            if (!current.TryGetValue(rect, out panel))
            {
                panel = new Panel { Root = rect };
                UIDragHandler known;
                if (knownDrags.TryGetValue(rect, out known) && known != null && known.gameObject.activeInHierarchy) panel.Drag = known;
                current[rect] = panel;
            }
            if (role != null) panel.Role = role;
            if (title != null) panel.Title = title;
            if (close != null) panel.Close = close;
            return panel;
        }
        internal JArray Capture(Action<string, Component, string, string, Func<string, bool>> register, Func<Transform, string> pixelOwner)
        {
            current.Clear();
            foreach (var ui in UnityEngine.Object.FindObjectsOfType<StoreUI>())
            {
                var panel = Add(ui.gameObject);
                if (panel == null) continue;
                if (ui.identifier == "newspaper_ui") { panel.Role = "newspaper"; panel.Title = "报纸"; if (NewsUIManager.Instance != null) panel.Close = NewsUIManager.Instance.CloseUI; }
            }
            foreach (var ui in UnityEngine.Object.FindObjectsOfType<PaperUIPanel>())
            {
                if (ui.owner == null || !ui.owner.IsVisible) continue;
                var panel = Add(ui.owner.Root, "paper", "纸质读物", () => ui.owner.Close());
                if (panel != null) panel.Paper = ui.owner;
            }
            var manager = StoreUIManager.Instance;
            if (manager != null)
            {
                Add(manager.controlHintOverlay, "control_hints", "操作提示", manager.ToggleControlHintOverlay);
                Add(manager.tutorialGroup, "tutorial", "教程提示");
                Add(manager.closeShutterConfirmationPanel, "confirmation", "关店确认");
            }
            if (NewsUIManager.Instance != null) Add(NewsUIManager.Instance.uiGameObject, "newspaper", "报纸", NewsUIManager.Instance.CloseUI);
            var papers = PaperUIManager.Instance;
            if (papers != null)
            {
                // Legacy native reading surfaces predate the extensible PaperUI API.
                Add(papers.contractPanel, "rental_contract", "租赁协议", papers.CloseContract);
                Add(papers.panel, "native_document", "纸质文档", papers.CloseUI);
            }
            foreach (var drag in UnityEngine.Object.FindObjectsOfType<UIDragHandler>())
            {
                if (!PlayerSurface.Visible(drag)) continue;
                if (current.Values.Any(p => p.Drag == drag)) continue; // Native docking can reparent the frame.
                var panel = current.Values.Where(p => drag.transform == p.Root || drag.transform.IsChildOf(p.Root))
                    .OrderByDescending(p => Depth(p.Root)).FirstOrDefault();
                if (panel == null) panel = Add(drag.gameObject);
                if (panel != null && panel.Drag == null) { panel.Drag = drag; knownDrags[panel.Root] = drag; }
            }
            foreach (var dead in ids.Keys.Where(root => root == null || !current.ContainsKey(root)).ToArray()) ids.Remove(dead);
            foreach (var dead in knownDrags.Keys.Where(root => root == null || !current.ContainsKey(root)).ToArray()) knownDrags.Remove(dead);
            foreach (var panel in current.Values.OrderBy(p => p.Root.GetInstanceID()))
                if (!ids.ContainsKey(panel.Root)) ids[panel.Root] = "panel:" + (++generation);
            Total = current.Count;
            var entries = new JArray();
            foreach (var panel in current.Values.OrderBy(p => ids[p.Root], StringComparer.Ordinal).Take(128))
            {
                string id = ids[panel.Root]; var root = panel.Root; var drag = panel.Drag;
                var frame = drag == null ? root : drag.transform as RectTransform;
                Vector2 rootPoint, dragPoint;
                bool reachable = WindowSurface.Point(frame, false, out rootPoint);
                bool dragReachable = WindowSurface.Point(drag, true, out dragPoint);
                bool busy = WindowSurface.Busy();
                bool canMove = !busy && drag != null && drag.enabled && drag.CanDrag() && dragReachable;
                bool canClose = !busy && panel.Close != null && reachable;
                var actions = new JArray();
                if (canClose)
                {
                    actions.Add("panel_close:" + root.GetInstanceID());
                    register("panel_close", root, "关闭窗口：" + panel.Title, "click", _ => {
                        Vector2 point;
                        if (WindowSurface.Busy() || !root.gameObject.activeInHierarchy || !WindowSurface.Point(frame, false, out point)) return false;
                        panel.Close();
                        Effect = new JObject { ["kind"] = "window_close", ["window_id"] = id,
                            ["open_after"] = root != null && root.gameObject.activeInHierarchy,
                            ["verified"] = root == null || !root.gameObject.activeInHierarchy, ["detail"] = "native_panel_close_callback" };
                        refreshEffect = () => { effect["open_after"] = root != null && root.gameObject.activeInHierarchy;
                            effect["verified"] = root == null || !root.gameObject.activeInHierarchy; };
                        return true;
                    });
                }
                if (canMove)
                {
                    actions.Add("panel_move:" + drag.GetInstanceID());
                    register("panel_move", drag, "移动窗口：" + panel.Title + "（value为{dx,dy}，屏幕像素）", "text", value => {
                        Vector2 point;
                        if (WindowSurface.Busy() || !drag.CanDrag() || !WindowSurface.Point(drag, true, out point)) return false;
                        JObject arg;
                        try { arg = JObject.Parse(value ?? ""); } catch { return false; }
                        float dx, dy;
                        if (arg.Properties().Any(p => p.Name != "dx" && p.Name != "dy") ||
                            !Single.TryParse((string)arg["dx"], NumberStyles.Float, CultureInfo.InvariantCulture, out dx) ||
                            !Single.TryParse((string)arg["dy"], NumberStyles.Float, CultureInfo.InvariantCulture, out dy) ||
                            Single.IsNaN(dx) || Single.IsNaN(dy) || Single.IsInfinity(dx) || Single.IsInfinity(dy) ||
                            Math.Abs(dx) > Screen.width || Math.Abs(dy) > Screen.height || (dx == 0 && dy == 0)) return false;
                        var before = WindowSurface.ScreenRect(frame);
                        var data = new PointerEventData(EventSystem.current) { position = point, pressPosition = point,
                            button = PointerEventData.InputButton.Left, dragging = true };
                        try { drag.OnPointerDown(data); drag.OnBeginDrag(data); data.delta = new Vector2(dx, dy); data.position += data.delta; drag.OnDrag(data); }
                        finally { drag.OnEndDrag(data); }
                        var after = WindowSurface.ScreenRect(frame); var moved = after.position - before.position;
                        Effect = new JObject { ["kind"] = "window_move", ["window_id"] = id,
                            ["before"] = WindowSurface.Bounds(before), ["after"] = WindowSurface.Bounds(after),
                            ["requested_dx"] = dx, ["requested_dy"] = dy, ["actual_dx"] = moved.x, ["actual_dy"] = moved.y,
                            ["verified"] = moved.sqrMagnitude > .01f, ["complete"] = (moved - new Vector2(dx, dy)).sqrMagnitude <= 1 };
                        return true;
                    });
                }
                var bounds = WindowSurface.ScreenRect(frame);
                var blockers = new HashSet<string>(); int accessible = 0;
                foreach (float x in new[] { .1f, .5f, .9f }) foreach (float y in new[] { .1f, .5f, .9f })
                {
                    Transform hit;
                    if (WindowSurface.Hit(frame, new Vector2(bounds.x + bounds.width * x, bounds.y + bounds.height * y), out hit)) accessible++;
                    else if (hit != null) blockers.Add(Resolve(hit) ?? pixelOwner(hit) ?? "other_ui");
                }
                var canvas = root.GetComponentInParent<Canvas>();
                entries.Add(new JObject { ["id"] = id, ["family"] = "canvas_panel", ["role"] = panel.Role, ["title"] = panel.Title,
                    ["open"] = true, ["bounds"] = WindowSurface.Bounds(bounds), ["sibling_index"] = root.GetSiblingIndex(),
                    ["lifecycle_bounds"] = WindowSurface.Bounds(WindowSurface.ScreenRect(root)),
                    ["geometry_source"] = drag == null ? "lifecycle_root" : "native_drag_frame",
                    ["canvas_sorting_order"] = canvas == null ? 0 : canvas.sortingOrder,
                    ["sampled_accessible_points"] = accessible, ["sample_count"] = 9, ["blocked_by"] = new JArray(blockers.OrderBy(x => x)),
                    ["can_move"] = canMove, ["can_close"] = canClose, ["can_focus"] = false,
                    ["policy"] = "explicit_only_until_content_read_and_transaction_state_verified", ["read_state"] = "unknown",
                    ["current_page"] = panel.Paper == null ? null : (JToken)panel.Paper.CurrentPage,
                    ["page_count"] = panel.Paper == null ? null : (JToken)panel.Paper.PageCount,
                    ["texts"] = new JArray(root.GetComponentsInChildren<TMP_Text>().Where(PlayerSurface.Visible).Select(PlayerSurface.Rendered).Where(t => t.Length > 0).Take(256)),
                    ["actions"] = actions });
            }
            return entries;
        }
        private static int Depth(Transform node)
        { int depth = 0; for (; node != null; node = node.parent) depth++; return depth; }
    }
}
