using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace APIbridge
{
    internal sealed class SpeedAccess
    {
        private const string SpeedMod = "nicokobo.speed-up";
        private readonly Dictionary<string, object> original = new Dictionary<string, object>();
        private ModConfig Config { get { return ModConfig.Find(SpeedMod); } }
        private static readonly string[] Keys = { "Enabled", "SpeedMultiplier", "QueueDelayMultiplier", "ClientAnimEnabled", "ClientArriveSpeed", "ClientLeaveSpeed", "GlobalSpeedEnabled", "GlobalSpeedMultiplier", "InstantText" };
        internal JObject Read()
        {
            var config = Config;
            var data = new JObject { ["mod_id"] = SpeedMod, ["available"] = config != null && config.Get("GlobalSpeedMultiplier") != null,
                ["actual_time_scale"] = Time.timeScale, ["in_game"] = EmporiumEntry.Instance != null && PlayerStore.HasInstance,
                ["restore_available"] = original.Count != 0 };
            if (config != null) foreach (string key in Keys)
            {
                var value = config.Get(key)?.BoxedValue;
                data[key] = value == null ? JValue.CreateNull() : JToken.FromObject(value);
            }
            return data;
        }
        internal void Set(JObject args)
        {
            var config = Config;
            if (config == null || config.Get("GlobalSpeedMultiplier") == null) throw new InvalidOperationException("speed_up_mod_not_initialized");
            var numbers = new Dictionary<string, Tuple<string, float, float>> {
                ["global"] = Tuple.Create("GlobalSpeedMultiplier", .5f, 10f),
                ["dialogue"] = Tuple.Create("SpeedMultiplier", 1f, 32f),
                ["queue"] = Tuple.Create("QueueDelayMultiplier", 1f, 32f),
                ["arrive"] = Tuple.Create("ClientArriveSpeed", 1f, 8f),
                ["leave"] = Tuple.Create("ClientLeaveSpeed", 1f, 8f) };
            if (args.Properties().Any(p => !numbers.ContainsKey(p.Name) && p.Name != "instant_text" && p.Name != "enabled"))
                throw new ArgumentException("unsupported_speed_argument");
            foreach (var pair in numbers) if (args[pair.Key] != null)
            {
                float value = (float)args[pair.Key];
                if (float.IsNaN(value) || float.IsInfinity(value) || value < pair.Value.Item2 || value > pair.Value.Item3 || !(config.Get(pair.Value.Item1) is ConfigEntry<float>))
                    throw new ArgumentException("invalid_speed:" + pair.Key);
            }
            foreach (string key in new[] { "instant_text", "enabled" })
                if (args[key] != null && args[key].Type != JTokenType.Boolean) throw new ArgumentException("boolean_required:" + key);
            if (original.Count == 0) foreach (string key in Keys) if (config.Get(key) != null) original[key] = config.Get(key).BoxedValue;
            OperationBoundary.Touch();
            foreach (var pair in numbers) if (args[pair.Key] != null) ((ConfigEntry<float>)config.Get(pair.Value.Item1)).Set((float)args[pair.Key]);
            if (args["instant_text"] != null) ((ConfigEntry<bool>)config.Get("InstantText")).Set((bool)args["instant_text"]);
            bool on = (bool?)args["enabled"] ?? true;
            ((ConfigEntry<bool>)config.Get("Enabled")).Set(on);
            ((ConfigEntry<bool>)config.Get("ClientAnimEnabled")).Set(on);
            ((ConfigEntry<bool>)config.Get("GlobalSpeedEnabled")).Set(on);
        }
        internal void Restore()
        {
            var config = Config;
            if (config == null) return;
            if (original.Count > 0) OperationBoundary.Touch();
            foreach (var pair in original)
            {
                if (pair.Value is bool b && config.Get(pair.Key) is ConfigEntry<bool> boolean) boolean.Set(b);
                else if (pair.Value is float f && config.Get(pair.Key) is ConfigEntry<float> number) number.Set(f);
            }
            original.Clear();
        }
    }
}
