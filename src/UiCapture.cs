using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace APIbridge
{
    // Only valid during one synchronous, read-only capture on Unity's thread.
    // Disposal in finally prevents stale visibility/hits from authorizing an action.
    internal sealed class UiCapture : IDisposable
    {
        internal static UiCapture Current { get; private set; }
        private readonly UiCapture previous;
        internal readonly Dictionary<Component, bool> Visibility = new Dictionary<Component, bool>();
        internal readonly Dictionary<Transform, bool> HierarchyVisibility = new Dictionary<Transform, bool>();
        internal readonly Dictionary<Component, RectTransform> VisualRects = new Dictionary<Component, RectTransform>();
        internal readonly Dictionary<Component, Vector2> Points = new Dictionary<Component, Vector2>();
        internal readonly Dictionary<RectTransform, Rect> Rects = new Dictionary<RectTransform, Rect>();
        private readonly Dictionary<Vector2, Transform> topHits = new Dictionary<Vector2, Transform>();
        private static readonly List<RaycastResult> hits = new List<RaycastResult>(64);
        private static PointerEventData pointer;
        private static EventSystem eventSystem;
        private SceneDiscovery discovery;
        internal SceneDiscovery Discovery => discovery ?? (discovery = new SceneDiscovery());
        internal IReadOnlyList<TreeNodeRender> Nodes => Discovery.Nodes;
        internal IReadOnlyList<TMP_Text> Texts => Discovery.Texts;

        // Every requested type is a MonoBehaviour. Ask Unity for the same active-scene
        // population once, then restore the per-type InstanceID order of FindObjectsOfType.
        // This index belongs to one capture; neither discoveries nor raycasts cross frames.
        internal sealed class SceneDiscovery
        {
            internal readonly List<TreeNodeRender> Nodes = new List<TreeNodeRender>();
            internal readonly List<TMP_Text> Texts = new List<TMP_Text>();
            internal readonly List<Button> Buttons = new List<Button>();
            internal readonly List<TMP_InputField> TmpInputs = new List<TMP_InputField>();
            internal readonly List<InputField> LegacyInputs = new List<InputField>();
            internal readonly List<Slider> Sliders = new List<Slider>();
            internal readonly List<Toggle> Toggles = new List<Toggle>();
            internal readonly List<StorePhoneObject> Phones = new List<StorePhoneObject>();
            internal readonly List<NewsPaper> Newspapers = new List<NewsPaper>();
            internal readonly List<StoreBell> Bells = new List<StoreBell>();
            internal readonly List<StoreBedroll> Bedrolls = new List<StoreBedroll>();

            internal SceneDiscovery()
            {
                using (PerformanceMetrics.Measure("ui_discovery"))
                {
                    foreach (var component in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    {
                        switch (component)
                        {
                            case TreeNodeRender node: Nodes.Add(node); break;
                            case TMP_Text text: Texts.Add(text); break;
                            case Button button: Buttons.Add(button); break;
                            case TMP_InputField input: TmpInputs.Add(input); break;
                            case InputField legacy: LegacyInputs.Add(legacy); break;
                            case Slider slider: Sliders.Add(slider); break;
                            case Toggle toggle: Toggles.Add(toggle); break;
                            case StorePhoneObject phone: Phones.Add(phone); break;
                            case NewsPaper paper: Newspapers.Add(paper); break;
                            case StoreBell bell: Bells.Add(bell); break;
                            case StoreBedroll bedroll: Bedrolls.Add(bedroll); break;
                        }
                    }
                    Sort(Nodes); Sort(Texts); Sort(Buttons); Sort(TmpInputs); Sort(LegacyInputs);
                    Sort(Sliders); Sort(Toggles); Sort(Phones); Sort(Newspapers); Sort(Bells); Sort(Bedrolls);
                }
#if APIBRIDGE_VERIFY_UI_DISCOVERY
                var verifyTiming = PerformanceMetrics.Measure("ui_discovery_verify");
                Verify(Nodes); Verify(Texts); Verify(Buttons); Verify(TmpInputs); Verify(LegacyInputs);
                Verify(Sliders); Verify(Toggles); Verify(Phones); Verify(Newspapers); Verify(Bells); Verify(Bedrolls);
                verifyTiming.Dispose(); // Recorded only if every group matched.
#endif
            }

            private static void Sort<T>(List<T> list) where T : MonoBehaviour
            { list.Sort((a, b) => a.GetInstanceID().CompareTo(b.GetInstanceID())); }

#if APIBRIDGE_VERIFY_UI_DISCOVERY
            private static void Verify<T>(List<T> list) where T : MonoBehaviour
            {
                var old = UnityEngine.Object.FindObjectsOfType<T>();
                if (list.Count != old.Length)
                    throw new InvalidOperationException($"UI discovery count mismatch for {typeof(T).Name}: {list.Count} != {old.Length}");
                for (int i = 0; i < old.Length; i++)
                    if (list[i].GetInstanceID() != old[i].GetInstanceID())
                        throw new InvalidOperationException($"UI discovery identity/order mismatch for {typeof(T).Name} at {i}");
            }
#endif
        }
        internal UiCapture() { previous = Current; Current = this; }
        public void Dispose() { Current = previous; }
        internal static Transform TopHit(Vector2 point)
        {
            var system = EventSystem.current;
            if (system == null) return null;
            Transform hit;
            var capture = Current;
            if (capture != null && capture.topHits.TryGetValue(point, out hit)) return hit;
            if (eventSystem != system || pointer == null) { eventSystem = system; pointer = new PointerEventData(system); }
            pointer.Reset(); pointer.position = point;
            hits.Clear(); PerformanceMetrics.Raycasts++;
            using (PerformanceMetrics.Measure("raycast_native")) system.RaycastAll(pointer, hits);
            hit = hits.Count == 0 ? null : hits[0].gameObject.transform;
            if (capture != null) capture.topHits[point] = hit;
            return hit;
        }
    }
}
