using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TMPro;

namespace APIbridge
{
    internal sealed class RetailAccess
    {
        private readonly ItemSurface items;
        private readonly TradeAccess trade;
        private string ledgerId;
        private int openingCash, openingDay, firstTransaction;
        private int? nightBefore;
        private int? cycleBefore;
        private readonly List<JObject> services = new List<JObject>();
        private readonly List<JObject> cycles = new List<JObject>();
        private readonly List<JObject> networkPayments = new List<JObject>();
        private readonly List<JObject> vendingCollections = new List<JObject>();
        internal JToken Export()
        {
            if (ledgerId == null) return JValue.CreateNull();
            return new JObject { ["ledger_id"] = ledgerId, ["opening_cash"] = openingCash, ["opening_day"] = openingDay,
                ["first_transaction"] = firstTransaction, ["night_before"] = nightBefore, ["cycle_before"] = cycleBefore,
                ["services"] = new JArray(services.Select(t => t.DeepClone())), ["cycles"] = new JArray(cycles.Select(t => t.DeepClone())),
                ["network_payments"] = new JArray(networkPayments.Select(t => t.DeepClone())),
                ["vending_collections"] = new JArray(vendingCollections.Select(t => t.DeepClone())) };
        }
        internal void Restore(JObject data)
        {
            if (data == null) return;
            RunMemory.Fields(data, "ledger_id", "opening_cash", "opening_day", "first_transaction", "night_before", "cycle_before",
                "services", "cycles", "network_payments", "vending_collections");
            Guid id;
            if (!Guid.TryParseExact((string)data["ledger_id"], "N", out id) ||
                data["opening_cash"].Type != JTokenType.Integer || data["opening_day"].Type != JTokenType.Integer ||
                data["first_transaction"].Type != JTokenType.Integer || (int)data["first_transaction"] < 0 ||
                (int)data["first_transaction"] > trade.Transactions.Count)
                throw new InvalidOperationException("invalid_saved_ledger_header_preserve_original");
            ledgerId = (string)data["ledger_id"]; openingCash = (int)data["opening_cash"]; openingDay = (int)data["opening_day"];
            firstTransaction = (int)data["first_transaction"]; nightBefore = (int?)data["night_before"]; cycleBefore = (int?)data["cycle_before"];
            foreach (var pair in new[] { Tuple.Create("services", services), Tuple.Create("cycles", cycles),
                Tuple.Create("network_payments", networkPayments), Tuple.Create("vending_collections", vendingCollections) })
            {
                var rows = data[pair.Item1] as JArray;
                string amount = pair.Item1 == "network_payments" ? "cash_spent" : pair.Item1 == "vending_collections" ? "collected" : "delta";
                if (rows == null || rows.Any(t => !(t is JObject) || t[amount]?.Type != JTokenType.Integer))
                    throw new InvalidOperationException("invalid_saved_ledger_rows_preserve_original");
                pair.Item2.Clear(); pair.Item2.AddRange(rows.Select(t => (JObject)t.DeepClone()));
            }
        }
        internal Dictionary<GameItem, int> VendingBalances()
        { return items.StoredItems.Select(p => p.Key).Where(i => GeneralHelper.IsItemEffectivelyOwned(i) && (i.identifier == "vending_machine" || i.identifier == "vending_fountain")).ToDictionary(i => i, i => i.GetTagReadonly(VendingMachineHelper.VENDING_CASH).GetInt()); }
        internal void VendingCollected(Dictionary<GameItem, int> before)
        {
            if (ledgerId == null) return;
            foreach (var p in before)
            {
                int after = p.Key.GetTagReadonly(VendingMachineHelper.VENDING_CASH).GetInt();
                if (after < p.Value) vendingCollections.Add(new JObject { ["item_id"] = items.Identity(p.Key), ["machine_kind"] = p.Key.identifier,
                    ["collected"] = p.Value - after, ["day"] = StoreStation.Instance.dayCounter, ["source"] = "observed_native_cash_button_machine_balance_decrease" });
            }
        }
        internal void NetworkPayment(JObject payment) { if (ledgerId != null) networkPayments.Add((JObject)payment.DeepClone()); }
        internal RetailAccess(ItemSurface surface, TradeAccess trading) { items = surface; trade = trading; }
        internal JObject StartLedger()
        {
            ledgerId = Guid.NewGuid().ToString("N"); openingCash = PlayerStore.Instance.GetCash();
            openingDay = StoreStation.Instance.dayCounter; firstTransaction = trade.Transactions.Count;
            services.Clear(); cycles.Clear(); networkPayments.Clear(); vendingCollections.Clear(); nightBefore = null; cycleBefore = null;
            return Ledger();
        }
        internal void NightBefore() { if (ledgerId != null) nightBefore = PlayerStore.Instance.GetCash(); }
        internal void SleepBefore() { if (ledgerId != null) cycleBefore = PlayerStore.Instance.GetCash(); }
        internal void SleepAfter()
        {
            if (ledgerId == null || cycleBefore == null) return;
            cycles.Add(new JObject { ["source"] = "official_OnGoingSleep_Early_Late_cash_difference",
                ["cash_before"] = cycleBefore.Value, ["cash_after"] = PlayerStore.Instance.GetCash(),
                ["delta"] = PlayerStore.Instance.GetCash() - cycleBefore.Value, ["day"] = StoreStation.Instance.dayCounter });
            cycleBefore = null;
        }
        internal void NightAfter()
        {
            if (ledgerId == null || nightBefore == null) return;
            services.Add(new JObject { ["source"] = "official_OnHandlingNightlyServices_Early_Late_cash_difference",
                ["cash_before"] = nightBefore.Value, ["cash_after"] = PlayerStore.Instance.GetCash(),
                ["delta"] = PlayerStore.Instance.GetCash() - nightBefore.Value, ["day"] = StoreStation.Instance.dayCounter });
            nightBefore = null;
        }
        internal JObject Ledger()
        {
            if (ledgerId == null) return new JObject { ["available"] = false, ["reason"] = "start_ledger_before_business_actions" };
            var transactions = trade.Transactions.Skip(firstTransaction).Select(t => (JObject)t.DeepClone()).ToArray();
            var verified = transactions.Where(t => (bool)t["verified"]).ToArray();
            long sales = verified.Where(t => (string)t["mode"] == "sell" || (string)t["mode"] == "gun_order").Sum(t => (long)t["price"]);
            long purchases = verified.Where(t => (string)t["mode"] == "buy" || (string)t["mode"] == "wholesale").Sum(t => (long)t["price"]);
            long marketplaceIncome = verified.Where(t => (string)t["mode"] == "marketplace_request").Sum(t => (long)t["price"]);
            long appraisalFees = verified.Where(t => (string)t["mode"] == "appraisal").Sum(t => (long)t["price"]);
            long serviceDelta = services.Sum(t => (long)t["delta"]);
            long cycleDelta = cycles.Sum(t => (long)t["delta"]);
            long networkCost = networkPayments.Sum(t => (long)t["cash_spent"]);
            long vendingCash = vendingCollections.Sum(t => (long)t["collected"]);
            long converterCost = verified.Where(t => (string)t["mode"] == "daytime_converter_cost").Sum(t => (long)t["price"]);
            long rentCost = verified.Where(t => (string)t["mode"] == "rent_payment").Sum(t => (long)t["price"]);
            long propertyCost = verified.Where(t => (string)t["mode"] == "property_purchase").Sum(t => (long)t["price"]);
            long mortgageCost = verified.Where(t => (string)t["mode"] == "mortgage_down_payment" || (string)t["mode"] == "mortgage_payment").Sum(t => (long)t["price"]);
            long storyLoanDelta = -verified.Where(t => (string)t["mode"] == "georgio_loan_given" || (string)t["mode"] == "georgio_loan_repaid").Sum(t => (long)t["price"]);
            long promotionCost = verified.Where(t => (string)t["mode"] == "appraisal_promotion_cost").Sum(t => (long)t["price"]);
            long inspectionFine = verified.Where(t => (string)t["mode"] == "inspection_fine").Sum(t => (long)t["price"]);
            long actual = PlayerStore.Instance.GetCash(), expected = openingCash + sales + marketplaceIncome + appraisalFees - purchases - networkCost + cycleDelta + vendingCash - converterCost - rentCost - propertyCost - mortgageCost + storyLoanDelta - promotionCost - inspectionFine;
            return new JObject { ["available"] = true, ["ledger_id"] = ledgerId, ["opening_day"] = openingDay,
                ["current_day"] = StoreStation.Instance.dayCounter, ["opening_cash"] = openingCash, ["actual_cash"] = actual,
                ["sales_income"] = sales, ["purchases_cost"] = purchases, ["nightly_services_delta"] = serviceDelta,
                ["appraisal_fees_income"] = appraisalFees, ["marketplace_income"] = marketplaceIncome,
                ["daytime_converter_cost"] = converterCost, ["rent_cost"] = rentCost, ["property_purchase_cost"] = propertyCost, ["mortgage_cost"] = mortgageCost,
                ["georgio_loan_cash_delta"] = storyLoanDelta, ["appraisal_promotion_cost"] = promotionCost, ["inspection_fine_cost"] = inspectionFine,
                ["network_cash_cost"] = networkCost, ["network_payments"] = new JArray(networkPayments.Select(p => p.DeepClone())),
                ["vending_collected_income"] = vendingCash, ["vending_collections"] = new JArray(vendingCollections.Select(p => p.DeepClone())),
                ["vending_uncollected"] = new JArray(VendingBalances().Select(p => new JObject { ["item_id"] = items.Identity(p.Key), ["machine_kind"] = p.Key.identifier, ["cash_stored"] = p.Value })),
                ["nightly_cycle_delta"] = cycleDelta, ["nightly_other_delta"] = cycleDelta - serviceDelta,
                ["expected_cash"] = expected, ["unexplained_cash_delta"] = actual - expected,
                ["cash_reconciled"] = actual == expected && cycleBefore == null && nightBefore == null && transactions.All(t => (bool)t["verified"]),
                ["transactions"] = new JArray(transactions), ["nightly_services"] = new JArray(services.Select(t => t.DeepClone())),
                ["nightly_cycles"] = new JArray(cycles.Select(t => t.DeepClone())),
                ["persistence"] = "native_per_run_ModData_next_native_save", ["disk_commit_verified"] = false,
                ["scope"] = "this_ledger_verified_bridge_trades_marketplace_network_native_vending_collections_observed_converter_rent_property_mortgage_and_current_story_settlements_inspection_fines_plus_official_sleep_cycle_cash_delta; services_are_subset_not_added_twice; stored_vending_cash_is_not_wallet_income; native_cash_requires_exact_amount_verification_no_historical_backfill; other_changes_unexplained",
                ["manual_or_autonomous_transactions"] = "not_inferred_from_cash_difference" };
        }
        internal JObject Inspect()
        {
            var entry = EmporiumEntry.Instance; string id = items.ContainerIdentity(entry.showcaseElement);
            var row = items.StoredContainers.FirstOrDefault(p => p.Key == id).Value;
            var goods = new JArray(items.StoredItems.Where(p => p.Key.parentInventory == entry.showcaseElement).Select(p => p.Value.DeepClone()));
            var clientUI = ClienteleUIManager.Instance;
            return new JObject { ["open"] = entry.showcaseWindow.IsVisible(), ["container_id"] = row == null ? null : id,
                ["container"] = row?.DeepClone(), ["goods"] = goods, ["observed_empty"] = row != null && (bool)row["content_complete"] && goods.Count == 0,
                ["customer_information"] = clientUI != null && clientUI.panel.activeInHierarchy ?
                    new JArray(clientUI.panel.GetComponentsInChildren<TMP_Text>().Where(t => t.gameObject.activeInHierarchy).Select(t => t.text)) : new JArray(),
                ["native_sales_model"] = "display_stock_attracts_customers_at_native_queue_generation_then_counter_trade",
                ["pricing_model"] = "native_counter_quote_no_independent_shelf_price_setter",
                ["source"] = "live_owned_showcase_and_active_customer_information_UI" };
        }
        internal JObject Move(JObject args, WorkbenchAccess workbench)
        {
            string action = (string)args["action"]; var entry = EmporiumEntry.Instance;
            var item = items.Resolve((string)args["item_id"], (string)args["item_token"]);
            var move = (JObject)args.DeepClone();
            if (action == "stock" || action == "replenish") move["container_id"] = items.ContainerIdentity(entry.showcaseElement);
            else if (action == "withdraw")
            {
                if (item.parentInventory != entry.showcaseElement) throw new InvalidOperationException("item_not_in_showcase");
                move["container_id"] = args["container_id"] ?? new JValue(items.ContainerIdentity(entry.invElement));
            }
            else throw new ArgumentException("showcase_action_stock_replenish_withdraw");
            return workbench.Move(move);
        }
    }
}
