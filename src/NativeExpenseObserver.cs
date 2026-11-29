using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace APIbridge
{
    // REV13 has sleep/service hooks, but no daytime converter or mortgage debit
    // hook. These fixed observation-only patches leave every native call intact.
    internal static class NativeExpenseObserver
    {
        internal static Func<bool> Available;
        internal static Action<JObject> Record;
        internal sealed class Stamp
        {
            internal int Cash, Cost, Day, Weeks;
            internal string Mode;
        }
        internal static Stamp Before(string mode, int cost, bool allowIncome = false)
        {
            if (Available == null || !Available() || cost < 0 && !allowIncome) return null;
            var store = PlayerStore.Instance;
            return new Stamp { Mode = mode, Cash = store.GetCash(), Cost = cost,
                Day = StoreStation.Instance.dayCounter, Weeks = store.mortgageWeekLeft };
        }
        internal static void After(Stamp stamp, bool nativeAccepted, string source, bool nativeStateVerified = true)
        {
            if (stamp == null || !nativeAccepted || Available == null || !Available()) return;
            int cash = PlayerStore.Instance.GetCash();
            bool verified = nativeStateVerified && (long)stamp.Cash - cash == stamp.Cost && stamp.Day == StoreStation.Instance.dayCounter;
            Record?.Invoke(new JObject { ["status"] = verified ? "completed" : "outcome_unknown", ["verified"] = verified,
                ["mode"] = stamp.Mode, ["price"] = (long)stamp.Cash - cash, ["expected_cost"] = stamp.Cost,
                ["cash_before"] = stamp.Cash, ["cash_after"] = cash, ["day"] = stamp.Day,
                ["source"] = source, ["historical_costs_backfilled"] = false });
        }
    }
    // Only the current native story visitor during its active dialogue and exact settlement
    // amount qualify. Other ModCash calls remain unexplained, never inferred.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.ModCash))]
    internal static class StoryCashObservation
    {
        internal static void Prefix(PlayerStore __instance, int value, out NativeExpenseObserver.Stamp __state)
        {
            __state = null;
            if (NativeExpenseObserver.Available == null || !NativeExpenseObserver.Available() ||
                __instance != PlayerStore.Instance || !__instance.isClientArrived || value == 0) return;
            var client = __instance.currentClientInstance?.GetClientBlueprint();
            // DIALOGUE visitors do not use the trading introduction flag. Their
            // native end/choice actions run while currentDialog is still bound.
            if (client == null || client.clientIntent != StoreClient.ClientIntent.DIALOGUE ||
                DialogUIManager.Instance?.GetCurrentDialog() == null) return;
            string mode = null;
            if (client.identifier == "georgioLoan" && __instance.loanOfferedToGeorgio == 0 && value < 0 &&
                (-(long)value == __instance.GetCash() / 4 || -(long)value == __instance.GetCash() / 2))
                mode = "georgio_loan_given";
            else if (client.identifier == "georgioLoanPayback" && __instance.loanOfferedToGeorgio > 0 &&
                value > 0 && (long)value == (long)__instance.loanOfferedToGeorgio * 4)
                mode = "georgio_loan_repaid";
            else if (client.identifier == "appraisalBoardPromotion" && value < 0 &&
                -(long)value == AppraisalRankHelper.GetPromotionCost(Math.Min(3, AppraisalRankHelper.GetRank() + 1)))
                mode = "appraisal_promotion_cost";
            if (mode != null && value != int.MinValue)
                __state = NativeExpenseObserver.Before(mode, -value, true);
        }
        internal static void Postfix(NativeExpenseObserver.Stamp __state)
        { NativeExpenseObserver.After(__state, true, "native_PlayerStore_ModCash_current_story_visitor_and_exact_amount"); }
    }
    // A current inspection alone is insufficient: the original bribe also calls PayMoney.
    [HarmonyPatch(typeof(StoreClientDialogList), nameof(StoreClientDialogList.SecurityDialogInspectionFine))]
    internal static class InspectionFineDialogueObservation
    {
        private sealed class Fine
        {
            internal int Amount;
        }
        private static readonly ConditionalWeakTable<Dialogue, Fine> fines = new ConditionalWeakTable<Dialogue, Fine>();

        internal static void Postfix(int fine, Dialogue __result)
        {
            if (fine <= 0 || __result == null) return;
            for (var line = __result; line != null; line = line.nextDialogue)
            {
                if (line.nextDialogue != null) continue;
                fines.GetValue(line, _ => new Fine { Amount = fine });
                return;
            }
        }

        internal static int Consume(Dialogue line)
        {
            return fines.TryGetValue(line, out var fine) && fines.Remove(line) ? fine.Amount : 0;
        }
    }
    [HarmonyPatch(typeof(Dialogue), nameof(Dialogue.ExecuteEndAction))]
    internal static class InspectionFinePaymentObservation
    {
        internal static void Prefix(Dialogue __instance, out NativeExpenseObserver.Stamp __state)
        {
            __state = null;
            if (NativeExpenseObserver.Available == null || !NativeExpenseObserver.Available() ||
                __instance.isEndActionExecuted || __instance.endAction == null) return;
            var store = PlayerStore.Instance;
            if (!store.isClientArrived ||
                store.currentClientInstance?.GetClientBlueprint()?.clientIntent != StoreClient.ClientIntent.INSPECTION)
                return;
            int amount = InspectionFineDialogueObservation.Consume(__instance);
            if (amount > 0 && store.GetCash() >= amount)
                __state = NativeExpenseObserver.Before("inspection_fine", amount);
        }

        internal static void Postfix(NativeExpenseObserver.Stamp __state)
        {
            // The original callback may waive the fine. A fee exists only if it changed the wallet.
            bool charged = __state != null && PlayerStore.Instance.GetCash() != __state.Cash;
            NativeExpenseObserver.After(__state, charged, "native_inspection_fine_dialogue_end_and_exact_wallet_debit");
        }
    }
    [HarmonyPatch(typeof(CurrentConverterHelper), nameof(CurrentConverterHelper.Supply))]
    internal static class ConverterExpenseObservation
    {
        internal static void Prefix(GameItem converter, int amount, out NativeExpenseObserver.Stamp __state)
        {
            __state = !CurrentConverterHelper.isNightCycle && GeneralHelper.IsItemEffectivelyOwned(converter) ?
                NativeExpenseObserver.Before("daytime_converter_cost", CurrentConverterHelper.ToCredits(amount, CurrentConverterHelper.GetRate(converter))) : null;
        }
        internal static void Postfix(bool __result, NativeExpenseObserver.Stamp __state)
        { NativeExpenseObserver.After(__state, __result, "native_CurrentConverterHelper_Supply_success_and_exact_wallet_debit"); }
    }
    // REV13's landlord success callback adjusts playerCash directly, not via ModCash.
    // GetRentValue includes arrears; the callback may increase the next week's rent.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnRentPaid))]
    internal static class RentPaymentObservation
    {
        internal static void Prefix(PlayerStore __instance, out NativeExpenseObserver.Stamp __state)
        {
            __state = null;
            if (__instance != PlayerStore.Instance || !__instance.IsPayingRent()) return;
            int cost = __instance.GetRentValue();
            if (cost > 0 && __instance.GetCash() >= cost)
                __state = NativeExpenseObserver.Before("rent_payment", cost);
        }

        internal static void Postfix(PlayerStore __instance, NativeExpenseObserver.Stamp __state)
        {
            if (__state == null || __instance != PlayerStore.Instance || __instance.GetCash() == __state.Cash) return;
            NativeExpenseObserver.After(__state, true, "native_PlayerStore_OnRentPaid_exact_wallet_debit_and_rent_reset",
                __instance.temporaryRent == 0 && __instance.dayUntilRent == 7);
        }
    }
    // Exact cash-buyout callback, separate from the final mortgage instalment and rent.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyOutStore))]
    internal static class CashBuyoutObservation
    {
        internal static void Prefix(PlayerStore __instance, out NativeExpenseObserver.Stamp __state)
        {
            __state = null;
            if (__instance != PlayerStore.Instance || __instance.IsPropertyPaid || __instance.isPayingMortgage) return;
            int cost = __instance.GetStoreBuyPrice();
            if (cost > 0 && __instance.GetCash() >= cost)
                __state = NativeExpenseObserver.Before("property_purchase", cost);
        }

        internal static void Postfix(PlayerStore __instance, NativeExpenseObserver.Stamp __state)
        {
            if (__state == null || __instance != PlayerStore.Instance || __instance.GetCash() == __state.Cash) return;
            NativeExpenseObserver.After(__state, true, "native_PlayerStore_BuyOutStore_exact_wallet_debit_and_ownership",
                __instance.IsPropertyPaid && !__instance.isPayingMortgage && !__instance.IsPayingRent());
        }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.TakeMortgage))]
    internal static class MortgageDownPaymentObservation
    {
        internal static void Prefix(PlayerStore __instance, out NativeExpenseObserver.Stamp __state)
        { __state = !__instance.isPayingMortgage ? NativeExpenseObserver.Before("mortgage_down_payment", __instance.GetMortgageDownPayment()) : null; }
        internal static void Postfix(PlayerStore __instance, NativeExpenseObserver.Stamp __state)
        { NativeExpenseObserver.After(__state, __instance.isPayingMortgage, "native_PlayerStore_TakeMortgage_and_exact_wallet_debit"); }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.PayWeeklyMortgage))]
    internal static class MortgagePaymentObservation
    {
        internal static void Prefix(PlayerStore __instance, out NativeExpenseObserver.Stamp __state)
        { __state = __instance.isPayingMortgage ? NativeExpenseObserver.Before("mortgage_payment", __instance.mortgageWeeklyPayment) : null; }
        internal static void Postfix(PlayerStore __instance, NativeExpenseObserver.Stamp __state)
        { NativeExpenseObserver.After(__state, __state != null && __instance.mortgageWeekLeft == __state.Weeks - 1, "native_PlayerStore_PayWeeklyMortgage_week_decrement_and_exact_wallet_debit"); }
    }
}
