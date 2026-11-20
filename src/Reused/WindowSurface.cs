using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace APIbridge
{
    // Two audited chrome fields. No caller-provided member names or arbitrary object access.
    internal sealed class WindowSurface
    {
        private static readonly FieldInfo closeField = typeof(PixelWindow).GetField("topCloseButton", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo backgroundField = typeof(PixelWindow).GetField("background", BindingFlags.NonPublic | BindingFlags.Instance);
        private readonly Dictionary<PixelWindow, string> identities = new Dictionary<PixelWindow, string>();
        private readonly PanelSurface panels = new PanelSurface();
        private int generation;
        private JObject effect;
        private Action refreshEffect;
        internal JObject Effect { get { if (refreshEffect != null) refreshEffect(); return effect ?? panels.Effect; } }
        internal void BeginAction() { effect = null; refreshEffect = null; panels.BeginAction(); }
        internal string Resolve(Transform transform)
        {
            var node = transform == null ? null : transform.GetComponentInParent<TreeNodeRender>();
            var window = node == null ? null : (node.window ?? node.FindParentWindow());
            string id;
            return window != null && identities.TryGetValue(window, out id) ? id : panels.Resolve(transform);
        }
        internal PixelWindow Native(string id)
        { return identities.Where(p => p.Value == id).Select(p => p.Key).FirstOrDefault(); }

        private static bool Active(Component component) { return component != null && component.gameObject.activeInHierarchy; }
        private static TreeNodeRender Chrome(PixelWindow window, FieldInfo field) { return field == null ? null : field.GetValue(window) as TreeNodeRender; }
        internal static Rect ScreenRect(RectTransform rect)
        {
            if (rect == null) return Rect.zero;
            var capture = UiCapture.Current;
            Rect cached;
            if (capture != null && capture.Rects.TryGetValue(rect, out cached)) return cached;
            var canvas = rect.GetComponentInParent<Canvas>();
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            var corners = new Vector3[4]; rect.GetWorldCorners(corners);
            var points = corners.Select(c => RectTransformUtility.WorldToScreenPoint(camera, c)).ToArray();
            var result = Rect.MinMaxRect(points.Min(p => p.x), points.Min(p => p.y), points.Max(p => p.x), points.Max(p => p.y));
            if (capture != null) capture.Rects[rect] = result;
            return result;
        }
        internal static JObject Bounds(Rect rect)
        { return new JObject { ["x"] = Math.Round(rect.x, 2), ["y"] = Math.Round(rect.y, 2),
            ["width"] = Math.Round(rect.width, 2), ["height"] = Math.Round(rect.height, 2) }; }
        private static Rect WindowRect(PixelWindow window)
        {
            var background = Chrome(window, backgroundField);
            var rect = ScreenRect(background != null ? background.rectTransform : window.rectTransform);
            if (rect.width > 0 && rect.height > 0) return rect;
            return ScreenRect(window.rectTransform);
        }
        internal static bool Hit(Component component, Vector2 point, out Transform blocker)
        {
            blocker = null;
            if (!Active(component) || EventSystem.current == null || point.x < 0 || point.y < 0 || point.x > Screen.width || point.y > Screen.height)
                return false;
            blocker = UiCapture.TopHit(point);
            return blocker != null && (blocker == component.transform || blocker.IsChildOf(component.transform));
        }

        internal static bool Point(Component component, bool dragOnly, out Vector2 point)
        {
            point = Vector2.zero;
            if (!Active(component)) return false;
            var node = component as TreeNodeRender;
            if (node != null && (node.image == null || !node.image.isActiveAndEnabled || !node.image.raycastTarget)) return false;
            var rect = ScreenRect(component.transform as RectTransform);
            if (rect.width <= 0 || rect.height <= 0) return false;
            // Test actual hit regions. A covered centre does not make the whole window inaccessible.
            foreach (float y in new[] { .95f, .8f, .5f, .2f, .05f })
                foreach (float x in new[] { .5f, .1f, .9f, .3f, .7f })
                {
                    var candidate = new Vector2(rect.x + rect.width * x, rect.y + rect.height * y);
                    Transform blocker;
                    if (!Hit(component, candidate, out blocker)) continue;
                    if (dragOnly)
                    {
                        // Match Unity's actual drag recipient; a child control must not be bypassed.
                        var recipient = ExecuteEvents.GetEventHandler<IDragHandler>(blocker.gameObject);
                        var forwarder = recipient == null ? null : recipient.GetComponent<CustomUIDragForwarder>();
                        if (recipient != component.gameObject &&
                            !(component is UIDragHandler handler && forwarder != null && forwarder.target == handler)) continue;
                    }
                    point = candidate; return true;
                }
            return false;
        }
        internal static bool Busy()
        {
            return KeyBindHelper.SuppressHotkeys || UIDragHandler.isDraggingAnyUI ||
                (StoreUIManager.Instance != null && StoreUIManager.Instance.IsTyping()) ||
                (ItemMouseDragHandler.current != null && ItemMouseDragHandler.current.IsDraggingItem) ||
                (ItemSelectHandler.current != null && ItemSelectHandler.current.IsEquipped) || ItemPinHelper.BlocksClicks;
        }
        private static string Role(PixelWindow window)
        {
            var entry = EmporiumEntry.Instance;
            if (entry != null)
            {
                if (window == entry.invWindow) return "stock";
                if (window == entry.showcaseWindow) return "showcase";
                if (window == entry.backInvWindow) return "back";
                if (window == entry.frontInvWindow) return "front";
            }
            return "unclassified_pixel_window";
        }

        internal JObject Capture(Action<string, Component, string, string, Func<string, bool>> register)
        {
            using var timing = PerformanceMetrics.Measure("windows");
            var all = new HashSet<PixelWindow>();
            if (WindowsHandler.current != null)
                foreach (var w in WindowsHandler.current.visibleWindows) if (w != null && w.IsVisible()) all.Add(w);
            // Fixed windows and content windows do not all register with WindowsHandler.
            foreach (var node in UiCapture.Current.Nodes)
            {
                var w = node.window ?? node.FindParentWindow();
                if (w != null && w.IsVisible() && Active(w.handler)) all.Add(w);
            }
            foreach (var dead in identities.Keys.Where(w => !all.Contains(w)).ToArray()) identities.Remove(dead);
            foreach (var w in all.OrderBy(w => w.handler == null ? 0 : w.handler.GetInstanceID()))
                if (!identities.ContainsKey(w)) identities[w] = "window:" + (++generation);
            var panelEntries = panels.Capture(register, hit => {
                var node = hit == null ? null : hit.GetComponentInParent<TreeNodeRender>();
                var owner = node == null ? null : (node.window ?? node.FindParentWindow());
                return owner != null && identities.ContainsKey(owner) ? identities[owner] : null;
            });
            var entries = new JArray();
            foreach (var window in all.OrderBy(w => identities[w], StringComparer.Ordinal).Take(128))
            {
                string id = identities[window];
                var rect = WindowRect(window);
                var close = Chrome(window, closeField);
                var background = Chrome(window, backgroundField);
                Vector2 closePoint, movePoint;
                bool closeReachable = Point(close, false, out closePoint);
                bool moveReachable = Point(background, true, out movePoint);
                bool hasDrag = background != null && background.eventHandler != null &&
                    background.eventHandler.mouseDragFunc != null && background.eventHandler.mouseDragFunc.Count > 0;
                bool busy = Busy(), canClose = !window.isLocked && !busy && closeReachable;
                bool canMove = window.canMove && !window.isLocked && !busy && hasDrag && moveReachable;
                bool canFocus = !window.isLocked && !busy && moveReachable;
                var blockers = new HashSet<string>(); int accessible = 0;
                foreach (float x in new[] { .1f, .5f, .9f }) foreach (float y in new[] { .1f, .5f, .9f })
                {
                    Transform hit;
                    bool reachable = Hit(window.handler, new Vector2(rect.x + rect.width * x, rect.y + rect.height * y), out hit);
                    if (reachable) accessible++;
                    else if (hit != null)
                    {
                        var other = hit.GetComponentInParent<TreeNodeRender>();
                        var owner = other == null ? null : (other.window ?? other.FindParentWindow());
                        blockers.Add(owner != null && identities.ContainsKey(owner) ? identities[owner] : (panels.Resolve(hit) ?? "other_ui"));
                    }
                }
                var available = new JArray();
                if (canClose)
                {
                    string action = "window_close:" + close.GetInstanceID(); available.Add(action);
                    register("window_close", close, "关闭窗口：" + window.titleString, "click", _ => {
                        Vector2 point;
                        if (window.isLocked || Busy() || !window.IsVisible() || !Point(close, false, out point)) return false;
                        string before = WindowState(window);
                        close.OnPointerClick(new PointerEventData(EventSystem.current) { position = point, button = PointerEventData.InputButton.Left, clickCount = 1 });
                        effect = new JObject { ["kind"] = "window_close", ["window_id"] = id, ["before"] = before,
                            ["open_after"] = window.IsVisible(), ["verified"] = !window.IsVisible(),
                            ["detail"] = window.IsVisible() ? "native_callback_returned_verify_confirmation_or_business_state" : "native_window_closed" };
                        refreshEffect = () => { effect["open_after"] = window.IsVisible(); effect["verified"] = !window.IsVisible(); };
                        return true;
                    });
                }
                if (canFocus)
                {
                    available.Add("window_focus:" + background.GetInstanceID());
                    register("window_focus", background, "置前窗口：" + window.titleString, "click", _ => {
                        Vector2 point;
                        if (window.isLocked || Busy() || !window.IsVisible() || !Point(background, true, out point)) return false;
                        long before = window.focusStamp;
                        window.ToFront(true);
                        effect = new JObject { ["kind"] = "window_focus", ["window_id"] = id, ["before_focus"] = before,
                            ["after_focus"] = window.focusStamp, ["verified"] = window.focusStamp != before };
                        return true;
                    });
                }
                if (canMove)
                {
                    available.Add("window_move:" + background.GetInstanceID());
                    register("window_move", background, "移动窗口：" + window.titleString + "（value为{dx,dy}，屏幕像素）", "text", value => {
                        Vector2 point;
                        if (!window.canMove || window.isLocked || Busy() || !window.IsVisible() || !Point(background, true, out point)) return false;
                        JObject arg;
                        try { arg = JObject.Parse(value ?? ""); } catch { return false; }
                        if (arg.Properties().Any(p => p.Name != "dx" && p.Name != "dy") || arg["dx"] == null || arg["dy"] == null ||
                            !(arg["dx"] is JValue) || !(arg["dy"] is JValue)) return false;
                        float dx, dy;
                        if (!Single.TryParse((string)arg["dx"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dx) ||
                            !Single.TryParse((string)arg["dy"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dy) ||
                            Single.IsNaN(dx) || Single.IsNaN(dy) || Single.IsInfinity(dx) || Single.IsInfinity(dy) ||
                            Math.Abs(dx) > Screen.width || Math.Abs(dy) > Screen.height || (dx == 0 && dy == 0)) return false;
                        Rect before = WindowRect(window);
                        var drag = new PointerEventData(EventSystem.current) { position = point, pressPosition = point,
                            button = PointerEventData.InputButton.Left, dragging = true };
                        try
                        {
                            background.OnPointerDown(drag); background.OnBeginDrag(drag);
                            drag.delta = new Vector2(dx, dy); drag.position = point + drag.delta; background.OnDrag(drag);
                        }
                        finally { background.OnEndDrag(drag); background.OnPointerUp(drag); }
                        Rect after = WindowRect(window);
                        var moved = after.position - before.position;
                        effect = new JObject { ["kind"] = "window_move", ["window_id"] = id, ["before"] = Bounds(before), ["after"] = Bounds(after),
                            ["requested_dx"] = dx, ["requested_dy"] = dy, ["actual_dx"] = moved.x, ["actual_dy"] = moved.y,
                            ["verified"] = moved.sqrMagnitude > .01f,
                            ["complete"] = (moved - new Vector2(dx, dy)).sqrMagnitude <= 1,
                            ["detail"] = "native_drag_and_bounds_constraints_applied" };
                        return true;
                    });
                }
                entries.Add(new JObject { ["id"] = id, ["family"] = "pixel", ["role"] = Role(window),
                    ["title"] = window.hasTitle ? window.titleString : "", ["open"] = true, ["bounds"] = Bounds(rect),
                    ["focus_stamp"] = window.focusStamp, ["sibling_index"] = window.rectTransform.GetSiblingIndex(),
                    ["locked"] = window.isLocked, ["important"] = window.isImportant,
                    ["sampled_accessible_points"] = accessible, ["sample_count"] = 9,
                    ["occlusion"] = accessible == 0 ? "no_sample_reachable" : accessible < 9 ? "partly_reachable" : "sampled_reachable",
                    ["blocked_by"] = new JArray(blockers.OrderBy(x => x)), ["can_move"] = canMove,
                    ["can_close"] = canClose, ["can_focus"] = canFocus, ["busy"] = busy,
                    ["policy"] = "explicit_only_until_family_business_and_read_state_verified", ["actions"] = available });
            }
            foreach (var panel in panelEntries) entries.Add(panel);
            return new JObject { ["entries"] = entries, ["total"] = all.Count + panels.Total, ["complete"] = all.Count <= 128 && panels.Total <= 128,
                ["coordinate_space"] = "unity_screen_pixels_bottom_left", ["screen_width"] = Screen.width, ["screen_height"] = Screen.height,
                ["coverage"] = "pixel_storeui_paper_and_native_draggable_panels_unclassified_families_explicit_only",
                ["occlusion_method"] = "sampled_raycast_not_full_pixel_coverage" };
        }
        private static string WindowState(PixelWindow window) { return window.IsVisible() ? "open" : "closed"; }
    }
}
