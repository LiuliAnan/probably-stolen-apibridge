using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;

namespace APIbridge
{
    // Project the artwork actually enabled by native magnifier UI. Never read target tags/answer checks.
    internal sealed class InspectionAccess
    {
        private readonly ItemSurface items;
        private GameItemElement tool, target;
        private long sequence;
        internal InspectionAccess(ItemSurface i) { items = i; }
        internal void Bind(GameItem source, GameItem item)
        {
            var ui = InspectionUIManager.Instance;
            if (source.identifier == "magnifier" && ui != null && ui.panel.activeInHierarchy && ui.currentInspectingItem == item)
            { tool = source as GameItemElement; target = item as GameItemElement; sequence++; }
        }
        private static bool Active(GameObject obj) { return obj != null && obj.activeInHierarchy; }
        private static string Clean(string value) { return Regex.Replace(value ?? "", "<[^>]+>", ""); }
        private static int[] Enabled(List<GameObject> objects)
        { return objects.Select((o, n) => new { o, n }).Where(p => Active(p.o)).Select(p => p.n).ToArray(); }
        private static void Part(JArray parts, string name, List<GameObject> objects, bool standardZero = false, bool baseLayer = false)
        {
            var indices = Enabled(objects); var variants = baseLayer ? indices.Where(i => i > 0).ToArray() : indices;
            bool issue = standardZero && (baseLayer ? variants.Length > 0 : indices.Length != 1 || indices[0] != 0);
            parts.Add(new JObject { ["part"] = name, ["present"] = indices.Length > 0,
                ["active_variants"] = new JArray(indices), ["term"] = !standardZero ? name + "：已读取可见样式" :
                    issue ? name + (indices.Length == 0 ? "：缺失" : "：与标准样式不同") : name + "：标准样式",
                ["visible_issue"] = standardZero ? new JValue(issue) : JValue.CreateNull() });
        }
        internal JObject Read(JObject args)
        {
            var item = items.Resolve((string)args["item_id"], (string)args["item_token"]); return Read(item);
        }
        internal JObject Read(GameItem item)
        {
            var ui = InspectionUIManager.Instance;
            if (tool == null || target == null || item != target || tool.IsDestroyed() || target.IsDestroyed() ||
                ui == null || !Active(ui.panel) || ui.currentInspectingItem != target)
                return new JObject { ["available"] = false, ["reason"] = "use_actual_magnifier_on_this_item_first" };
            var parts = new JArray(); var text = new JObject(); string family = null;
            var cigarette = new[] { ui.cigaretteUISmall, ui.cigaretteUILarge }.FirstOrDefault(c => c != null && Active(c.gameObject));
            var stamp = new[] { ui.stampUISmall, ui.stampUILarge }.FirstOrDefault(c => c != null && Active(c.gameObject));
            var injector = new[] { ui.injectorUISmall, ui.injectorUILarge }.FirstOrDefault(c => c != null && Active(c.gameObject));
            var berry = new[] { ui.insBerryUISmall, ui.insBerryUILarge }.FirstOrDefault(c => c != null && Active(c.gameObject));
            if (cigarette != null)
            {
                family = "cigarette"; Part(parts, "封条", cigarette.seals, true); Part(parts, "字体印刷", cigarette.letterings, true);
                Part(parts, "商标", cigarette.logos, true); Part(parts, "包装颜色", cigarette.boxes, true, true);
            }
            else if (stamp != null)
            {
                family = "food_stamp"; text["amount"] = Clean(stamp.amount.text);
                Part(parts, "防伪商标", stamp.logos, true); Part(parts, "芯片", stamp.chips, true); Part(parts, "字体印刷", stamp.letterings, true);
                int amount; var match = Regex.Match(Clean(stamp.amount.text), @"\d+");
                if (match.Success && int.TryParse(match.Value, out amount))
                {
                    bool denomination = new[] { 40, 80, 120, 160, 200 }.Contains(amount);
                    parts.Add(new JObject { ["part"] = "票面额度", ["visible_issue"] = !denomination,
                        ["term"] = denomination ? "票面额度符合原版常见规格" : "票面额度不符合原版常见规格" });
                    var seals = Enabled(stamp.seals); bool issue = amount >= 160 ? seals.Length != 1 || seals[0] != 0 : seals.Length != 0;
                    parts.Add(new JObject { ["part"] = "防伪封印", ["active_variants"] = new JArray(seals), ["visible_issue"] = issue,
                        ["term"] = issue ? "防伪封印与票面额度要求不符" : "防伪封印与票面额度一致" });
                }
                else Part(parts, "防伪封印", stamp.seals);
            }
            else if (injector != null)
            {
                family = "injector"; text["serial"] = Clean(injector.serialTMP.text); text["company"] = Clean(injector.companyTMP.text); text["model"] = Clean(injector.modelTMP.text);
                Part(parts, "指示器", injector.display); Part(parts, "液体颜色", injector.color); Part(parts, "管体外观", injector.broken);
            }
            else if (berry != null)
            {
                family = "berry";
                foreach (var pair in new[] { Tuple.Create("正常果实", berry.normal), Tuple.Create("未成熟一型", berry.under1), Tuple.Create("未成熟二型", berry.under2), Tuple.Create("过熟", berry.over1), Tuple.Create("霉变", berry.mold), Tuple.Create("偏小", berry.small) })
                    if (Active(pair.Item2)) parts.Add(new JObject { ["part"] = "果实外观", ["term"] = pair.Item1, ["visible_issue"] = pair.Item1 != "正常果实" });
            }
            else
            {
                // Remaining families expose fixed native visual groups and their literal UI text.
                var families = new Component[] { ui.fuelUISmall, ui.fuelUILarge, ui.ribwichUISmall, ui.ribwichUILarge, ui.appHandUISmall, ui.appHandUILarge };
                var component = families.FirstOrDefault(c => c != null && Active(c.gameObject));
                if (component != null)
                {
                    family = component is FuelUI ? "fuel" : component is RibwichUI ? "ribwich" : "prosthetic_hand";
                    var hand = component as AppHandUI; var sandwich = component as RibwichUI;
                    var fuel = component as FuelUI;
                    if (fuel != null)
                    {
                        foreach (var pair in new[] { Tuple.Create("燃料颜色", "colorDictionary"), Tuple.Create("燃料标识", "logoDictionary"), Tuple.Create("容器状态", "conditionDictionary"), Tuple.Create("燃料封印", "sealDictionary") })
                        {
                            var values = (Dictionary<string, GameObject>)typeof(FuelUI).GetField(pair.Item2, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(fuel);
                            Part(parts, pair.Item1, values.Values.ToList());
                        }
                    }
                    if (hand != null)
                    {
                        Part(parts, "钢制手部", hand.steelHands); Part(parts, "钢制附加件", hand.steelAddons);
                        Part(parts, "钢制完整接口", hand.steelFullInterfaces); Part(parts, "钢制符号接口", hand.steelSymbolInterfaces);
                        Part(parts, "碳制手部", hand.carbonHands); Part(parts, "碳制附加件", hand.carbonAddons);
                        Part(parts, "碳制完整接口", hand.carbonFullInterfaces); Part(parts, "碳制符号接口", hand.carbonSymbolInterfaces);
                        Part(parts, "金制手部", hand.goldHands); Part(parts, "金制附加件", hand.goldAddons);
                        Part(parts, "金制完整接口", hand.goldFullInterfaces); Part(parts, "金制符号接口", hand.goldSymbolInterfaces);
                    }
                    if (sandwich != null)
                    {
                        Part(parts, "顶部面包", sandwich.topBun); Part(parts, "包装纸", sandwich.wrap); Part(parts, "腌黄瓜", sandwich.pickles);
                        Part(parts, "生产商商标", sandwich.davreLogo); Part(parts, "食品商标", sandwich.ribwichLogo);
                    }
                    var texts = component.GetComponentsInChildren<TMP_Text>().Where(t => Active(t.gameObject)).Select(t => Clean(t.text));
                    text["visible_texts"] = new JArray(texts);
                }
            }
            bool issueFound = parts.OfType<JObject>().Any(p => (bool?)p["visible_issue"] == true);
            return new JObject { ["available"] = true, ["item_id"] = items.Identity(target), ["tool_item_id"] = items.Identity(tool),
                ["inspection_sequence"] = sequence, ["family"] = family, ["parts"] = parts, ["text"] = text,
                ["assessment"] = issueFound ? "visible_anomaly_observed" : family == "cigarette" || family == "food_stamp" ? "matches_audited_visible_patterns" : "visible_features_only",
                ["source"] = "active_native_magnifier_UI_artwork_and_text", ["vision_model_used"] = false,
                ["sample_mode"] = "native_inspection_UI_snapshot_reinspect_after_item_changes",
                ["hidden_answer_read"] = false, ["read_at_ms"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        }
        internal JObject Close()
        {
            var ui = InspectionUIManager.Instance;
            if (ui != null && Active(ui.panel)) { OperationBoundary.Touch(); ui.CloseUI(); }
            tool = target = null; return new JObject { ["open"] = false };
        }
    }
}

