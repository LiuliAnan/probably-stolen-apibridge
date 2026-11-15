using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace APIbridge
{
    // REV12 native diagnostic surfaces. Reading never calls a hidden answer/feature getter.
    internal sealed class ToolAccess
    {
        private sealed class Binding
        {
            internal GameItemElement Tool, Target;
            internal string Kind, Invalid;
            internal long Sequence;
            internal GameItem[] Silhouettes;
        }
        private readonly ItemSurface items;
        private readonly WorkbenchAccess bench;
        private readonly Dictionary<string, Binding> bindings = new Dictionary<string, Binding>();
        private long sequence;
        internal ToolAccess(ItemSurface i, WorkbenchAccess b) { items = i; bench = b; }
        internal JObject Catalog()
        {
            var rows = new JArray();
            foreach (var pair in new[] { Tuple.Create("magnifier", "inspection.read"), Tuple.Create("aquascan", "water.inspect"),
                Tuple.Create("plant_analyser", "tools.read"), Tuple.Create("water_test_strip", "tools.read"), Tuple.Create("chem_scanner", "tools.read"), Tuple.Create("xray_scanner", "tools.read"),
                Tuple.Create("gene_scanner", "items.toggle_then_tools.genetics"), Tuple.Create("aug_scanner", "items.activate_then_native_tooltip_for_current_customer"),
                Tuple.Create("metal_scanner", "passive_afterhours_scavenging_not_item_identification") })
                rows.Add(new JObject { ["tool_identifier"] = pair.Item1, ["result_route"] = pair.Item2,
                    ["consumption_policy"] = "native_callbacks_only_see_tool_tooltip", ["test_coverage"] = pair.Item1 == "plant_analyser" ? "docs/S4CF-VALIDATION-20261113.zh-CN.md" : "docs/S3B-VALIDATION-20261108.zh-CN.md" });
            return new JObject { ["tools"] = rows, ["vision_model_used"] = false,
                ["scope"] = "REV13_diagnostics_explicit_rows_not_every_tool_or_machine_in_game" };
        }
        internal static string Kind(GameItem source)
        {
            switch (source.identifier)
            {
                case "plant_analyser": return "plant";
                case "water_test_strip": return "water_strip";
                case "chem_scanner": return "chemical";
                case "xray_scanner": return "xray";
                default: return null;
            }
        }
        internal static bool Diagnostic(GameItem source)
        { return Kind(source) != null || source.identifier == "aquascan" || source.identifier == "magnifier"; }
        internal static string Clean(string value) { return Regex.Replace(value ?? "", "<[^>]+>", ""); }
        private static bool Active(GameObject o) { return o != null && o.activeInHierarchy; }
        internal void Invalidate(GameItem item, string reason)
        { foreach (var b in bindings.Values.Where(b => b.Target == item)) b.Invalid = reason; }
        internal void InvalidateAll(string reason)
        { foreach (var b in bindings.Values) b.Invalid = reason; }
        internal void Bind(GameItemElement source, GameItemElement target)
        {
            string kind = Kind(source);
            bool bound = kind == "plant" ? Active(PlantAnalyserUIManager.Instance?.UIPanel) && PlantAnalyserUIManager.Instance.currentItem == target : kind == "water_strip" ? Active(WaterStripUIManager.Instance?.panel) && WaterStripUIManager.Instance.currentWaterContainer == target :
                kind == "chemical" ? Active(ChemScannerUIManager.Instance?.panel) && ChemScannerUIManager.Instance.currentScannedItem == target :
                kind == "xray" && EmporiumEntry.Instance.responseWindowClosable.IsVisible();
            if (kind == null || !bound) return;
            bindings[items.Identity(source)] = new Binding { Tool = source, Target = target, Kind = kind, Sequence = ++sequence,
                Silhouettes = kind == "xray" ? EmporiumEntry.Instance.responseInventoryClosable.childItems.ToArray() : null };
        }
        internal JObject Read(JObject args)
        {
            string toolId = (string)args["tool_item_id"], targetId = (string)args["item_id"];
            if (string.IsNullOrEmpty(toolId) || string.IsNullOrEmpty(targetId)) throw new ArgumentException("tool_item_id_and_item_id_required");
            Binding b;
            if (!bindings.TryGetValue(toolId, out b) || items.Identity(b.Target) != targetId)
                return new JObject { ["available"] = false, ["reason"] = "use_this_actual_tool_on_this_exact_target_first" };
            return Read(b);
        }
        internal JObject Read(GameItemElement source, GameItemElement target)
        {
            Binding b;
            return bindings.TryGetValue(items.Identity(source), out b) && b.Target == target ? Read(b) :
                new JObject { ["available"] = false, ["reason"] = "no_bound_diagnostic_result" };
        }
        private JObject Read(Binding b)
        {
            if (b.Invalid != null || b.Tool.IsDestroyed() || b.Target.IsDestroyed())
                return new JObject { ["available"] = false, ["reason"] = b.Invalid ?? "instance_destroyed_retest" };
            var result = new JObject { ["available"] = true, ["kind"] = b.Kind, ["item_id"] = items.Identity(b.Target),
                ["tool_item_id"] = items.Identity(b.Tool), ["scan_sequence"] = b.Sequence,
                ["read_at_ms"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["precision"] = "native_display_only",
                ["hidden_answer_read"] = false, ["vision_model_used"] = false };
            if (b.Kind == "plant")
            {
                var ui = PlantAnalyserUIManager.Instance;
                if (!Active(ui?.UIPanel) || ui.currentItem != b.Target) return Unavailable();
                ui.Refresh();
                result["title"] = Clean(ui.titleTMP.text);
                result["nutriment_range"] = Clean(ui.nutrimentRangeTMP.text);
                result["nutrient_use"] = Clean(ui.nutrientUseTMP.text);
                result["contaminant_sensitivity"] = Clean(ui.contaminantSensitivityTMP.text);
                result["water_usage"] = Clean(ui.waterUsageTMP.text);
                result["growth_status"] = ui.growthScoreImage.gameObject.activeInHierarchy ? Clean(ui.body2TMP.text) : null;
            }
            else if (b.Kind == "water_strip")
            {
                var ui = WaterStripUIManager.Instance;
                if (!Active(ui?.panel) || ui.currentWaterContainer != b.Target) return Unavailable();
                result["tested"] = Clean(ui.testedTMP.text); result["labelled"] = Clean(ui.labelTMP.text);
                result["purity_display"] = Clean(ui.purityTMP.text); result["sample_mode"] = "single_use_strip_snapshot";
                result["source"] = "actual_native_water_strip_panel";
                result["can_match_label"] = ui.matchButton.gameObject.activeInHierarchy && ui.matchButton.IsInteractable();
            }
            else if (b.Kind == "chemical")
            {
                var ui = ChemScannerUIManager.Instance;
                if (!Active(ui?.panel) || ui.currentScannedItem != b.Target) return Unavailable();
                ui.RefreshUI();
                result["product_name"] = Clean(ui.productNameTMP.text); result["tested"] = Clean(ui.testedTMP.text);
                result["labelled"] = Clean(ui.labelTMP.text); result["components_text"] = Clean(ui.contaminantTMP.text);
                result["total_volume_display"] = Clean(ui.totalVolumeTMP.text); result["sample_mode"] = "live_native_refresh";
                result["effects"] = BusinessAccess.Texts(ui.panel.transform); result["source"] = "actual_native_chemical_scanner_panel";
                result["can_match_label"] = ui.matchButton.gameObject.activeInHierarchy && ui.matchButton.IsInteractable();
            }
            else
            {
                var entry = EmporiumEntry.Instance;
                if (!entry.responseWindowClosable.IsVisible() || !entry.responseInventoryClosable.childItems.SequenceEqual(b.Silhouettes)) return Unavailable();
                result["silhouettes"] = new JArray(b.Silhouettes.Select(i => new JObject { ["label"] = i.GetDisplayName(true),
                    ["occupied_cells"] = LayoutAccess.Cells(i.modifiedShape) }));
                result["source"] = "actual_native_xray_blackout_choices"; result["sample_mode"] = "silhouettes_only_no_contents_identifiers";
            }
            bench.Knowledge.Remember(b.Target, b.Kind, result); return result;
        }
        private static JObject Unavailable() { return new JObject { ["available"] = false, ["reason"] = "bound_native_panel_closed_or_target_changed" }; }
        internal JObject Close(JObject args)
        {
            string kind = (string)args["kind"];
            if (kind != "plant" && kind != "water_strip" && kind != "chemical" && kind != "xray") throw new ArgumentException("kind_plant_water_strip_chemical_or_xray");
            bool bound = bindings.Values.Any(b => b.Kind == kind && (kind == "plant" ? Active(PlantAnalyserUIManager.Instance?.UIPanel) && PlantAnalyserUIManager.Instance.currentItem == b.Target : kind == "water_strip" ? Active(WaterStripUIManager.Instance?.panel) && WaterStripUIManager.Instance.currentWaterContainer == b.Target :
                kind == "chemical" ? Active(ChemScannerUIManager.Instance?.panel) && ChemScannerUIManager.Instance.currentScannedItem == b.Target :
                EmporiumEntry.Instance.responseWindowClosable.IsVisible() && EmporiumEntry.Instance.responseInventoryClosable.childItems.SequenceEqual(b.Silhouettes)));
            if (bound)
            {
                OperationBoundary.Touch();
                if (kind == "plant") PlantAnalyserUIManager.Instance.HideUI();
                else if (kind == "water_strip") WaterStripUIManager.Instance.Close();
                else if (kind == "chemical") ChemScannerUIManager.Instance.Close();
                else EmporiumEntry.Instance.HideResponseWindow();
            }
            return new JObject { ["open"] = false, ["kind"] = kind, ["closed_bound_panel"] = bound };
        }
        internal JObject Match(JObject args)
        {
            if ((bool?)bench.Measurement()["available"] == true && bench.Measurement()["tool_item_id"]?.ToString() == (string)args["tool_item_id"] &&
                bench.Measurement()["item_id"]?.ToString() == (string)args["item_id"])
            {
                var scanner = WaterScannerUIManager.Instance;
                if (!scanner.matchButton.gameObject.activeInHierarchy || !scanner.matchButton.IsInteractable() || !bench.Reachable(scanner.matchButton))
                    throw new InvalidOperationException("native_water_match_not_available");
                OperationBoundary.Touch(); scanner.matchButton.onClick.Invoke();
                var measured = bench.Measurement();
                return new JObject { ["status"] = "completed", ["item_id"] = args["item_id"], ["measurement"] = measured,
                    ["verified"] = !scanner.matchButton.gameObject.activeInHierarchy, ["label_is_measurement"] = false };
            }
            var evidence = Read(args);
            if ((bool?)evidence["available"] != true || (bool?)evidence["can_match_label"] != true)
                throw new InvalidOperationException("fresh_actual_detection_and_native_match_required");
            var b = bindings[(string)args["tool_item_id"]];
            // A strip stores old purity, while native OnMatch consults live truth. Never permit that gap.
            if (b.Kind == "water_strip")
                throw new InvalidOperationException("strip_is_historical_use_live_aquascan_or_chemical_match");
            var ui = ChemScannerUIManager.Instance;
            if (!bench.Reachable(ui.matchButton)) throw new InvalidOperationException("native_match_button_not_reachable");
            OperationBoundary.Touch(); ui.matchButton.onClick.Invoke();
            var after = Read(b);
            return new JObject { ["status"] = "completed", ["item_id"] = items.Identity(b.Target), ["measurement"] = after,
                ["label_action"] = "native_match_current_measurement", ["label_is_measurement"] = false };
        }
        internal JObject Gene(JObject args)
        {
            var source = items.Resolve((string)args["tool_item_id"], null);
            var target = items.Resolve((string)args["item_id"], null);
            if (source.identifier != "gene_scanner" || !GeneralHelper.IsItemEffectivelyOwned(source) ||
                !source.IsTag("IS_ITEM_TOGGLE_ON_TAG") || !PlantGeneticsHelper.IsScannerOn())
                return new JObject { ["available"] = false, ["reason"] = "actual_owned_gene_scanner_must_be_on" };
            if (!target.IsTag("SEED_ITEM_TAG") || HydroponicHelper.GetPlant(target) == null)
                throw new InvalidOperationException("native_gene_tooltip_requires_supported_seed");
            var text = new RichTextBuilder(); PlantGeneticsHelper.CreateSeedGeneticsTooltip(text, target);
            var evidence = new JObject { ["available"] = true, ["kind"] = "genetics", ["item_id"] = items.Identity(target),
                ["tool_item_id"] = items.Identity(source), ["terms_text"] = Clean(text.Build().nakedText),
                ["source"] = "native_seed_tooltip_with_actual_scanner_on", ["hidden_answer_read"] = false,
                ["read_at_ms"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            bench.Knowledge.Remember(target, "genetics", evidence); return evidence;
        }
    }
}
