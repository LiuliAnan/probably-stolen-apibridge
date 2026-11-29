using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // Language-independent ID, observed only for the native ending overlay in this scene.
    [HarmonyPatch(typeof(GameOverUIManager), nameof(GameOverUIManager.SetEnding))]
    internal static class EndingObservation
    {
        private sealed class Outcome { internal string Id; }
        private static readonly ConditionalWeakTable<GameOverUIManager, Outcome> seen =
            new ConditionalWeakTable<GameOverUIManager, Outcome>();

        internal static void Postfix(GameOverUIManager __instance, string __0)
        {
            if (__instance == null) return;
            seen.GetValue(__instance, _ => new Outcome()).Id = __0;
        }

        internal static JObject Inspect()
        {
            var ui = GameOverUIManager.Instance;
            if (ui == null || !ui.IsShowing || ui.uiPanel == null || !ui.uiPanel.activeInHierarchy)
                return new JObject { ["visible"] = false };
            return new JObject { ["visible"] = true,
                ["id"] = seen.TryGetValue(ui, out var current) ? current.Id : null,
                ["reason_text"] = ui.reason != null && ui.reason.gameObject.activeInHierarchy ? ui.reason.text : null,
                ["can_continue_shown"] = ui.continuePlayButton != null && ui.continuePlayButton.activeInHierarchy,
                ["source"] = "open_native_game_over_UI_and_its_SetEnding_callback" };
        }
    }
}
