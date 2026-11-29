using System;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    // Read the active drawable, not GetWaterPurity, GetLiquidParts or the debug tooltip.
    internal static class WaterAppearance
    {
        private static readonly Regex FillSprite = new Regex(
            @"^(?:mini|small|normal|large|xl|pitcher)_(blue|dark|red)_(?:10|25|50|75|100)(?:\(Clone\))?$",
            RegexOptions.CultureInvariant);

        internal static JObject Read(GameItemElement item, string tooltip)
        {
            string prefix;
            switch (item.identifier)
            {
                case "mini_bottle": prefix = "mini_"; break;
                case "small_bottled_water": prefix = "small_"; break;
                case "bottled_water": prefix = "normal_"; break;
                case "large_bottled_water": prefix = "large_"; break;
                case "water_jug": prefix = "xl_"; break;
                case "water_pitcher": prefix = "pitcher_"; break;
                default: return Unavailable("not_supported_water_container");
            }
            if (item.unitCount != 1) return Unavailable("single_water_container_required");
            if (WaterHelper.IsEmpty(item)) return Unavailable("empty_container");
            var drawables = item.GetActiveInnateSpriteMods()
                .Select(node => node == null ? null : node.image)
                .Where(image => image != null && image.isActiveAndEnabled && !image.canvasRenderer.cull && image.color.a > .02f)
                .Select(image => new { Image = image, Sprite = image.overrideSprite })
                .Where(row => row.Sprite != null && row.Sprite.name.StartsWith(prefix, StringComparison.Ordinal) && FillSprite.IsMatch(row.Sprite.name))
                .Take(2).ToArray();
            if (drawables.Length != 1) return Unavailable("no_unambiguous_visible_liquid_sprite");
            var sprite = drawables[0];
            string family = FillSprite.Match(sprite.Sprite.name).Groups[1].Value;
            string label = ReadLabel(tooltip);
            // Verified REV13 counterexample: 98.00% basewater can render dark
            // just below the native blue hue threshold. Keep a guard band there.
            Color.RGBToHSV(sprite.Image.color, out float hue, out float saturation, out float value);
            hue *= 360f;
            bool borderline = family == "dark" && hue >= 165f && hue <= 175f && saturation >= .25f && value >= 166f / 255f;
            bool discolored = family == "red" || family == "dark" && !borderline;
            bool claimsDrinkable = label != null && new[] { WaterFeatureHelper.BASE_WATER_INDEX,
                WaterFeatureHelper.HIGH_QUALITY_WATER_INDEX, WaterFeatureHelper.PURE_WATER_INDEX }
                .Any(index => label == WaterFeatureHelper.WATER_DISPLAY_LOCALIZED[index]);
            return new JObject
            {
                ["available"] = true, ["source"] = "native_visible_liquid_overlay",
                ["sprite"] = sprite.Sprite.name, ["color_family"] = family,
                ["tint_rgb"] = "#" + ColorUtility.ToHtmlStringRGB(sprite.Image.color),
                ["declared_label"] = label,
                ["assessment"] = borderline ? "ambiguous_dark_tint" : !discolored ? "no_obvious_discoloration" :
                    claimsDrinkable ? "suspected_overlabel" : "discolored",
                ["is_measurement"] = false, ["strip_used"] = false
            };
        }

        private static string ReadLabel(string tooltip)
        {
            string prefix = Regex.Replace(LocHelper.GetLocalizedMechanic("mech_label_tooltip_prefix"), "<[^>]*>", "").Trim();
            if (prefix.Length == 0 || string.IsNullOrEmpty(tooltip)) return null;
            var labels = Regex.Replace(tooltip, "<[^>]*>", "").Split('\n').Select(line => line.Trim())
                .Where(line => line.StartsWith(prefix, StringComparison.Ordinal)).Select(line => line.Substring(prefix.Length).Trim())
                .Where(line => line.Length > 0).Take(2).ToArray();
            return labels.Length == 1 ? labels[0] : null;
        }

        private static JObject Unavailable(string reason) => new JObject { ["available"] = false, ["reason"] = reason,
            ["is_measurement"] = false, ["strip_used"] = false };
    }
}
