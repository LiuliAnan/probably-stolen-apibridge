using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using APIbridge;
namespace HarmonyLib { [AttributeUsage(AttributeTargets.Class)] public class HarmonyPatch : Attribute { public HarmonyPatch(Type t, string m) {} } }
public class GameItem { public bool Owned = true; }
public static class GeneralHelper { public static bool IsItemEffectivelyOwned(GameItem i) { return i != null && i.Owned; } }
public sealed class PlayerStore
{
    public static PlayerStore Instance = new PlayerStore();
    public int Cash = 100, mortgageWeekLeft = 12, mortgageWeeklyPayment = 7;
    public bool isPayingMortgage;
    public bool isClientArrived = true;
    public StoreClientInstance currentClientInstance;
    public int loanOfferedToGeorgio;
    public int rentValue, temporaryRent, dayUntilRent;
    public bool IsPropertyPaid;
    public int GetCash() { return Cash; }
    public bool IsPayingRent() { return !isPayingMortgage && !IsPropertyPaid; }
    public int GetRentValue() { return rentValue + temporaryRent; }
    public void OnRentPaid() { Cash -= GetRentValue(); rentValue += 9; temporaryRent = 0; dayUntilRent = 7; }
    public int GetMortgageDownPayment() { return 20; }
    public int GetStoreBuyPrice(bool preview = false) { return 12000; }
    public void BuyOutStore() { Cash -= GetStoreBuyPrice(); IsPropertyPaid = true; }
    public void TakeMortgage() {}
    public void PayWeeklyMortgage() {}
    public void ModCash(int value, bool playSound = true) {}
}
public class StoreClient { public enum ClientIntent { DIALOGUE, BUY, INSPECTION } public ClientIntent clientIntent; public string identifier; public bool isIntroduced; }
public class Dialogue
{
    public Dialogue nextDialogue;
    public Action endAction;
    public bool isEndActionExecuted;
    public void ExecuteEndAction() {}
}
public static class StoreClientDialogList { public static Dialogue SecurityDialogInspectionFine(int fine) { return null; } }
public class DialogUIManager { public static DialogUIManager Instance = new DialogUIManager(); public Dialogue Current = new Dialogue(); public Dialogue GetCurrentDialog() { return Current; } }
public class StoreClientInstance { public StoreClient Client = new StoreClient(); public StoreClient GetClientBlueprint() { return Client; } }
public static class AppraisalRankHelper { public static int GetRank() { return 0; } public static int GetPromotionCost(int rank) { return 25; } }
public sealed class StoreStation { public static StoreStation Instance = new StoreStation(); public int dayCounter = 1; }
public static class CurrentConverterHelper
{
    public static bool isNightCycle;
    public static float GetRate(GameItem i) { return 1.5f; }
    public static int ToCredits(int amount, float rate) { return (int)Math.Ceiling(amount * rate); }
    public static bool Supply(GameItem i, int amount) { return true; }
}
public static class NativeExpenseHarness
{
    static int assertions;
    static void Check(bool ok, string name) { assertions++; if (!ok) throw new Exception(name); }
    public static void Main()
    {
        var rows = new List<JObject>(); var store = PlayerStore.Instance;
        NativeExpenseObserver.Available = () => true; NativeExpenseObserver.Record = rows.Add;
        NativeExpenseObserver.Stamp stamp;
        ConverterExpenseObservation.Prefix(new GameItem(), 4, out stamp);
        Check(stamp != null && stamp.Cost == 6, "capture exact converter cost");
        store.Cash -= 6; ConverterExpenseObservation.Postfix(true, stamp);
        Check(rows.Count == 1 && (bool)rows[0]["verified"], "successful debit");
        Check((string)rows[0]["mode"] == "daytime_converter_cost" && (int)rows[0]["price"] == 6, "category amount");
        Check(!(bool)rows[0]["historical_costs_backfilled"], "old history untouched");
        ConverterExpenseObservation.Prefix(new GameItem(), 4, out stamp); ConverterExpenseObservation.Postfix(false, stamp);
        Check(rows.Count == 1, "native refused supply ignored");
        CurrentConverterHelper.isNightCycle = true; ConverterExpenseObservation.Prefix(new GameItem(), 4, out stamp);
        Check(stamp == null, "night not counted twice"); CurrentConverterHelper.isNightCycle = false;
        ConverterExpenseObservation.Prefix(new GameItem { Owned = false }, 4, out stamp); Check(stamp == null, "nonowned ignored");
        NativeExpenseObserver.Available = () => false; ConverterExpenseObservation.Prefix(new GameItem(), 4, out stamp);
        Check(stamp == null, "disabled or dev mode ignored"); NativeExpenseObserver.Available = () => true;
        MortgageDownPaymentObservation.Prefix(store, out stamp); Check(stamp.Cost == 20, "down payment");
        store.Cash -= 20; store.isPayingMortgage = true; MortgageDownPaymentObservation.Postfix(store, stamp);
        Check(rows.Count == 2 && (bool)rows[1]["verified"] && (string)rows[1]["mode"] == "mortgage_down_payment", "mortgage active debit");
        MortgageDownPaymentObservation.Prefix(store, out stamp); Check(stamp == null, "already mortgage ignored");
        MortgagePaymentObservation.Prefix(store, out stamp); store.Cash -= 7; store.mortgageWeekLeft--; MortgagePaymentObservation.Postfix(store, stamp);
        Check(rows.Count == 3 && (bool)rows[2]["verified"] && (int)rows[2]["price"] == 7, "weekly payment exact decrement");
        MortgagePaymentObservation.Prefix(store, out stamp); MortgagePaymentObservation.Postfix(store, stamp);
        Check(rows.Count == 3, "no week decrement no record");
        ConverterExpenseObservation.Prefix(new GameItem(), 4, out stamp); store.Cash -= 5; ConverterExpenseObservation.Postfix(true, stamp);
        Check(rows.Count == 4 && !(bool)rows[3]["verified"], "mismatched cash remains unknown");
        ConverterExpenseObservation.Prefix(new GameItem(), 4, out stamp); store.Cash -= 6; StoreStation.Instance.dayCounter++; ConverterExpenseObservation.Postfix(true, stamp);
        Check(!(bool)rows[4]["verified"], "different day unknown");
        store.currentClientInstance = new StoreClientInstance(); var client = store.currentClientInstance.Client;
        store.Cash = 400; client.identifier = "georgioLoan";
        StoryCashObservation.Prefix(store, -100, out stamp); Check(stamp != null && stamp.Cost == 100, "quarter loan qualified");
        store.Cash -= 100; StoryCashObservation.Postfix(stamp);
        Check((string)rows[5]["mode"] == "georgio_loan_given" && (bool)rows[5]["verified"], "loan debit recorded");
        store.Cash = 400; StoryCashObservation.Prefix(store, -200, out stamp); Check(stamp != null, "half loan qualified");
        StoryCashObservation.Prefix(store, -99, out stamp); Check(stamp == null, "unrelated amount ignored");
        store.loanOfferedToGeorgio = 100; StoryCashObservation.Prefix(store, -100, out stamp); Check(stamp == null, "existing loan prevents second classification");
        client.identifier = "georgioLoanPayback"; StoryCashObservation.Prefix(store, 400, out stamp);
        Check(stamp != null && stamp.Cost == -400, "repayment signed income"); store.Cash += 400; StoryCashObservation.Postfix(stamp);
        Check((string)rows[6]["mode"] == "georgio_loan_repaid" && (int)rows[6]["price"] == -400 && (bool)rows[6]["verified"], "income exact verification");
        StoryCashObservation.Prefix(store, 401, out stamp); Check(stamp == null, "repayment mismatch ignored");
        store.loanOfferedToGeorgio = 0; StoryCashObservation.Prefix(store, 400, out stamp); Check(stamp == null, "no outstanding loan ignored");
        client.identifier = "appraisalBoardPromotion"; StoryCashObservation.Prefix(store, -25, out stamp);
        Check(stamp != null, "promotion current quote cost"); store.Cash -= 25; StoryCashObservation.Postfix(stamp);
        Check((string)rows[7]["mode"] == "appraisal_promotion_cost" && (bool)rows[7]["verified"], "promotion recorded");
        StoryCashObservation.Prefix(store, -24, out stamp); Check(stamp == null, "wrong promotion amount ignored");
        client.identifier = "other"; StoryCashObservation.Prefix(store, -25, out stamp); Check(stamp == null, "other visitors ignored");
        client.identifier = "georgioLoan"; store.Cash = 400; client.isIntroduced = false;
        StoryCashObservation.Prefix(store, -100, out stamp); Check(stamp != null, "native story does not require trade introduction");
        DialogUIManager.Instance.Current = null;
        StoryCashObservation.Prefix(store, -100, out stamp); Check(stamp == null, "no active native dialogue ignored");
        DialogUIManager.Instance.Current = new Dialogue(); client.clientIntent = StoreClient.ClientIntent.BUY;
        StoryCashObservation.Prefix(store, -100, out stamp); Check(stamp == null, "nonstory intent ignored"); client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
        client.isIntroduced = true; store.isClientArrived = false;
        StoryCashObservation.Prefix(store, -100, out stamp); Check(stamp == null, "not arrived ignored"); store.isClientArrived = true;
        StoryCashObservation.Prefix(new PlayerStore(), -100, out stamp); Check(stamp == null, "other store ignored");
        StoryCashObservation.Prefix(store, int.MinValue, out stamp); Check(stamp == null, "overflow debit ignored");
        NativeExpenseObserver.Available = () => false; StoryCashObservation.Prefix(store, -100, out stamp); Check(stamp == null, "story disabled ignored");
        NativeExpenseObserver.Available = () => true; StoryCashObservation.Prefix(store, -100, out stamp); store.Cash -= 99; StoryCashObservation.Postfix(stamp);
        Check(!(bool)rows[8]["verified"], "story cash mismatch retained unknown");
        var otherDialogue = new Dialogue { endAction = () => {} };
        var fineEnd = new Dialogue { endAction = () => {} };
        var fineStart = new Dialogue { nextDialogue = fineEnd };
        InspectionFineDialogueObservation.Postfix(12, fineStart);
        client.clientIntent = StoreClient.ClientIntent.INSPECTION;
        InspectionFinePaymentObservation.Prefix(otherDialogue, out stamp); Check(stamp == null, "unrelated inspection payment ignored");
        InspectionFinePaymentObservation.Prefix(fineStart, out stamp); Check(stamp == null, "fine introduction is not the payment");
        DialogUIManager.Instance.Current = null;
        InspectionFinePaymentObservation.Prefix(fineEnd, out stamp); Check(stamp != null && stamp.Cost == 12, "bound fine remains after native dialogue closes");
        store.Cash -= 12; InspectionFinePaymentObservation.Postfix(stamp);
        Check((bool)rows[9]["verified"] && (string)rows[9]["mode"] == "inspection_fine" && (int)rows[9]["price"] == 12, "fine recorded");
        InspectionFinePaymentObservation.Prefix(fineEnd, out stamp); Check(stamp == null, "fine binding consumed once");
        InspectionFineDialogueObservation.Postfix(12, fineStart);
        InspectionFinePaymentObservation.Prefix(fineEnd, out stamp); InspectionFinePaymentObservation.Postfix(stamp);
        Check(rows.Count == 10, "no debit means no fine, including native grace");
        InspectionFineDialogueObservation.Postfix(store.Cash + 1, fineStart);
        InspectionFinePaymentObservation.Prefix(fineEnd, out stamp); Check(stamp == null, "unaffordable fine ignored");
        rows.Clear();
        store.isPayingMortgage = false; store.Cash = 761; store.rentValue = 200; store.temporaryRent = 0; store.dayUntilRent = 0;
        int day = StoreStation.Instance.dayCounter;
        RentPaymentObservation.Prefix(store, out stamp);
        Check(stamp != null && stamp.Cost == 200 && stamp.Cash == 761, "rent uses the pre-payment amount");
        store.OnRentPaid(); RentPaymentObservation.Postfix(store, stamp);
        Check(rows.Count == 1 && (bool)rows[0]["verified"] && (string)rows[0]["mode"] == "rent_payment" &&
            (long)rows[0]["price"] == 200 && (int)rows[0]["cash_after"] == 561 && (int)rows[0]["day"] == day &&
            !(bool)rows[0]["historical_costs_backfilled"], "rent verified even though the next weekly amount changed");
        store.temporaryRent = 120; store.dayUntilRent = 0;
        RentPaymentObservation.Prefix(store, out stamp); Check(stamp != null && stamp.Cost == 329, "rent amount includes arrears");
        store.OnRentPaid(); RentPaymentObservation.Postfix(store, stamp);
        Check(rows.Count == 2 && (bool)rows[1]["verified"] && (long)rows[1]["price"] == 329 && store.temporaryRent == 0, "arrears paid as one expense");
        store.rentValue = 20; store.dayUntilRent = 0;
        RentPaymentObservation.Prefix(store, out stamp); RentPaymentObservation.Postfix(store, stamp);
        Check(rows.Count == 2, "no debit means no expense");
        RentPaymentObservation.Prefix(store, out stamp); store.Cash -= 19; store.dayUntilRent = 7;
        RentPaymentObservation.Postfix(store, stamp);
        Check(rows.Count == 3 && !(bool)rows[2]["verified"] && (string)rows[2]["status"] == "outcome_unknown", "unexpected amount remains unknown");
        store.dayUntilRent = 0; RentPaymentObservation.Prefix(store, out stamp); store.Cash -= 20;
        RentPaymentObservation.Postfix(store, stamp);
        Check(rows.Count == 4 && !(bool)rows[3]["verified"], "exact debit without native reset remains unknown");
        store.temporaryRent = 3; RentPaymentObservation.Prefix(store, out stamp); store.Cash -= 23; store.dayUntilRent = 7;
        RentPaymentObservation.Postfix(store, stamp);
        Check(rows.Count == 5 && !(bool)rows[4]["verified"], "unsettled arrears remain unknown");
        RentPaymentObservation.Prefix(store, out stamp); store.OnRentPaid(); StoreStation.Instance.dayCounter++;
        RentPaymentObservation.Postfix(store, stamp);
        Check(rows.Count == 6 && !(bool)rows[5]["verified"], "rent at different day remains unknown");
        store.isPayingMortgage = true; RentPaymentObservation.Prefix(store, out stamp);
        Check(stamp == null, "mortgage is not rent");
        store.isPayingMortgage = false; store.IsPropertyPaid = true; RentPaymentObservation.Prefix(store, out stamp);
        Check(stamp == null, "paid property is not rent");
        store.IsPropertyPaid = false; store.Cash = 0; RentPaymentObservation.Prefix(store, out stamp);
        Check(stamp == null, "unaffordable rent ignored");
        store.Cash = 500; store.rentValue = 0; RentPaymentObservation.Prefix(store, out stamp);
        Check(stamp == null, "zero rent ignored");
        RentPaymentObservation.Prefix(new PlayerStore { rentValue = 5 }, out stamp);
        Check(stamp == null, "noncurrent player ignored");
        store.rentValue = 20; NativeExpenseObserver.Available = () => false; RentPaymentObservation.Prefix(store, out stamp);
        Check(stamp == null, "disabled or dev mode rent ignored");
        NativeExpenseObserver.Available = null; NativeExpenseObserver.Record = null;
        ConverterExpenseObservation.Prefix(new GameItem(), 4, out stamp); Check(stamp == null, "unloaded no capture");
        rows.Clear(); NativeExpenseObserver.Available = () => true; NativeExpenseObserver.Record = rows.Add;
        store.IsPropertyPaid = false; store.isPayingMortgage = false; store.Cash = 13000;
        CashBuyoutObservation.Prefix(store, out stamp);
        Check(stamp != null && stamp.Cost == 12000, "cash buyout captures original price");
        store.BuyOutStore(); CashBuyoutObservation.Postfix(store, stamp);
        Check(rows.Count == 1 && (bool)rows[0]["verified"] && (string)rows[0]["mode"] == "property_purchase" &&
            (long)rows[0]["price"] == 12000, "cash buyout requires exact price and ownership");
        CashBuyoutObservation.Prefix(store, out stamp);
        Check(stamp == null, "already-owned store cannot start another buyout expense");
        store.IsPropertyPaid = false; store.isPayingMortgage = true; store.Cash = 13000;
        CashBuyoutObservation.Prefix(store, out stamp);
        Check(stamp == null, "mortgage is not cash buyout");
        store.isPayingMortgage = false;
        CashBuyoutObservation.Prefix(store, out stamp);
        CashBuyoutObservation.Postfix(store, stamp);
        Check(rows.Count == 1, "no new debit means no record");
        store.Cash -= 12000; CashBuyoutObservation.Postfix(store, stamp);
        Check(rows.Count == 2 && !(bool)rows[1]["verified"], "debit without ownership does not reconcile");
        Console.WriteLine("PASS " + assertions + " native expense assertions");
    }
}
