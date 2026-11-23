using System;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // A saved field is a discovery clue, not permission to export the whole save.
    // Only player account/run/shop facts are projected; values come from the
    // already-loaded world. Never call SaveGame/EncodeNodes or read disk here.
    internal static class PersistenceSurface
    {
        internal static JObject Capture(PlayerStore store, StoreStation station)
        {
            if (store == null) return new JObject { ["schema_version"] = 1, ["available"] = false };
            return new JObject {
                ["schema_version"] = 1, ["available"] = true,
                ["source"] = "loaded_game_objects", ["schema_origin"] = "rev12_save_write_load_and_file_audit",
                ["disk_commit_verified"] = false, ["complete_game_state"] = false,
                ["domains"] = new JObject {
                    ["finance"] = CaptureDomain("finance", store, station),
                    ["run"] = CaptureDomain("run", store, station),
                    ["shop"] = CaptureDomain("shop", store, station)
                }
            };
        }

        internal static JObject CaptureDomain(string resource, PlayerStore store, StoreStation station)
        {
            switch (resource)
            {
                case "finance":
                    bool mortgage = store.isPayingMortgage;
                    return new JObject {
                        ["cash"] = store.playerCash,
                        // GetRentValue includes temporaryRent; dayUntilRent is NOT
                        // the calendar's native rent countdown in this revision.
                        ["rent_amount_native"] = store.GetRentValue(),
                        ["rent_cycle_days_remaining"] = station == null ? JValue.CreateNull() : new JValue(store.GetRentDayCounter()),
                        ["loan_amount_recorded"] = store.loanValue,
                        ["loan_days_counter"] = store.GetLoanDayCounter(),
                        ["property_paid"] = store.IsPropertyPaid, ["mortgage_active"] = mortgage,
                        ["mortgage_weekly_payment"] = mortgage ? new JValue(store.mortgageWeeklyPayment) : JValue.CreateNull(),
                        ["mortgage_weeks_remaining"] = mortgage ? new JValue(store.mortgageWeekLeft) : JValue.CreateNull()
                    };
                case "run":
                    return new JObject {
                        ["slot_id"] = store.saveSlotId,
                        ["day_counter"] = station == null ? JValue.CreateNull() : new JValue(station.dayCounter),
                        ["difficulty_id"] = store.difficultyId,
                        ["start_scenario_id"] = store.startScenarioId,
                        ["starting_perk_ids"] = NewGameAccess.PerkIds(store),
                        ["skip_intro"] = store.skipIntro,
                        ["endless_mode"] = store.endlessMode,
                        ["save_version_recorded"] = store.saveVersion,
                        ["last_save_time_recorded"] = store.lastSaveTime == DateTime.MinValue ? JValue.CreateNull() : new JValue(store.lastSaveTime.ToString("o", CultureInfo.InvariantCulture))
                    };
                case "shop":
                    return new JObject {
                        ["power_on"] = store.isPowerOn, ["garbage_level"] = store.garbageLevel,
                        ["uninsured_days_counter"] = store.dayWithoutInsurance
                    };
                default: throw new ArgumentException("unsupported_light_resource");
            }
        }
    }
}
