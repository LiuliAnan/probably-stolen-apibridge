using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace APIbridge
{
    // REV13: use the same visible registries and native menu callbacks as the three new-game screens.
    // Do not assign NewGameData selections or insert perks directly.
    internal sealed class NewGameAccess
    {
        private JObject offer;
        private long offerEpoch;
        private MainMenuUIController offerMenu;
        // REV13: ordered native catalog pages (specialization strip, perks grid, difficulty plates).
        private const int MaxMenuPages = 64, ScenariosPerPage = 10, PerksPerPage = 36, DifficultiesPerPage = 3;
        internal void Invalidate() { offer = null; offerMenu = null; }
        private static bool FirstRun => SaveFiles.IndexLoad("totalRunCount", 0) == 0;
        private static bool DialogOpen => MainMenuUIController.Instance.confirmPanelUIManager?.panel?.activeInHierarchy == true;

        private static void RequireIdleMenu()
        {
            if (MainMenuUIController.Instance == null || NewGameData.Instance == null || !NewGameData.Instance.isInMainMenu)
                throw new InvalidOperationException("main_menu_required");
            if (DialogOpen || LoadGameUI.IsOpen || NewGameSpecializationUI.IsOpen || NewGamePerksUI.IsOpen || NewGameDifficultyUI.IsOpen)
                throw new InvalidOperationException("close_existing_main_menu_panel_first");
        }

        private static List<StartingPerk> Perks()
        {
            // Native lazy registry initialization; no save, selection or UI is changed.
            if (StartingPerkList.Perks == null) StartingPerkList.InitStartingPerk();
            return StartingPerkList.Perks;
        }

        private static JObject Catalog()
        {
            bool firstRun = FirstRun;
            return new JObject {
                ["first_run_perks_locked"] = firstRun,
                ["max_perk_points"] = NewGamePerksUI.MAX_PERK_POINT,
                ["base_perk_slots"] = NewGamePerksUI.BASE_PERK_COUNT,
                ["scenarios"] = new JArray(StartingScenario.GetVisible().Select(s => new JObject {
                    ["scenario_id"] = s.id, ["title"] = s.GetTitle(), ["description"] = s.GetDescription(),
                    ["starting_equipment"] = new JArray(s.GetStartWith()), ["available"] = s.CanStart(),
                    ["skip_intro_forced"] = s.skipIntro,
                    ["first_run_warning"] = firstRun && s.startType != NewGameData.StartType.APPRENTICE })),
                ["perks"] = new JArray((firstRun ? Enumerable.Empty<StartingPerk>() : Perks()).Select(p => new JObject {
                    ["perk_id"] = p.id, ["title"] = p.GetLocalizedDisplayName(), ["description"] = p.GetLocalizedDescription(),
                    ["point_cost"] = p.cost, ["slot_delta"] = p.maxSlot,
                    ["incompatible_perk_ids"] = new JArray(p.incompatiblePerks ?? new List<string>()) })),
                ["difficulties"] = new JArray(Difficulty.GetAll().Select(d => new JObject {
                    ["difficulty_id"] = d.id, ["title"] = d.GetTitle(), ["subtitle"] = d.GetSubtitle() })),
                ["skip_intro_required_for_test"] = true,
                ["source"] = "native_new_game_menu_catalogs" };
        }

        internal JObject Options(long stopEpoch)
        {
            RequireIdleMenu();
            var catalog = Catalog();
            offer = (JObject)catalog.DeepClone();
            offer["options_token"] = Guid.NewGuid().ToString("N");
            offerEpoch = stopEpoch; offerMenu = MainMenuUIController.Instance;
            return (JObject)offer.DeepClone();
        }

        internal JObject Validate(JObject args, long stopEpoch)
        {
            RequireIdleMenu();
            if (args.Count != 6 || args["confirm"]?.Type != JTokenType.Boolean || !(bool)args["confirm"] ||
                args["name"]?.Type != JTokenType.String || args["options_token"]?.Type != JTokenType.String ||
                args["scenario_id"]?.Type != JTokenType.String || args["difficulty_id"]?.Type != JTokenType.String ||
                !(args["perk_ids"] is JArray selected) || selected.Count > 64 || selected.Any(x => x.Type != JTokenType.String))
                throw new ArgumentException("configured_new_test_requires_name_confirm_true_options_token_scenario_id_difficulty_id_perk_ids");
            if (offer == null || offerMenu != MainMenuUIController.Instance || offerEpoch != stopEpoch || (string)offer["options_token"] != (string)args["options_token"])
                throw new InvalidOperationException("stale_new_game_options");
            var current = Catalog();
            current["options_token"] = offer["options_token"].DeepClone();
            if (!JToken.DeepEquals(offer, current)) throw new InvalidOperationException("new_game_options_changed");
            Option(current, "scenarios", "scenario_id", (string)args["scenario_id"], "unknown_scenario_id", row => (bool)row["available"]);
            Option(current, "difficulties", "difficulty_id", (string)args["difficulty_id"], "unknown_difficulty_id");
            if ((bool)current["first_run_perks_locked"] && selected.Count > 0)
                throw new InvalidOperationException("native_first_run_perks_locked");
            var ids = selected.Values<string>().ToArray();
            if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Length) throw new ArgumentException("duplicate_perk_id");
            var rows = ids.Select(id => Option(current, "perks", "perk_id", id, "unknown_perk_id")).ToArray();
            if (rows.Any(row => row["incompatible_perk_ids"].Values<string>().Any(ids.Contains)))
                throw new InvalidOperationException("incompatible_starting_perks");
            if (rows.Sum(row => (long)row["point_cost"]) > (int)current["max_perk_points"] ||
                ids.Length > (int)current["base_perk_slots"] + rows.Sum(row => (long)row["slot_delta"]))
                throw new InvalidOperationException("native_perk_budget_or_slots_exceeded");
            return new JObject { ["scenario_id"] = (string)args["scenario_id"], ["difficulty_id"] = (string)args["difficulty_id"],
                ["perk_ids"] = new JArray(ids), ["skip_intro"] = true, ["endless_mode"] = false };
        }

        private static JObject Option(JObject catalog, string array, string key, string id, string error, Func<JObject, bool> permitted = null)
        {
            var matches = catalog[array].OfType<JObject>().Where(row => (string)row[key] == id).Take(2).ToArray();
            if (matches.Length != 1 || (permitted != null && !permitted(matches[0]))) throw new ArgumentException(error);
            return matches[0];
        }

        private static T ActiveFrame<T>() where T : NewGamePanelFrame
        {
            var frame = UnityEngine.Object.FindObjectsOfType<T>().SingleOrDefault(f => f.gameObject.activeInHierarchy);
            if (frame == null) throw new InvalidOperationException("native_new_game_screen_not_ready:" + typeof(T).Name);
            return frame;
        }
        private static bool Available(Button button) => button != null && button.gameObject.activeInHierarchy && button.IsInteractable();
        private static void Click(Button button)
        {
            if (!Available(button)) throw new InvalidOperationException("native_new_game_button_unavailable");
            button.onClick.Invoke();
        }
        private static void ClickSlot(RectTransform host, Button prev, Button next, string id, int page = 0)
        {
            if (host == null || !host.gameObject.activeInHierarchy) throw new InvalidOperationException("native_new_game_slot_host_unavailable");
            for (int n = 0; n < MaxMenuPages && Available(prev); n++) Click(prev);
            if (Available(prev) || page < 0 || page >= MaxMenuPages) throw new InvalidOperationException("native_new_game_page_out_of_range");
            for (int n = 0; n < page; n++) Click(next);
            // Native page rebuild defers destruction until end of frame. Use the last generated match.
            var slot = host.GetComponentsInChildren<WildNetworkSlot>().LastOrDefault(s => s.id == id && s.gameObject.activeInHierarchy);
            if (slot?.onClick == null) throw new InvalidOperationException("native_new_game_slot_not_found");
            slot.onClick(slot.id);
        }
        private static void AcceptExpectedDialog(string localizationKey)
        {
            var confirm = MainMenuUIController.Instance.confirmPanelUIManager;
            if (!DialogOpen || confirm.yesAction == null || confirm.bodyTMP?.text != LocHelper.GetLocalizedMainMenu(localizationKey))
                throw new InvalidOperationException("unexpected_native_new_game_confirmation");
            confirm.OnYesClick();
            if (DialogOpen) throw new InvalidOperationException("unexpected_followup_new_game_confirmation");
        }

        internal void Start(JObject selection)
        {
            RequireIdleMenu();
            Invalidate();
            string scenario = (string)selection["scenario_id"], difficulty = (string)selection["difficulty_id"];
            var ids = selection["perk_ids"].Values<string>().ToArray();
            var scenarioRows = StartingScenario.GetVisible();
            int scenarioIndex = scenarioRows.FindIndex(s => s.id == scenario);
            int difficultyIndex = Difficulty.GetAll().FindIndex(d => d.id == difficulty);
            if (scenarioIndex < 0 || difficultyIndex < 0) throw new InvalidOperationException("native_new_game_options_changed");
            OperationBoundary.Touch();
            MainMenuUIController.Instance.OnNewGameClick();
            var start = ActiveFrame<NewGameSpecializationFrame>();
            ClickSlot(start.stripSlots, start.prevButton, start.nextButton, scenarioIndex.ToString(CultureInfo.InvariantCulture), scenarioIndex / ScenariosPerPage);
            if (NewGameSpecializationUI.Selected?.id != scenario) throw new InvalidOperationException("native_scenario_selection_not_verified");
            Click(start.continueButton);
            if (DialogOpen) AcceptExpectedDialog("first_run_confirm");
            var perk = ActiveFrame<NewGamePerksFrame>();
            var selected = NewGameData.Instance.startingPerks;
            foreach (var old in selected.Select(p => p.id).ToArray())
            {
                ClickSlot(perk.selectedSlots, null, null, old);
                if (selected.Any(p => p.id == old)) throw new InvalidOperationException("native_perk_removal_not_verified");
            }
            var perksInMenuOrder = ids.Length == 0 ? null : Perks().OrderByDescending(p => p.cost).ThenBy(p => p.id, StringComparer.Ordinal).ToList();
            foreach (string id in ids)
            {
                int index = perksInMenuOrder.FindIndex(p => p.id == id);
                if (index < 0) throw new InvalidOperationException("native_perk_no_longer_in_menu");
                ClickSlot(perk.availableSlots, perk.prevButton, perk.nextButton, id, index / PerksPerPage);
                if (selected.Count(p => p.id == id) != 1) throw new InvalidOperationException("native_perk_selection_not_verified");
            }
            Click(perk.continueButton);
            var rules = ActiveFrame<NewGameDifficultyFrame>();
            ClickSlot(rules.platesHost, rules.prevButton, rules.nextButton, difficultyIndex.ToString(CultureInfo.InvariantCulture), difficultyIndex / DifficultiesPerPage);
            if (NewGameDifficultyUI.Selected?.id != difficulty) throw new InvalidOperationException("native_difficulty_selection_not_verified");
            if (!NewGameData.Instance.skipIntro)
            {
                Click(rules.skipIntro.button);
                if (DialogOpen) AcceptExpectedDialog("skip_intro_first_run_confirm");
            }
            if (NewGameData.Instance.endlessMode) Click(rules.endless.button);
            if (!NewGameData.Instance.skipIntro || NewGameData.Instance.endlessMode || NewGameData.Instance.startScenarioId != scenario ||
                NewGameDifficultyUI.Selected?.id != difficulty || !ids.SequenceEqual(selected.Select(p => p.id)))
                throw new InvalidOperationException("native_new_game_selection_changed_before_start");
            Click(rules.continueButton);
        }

        internal static JArray PerkIds(PlayerStore store) => new JArray((store.startingPerks ?? new List<StartingPerk>()).Select(p => p.id));

        internal static JObject ActualSelection()
        {
            var store = PlayerStore.Instance;
            return new JObject { ["scenario_id"] = store.startScenarioId, ["difficulty_id"] = store.difficultyId,
                ["perk_ids"] = PerkIds(store), ["skip_intro"] = store.skipIntro, ["endless_mode"] = store.endlessMode };
        }
    }
}
