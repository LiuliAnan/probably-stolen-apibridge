// Compile the real dispatcher against a deterministic native game boundary, not a packing algorithm.
using System;
using System.Collections.Generic;
using APIbridge;
using Newtonsoft.Json.Linq;

class GameInventory { }
class GameGridInventory : GameInventory { public readonly List<GameItem> childItems = new List<GameItem>(); }
class EmporiumEntry
{
    public static EmporiumEntry Instance = new EmporiumEntry();
    public GameGridInventory invElement = new GameGridInventory(), backInvinvElement = new GameGridInventory();
}
class ContentWindow { public object childElement; }
class Shape { public int minX, minY = 1, orientation = 1; public bool flipped = true; }
class GameItem
{
    public GameInventory parentInventory;
    public ContentWindow contentWindow;
    public string identifier;
    public bool owned = true, pinned, debris;
    public int unitCount = 3;
    public Shape modifiedShape = new Shape();
}
class GeneralHelper { public static bool IsItemEffectivelyOwned(GameItem item) => item.owned; }
class MachineryIntake { public object content; }
class MachineryPanelRow { public MachineryIntake panel; public MachineryIntake GetPanel(string key) => key == "storage" ? panel : null; }
class MachineryTabs { public object[] pages; public int count => pages.Length; public object GetPage(int i) => pages[i]; }
class ItemPinHelper { public static bool IsPinned(GameItem item) => item.pinned; }
class DebrisHelper { public static bool IsDebris(GameItem item) => item.debris; }
class EmporiumOption { public static bool SortAutoRotate; }
class TutorialUIManager
{
    public static TutorialUIManager Instance = new TutorialUIManager();
    public int calls;
    public void OnInventorySorted() => calls++;
}
class InventorySortHelper
{
    public static bool May = true, Can = true, Big, End;
    public static int Calls, Probes;
    public static GameGridInventory Target;
    public static Func<GameGridInventory, bool> Execute = grid => true;
    public static bool MaySort(GameGridInventory grid) { Probes++; return May; }
    public static bool CanSort(GameGridInventory grid) => Can;
    public static bool Sort(GameGridInventory grid, bool big, bool end)
    {
        if (!OperationBoundary.Invoked) throw new Exception("dispatch boundary must be touched before native sorting");
        Calls++; Target = grid; Big = big; End = end; return Execute(grid);
    }
}
class ItemSurface
{
    public GameGridInventory inventory = EmporiumEntry.Instance.invElement;
    public GameInventory StoredInventory(string id) => inventory;
    public void ValidateContainer(string id, string token)
    { if (id != "zone" || token != "zone-current") throw new InvalidOperationException("incorrect exposed container binding"); }
}
class LayoutAccess
{
    public JObject row = new JObject { ["kind"] = "grid", ["organization_area"] = "main_warehouse", ["action_exposed"] = true,
        ["layout_complete"] = true, ["observation"] = new JObject { ["token"] = "zone-current" } };
    public JObject Capture(JObject args) => new JObject { ["containers"] = new JArray(row.DeepClone()) };
}
class WorkbenchAccess
{
    public bool blocked;
    public void CheckInteraction() { if (blocked) throw new InvalidOperationException("inventory_interaction_blocked"); }
}

static class StorageOrganizerHarness
{
    static int assertions;
    static void Check(bool condition, string why) { if (!condition) throw new Exception(why); assertions++; }
    static void Reject(Action operation, string reason)
    {
        try { operation(); }
        catch (Exception e) { Check(e.Message == reason, e.Message + " != " + reason); return; }
        throw new Exception("expected rejection: " + reason);
    }
    public static void Main()
    {
        var items = new ItemSurface(); var layout = new LayoutAccess(); var interaction = new WorkbenchAccess();
        var organizer = new StorageOrganizer(items, layout);
        var grid = items.inventory;
        var stock = new GameItem { parentInventory = grid }; grid.childItems.Add(stock);
        var pinned = new GameItem { parentInventory = grid, pinned = true }; grid.childItems.Add(pinned);
        Check(StorageOrganizer.Area(grid) == "main_warehouse", "main warehouse");
        Check(StorageOrganizer.Area(EmporiumEntry.Instance.backInvinvElement) == "rear_storage", "rear storage");
        var bayGrid = new GameGridInventory();
        var bay = new GameItem { identifier = "storage_bay_chem", contentWindow = new ContentWindow { childElement = bayGrid } };
        Check(StorageOrganizer.BayArea(bay, bayGrid, out var tab) == bay.identifier && tab == 0, "native single-grid bay");
        bay.contentWindow.childElement = new MachineryPanelRow { panel = new MachineryIntake { content = new MachineryTabs {
            pages = new object[] { new MachineryIntake { content = new GameGridInventory() }, new MachineryIntake { content = bayGrid } } } } };
        Check(StorageOrganizer.BayArea(bay, bayGrid, out tab) == bay.identifier && tab == 1, "native tabbed bay");
        bay.owned = false;
        Check(StorageOrganizer.BayArea(bay, bayGrid, out tab) == null, "nonowned bay not supported");
        JObject Preview(string mode = null)
        {
            var args = new JObject { ["container_id"] = "zone" }; if (mode != null) args["mode"] = mode;
            return organizer.Preview(args, interaction, 1, 2);
        }
        JObject Confirm(JObject preview, bool confirm = true) => new JObject { ["plan_token"] = preview["plan_token"]?.DeepClone(), ["confirm"] = confirm };
        JObject Apply(JObject preview, long epoch = 2) => organizer.Apply(Confirm(preview), interaction, 1, epoch);
        Func<string, bool> checkStatus = expected => (string)Preview()["plan_status"] == expected;
        layout.row["action_exposed"] = false;
        Check(checkStatus("open_or_expose_storage_area") && InventorySortHelper.Probes == 0, "closed storage is read only");
        layout.row["action_exposed"] = true; layout.row["layout_complete"] = false;
        Check(checkStatus("incomplete_inventory_observation") && InventorySortHelper.Probes == 0, "complete observation required");
        layout.row["layout_complete"] = true; InventorySortHelper.May = false;
        Check(checkStatus("native_sort_menu_unavailable"), "native menu gate");
        InventorySortHelper.May = true; InventorySortHelper.Can = false;
        Check(checkStatus("native_sort_disabled"), "native action gate");
        InventorySortHelper.Can = true;
        Reject(() => Preview("invented"), "invalid_native_sort_mode");
        var plan = Preview();
        Check((string)plan["mode"] == "big_start" && plan["move"] == null && !(bool)plan["mutation_performed"] && InventorySortHelper.Calls == 0, "preview does not predict or dispatch placements");
        Reject(() => organizer.Apply(Confirm(plan, false), interaction, 1, 2), "organization_apply_requires_plan_token_and_confirm_true");
        Reject(() => Apply(plan, 3), "stale_organization_plan");
        stock.modifiedShape.minX++;
        Reject(() => Apply(plan), "organization_layout_changed_repreview");
        Reject(() => Apply(plan), "stale_organization_plan");
        plan = Preview(); stock.pinned = true;
        Reject(() => Apply(plan), "organization_layout_changed_repreview"); stock.pinned = false;
        plan = Preview(); EmporiumOption.SortAutoRotate = true;
        Reject(() => Apply(plan), "organization_observation_changed_repreview");
        plan = Preview(); layout.row["observation"]["token"] = "changed";
        Reject(() => Apply(plan), "organization_observation_changed_repreview"); layout.row["observation"]["token"] = "zone-current";
        plan = Preview(); layout.row["action_exposed"] = false;
        Reject(() => Apply(plan), "open_or_expose_storage_area"); layout.row["action_exposed"] = true;
        plan = Preview(); InventorySortHelper.Can = false;
        Reject(() => Apply(plan), "native_sort_disabled"); InventorySortHelper.Can = true;
        plan = Preview(); interaction.blocked = true;
        Reject(() => Apply(plan), "inventory_interaction_blocked"); interaction.blocked = false;
        Check(!OperationBoundary.Invoked && InventorySortHelper.Calls == 0, "rejections never dispatch");
        var modes = new[] { "big_start", "small_start", "big_end", "small_end" };
        for (int k = 0; k < modes.Length; k++)
        {
            OperationBoundary.Reset();
            plan = Preview(modes[k]);
            InventorySortHelper.Execute = target => { stock.modifiedShape.minX++; return true; };
            var result = Apply(plan);
            Check((string)result["status"] == "completed" && (bool)result["verified"] && (bool)result["layout_changed"], "verified native result");
            Check(InventorySortHelper.Target == grid && InventorySortHelper.Big == (k % 2 == 0) && InventorySortHelper.End == (k >= 2), "native button mapping");
            Reject(() => Apply(plan), "stale_organization_plan");
        }
        Check(InventorySortHelper.Calls == 4 && TutorialUIManager.Instance.calls == 4, "one whole-grid call and native hint callback per confirmation");
        InventorySortHelper.Execute = target => true;
        Check(!(bool)Apply(Preview())["layout_changed"], "native success can retain layout");
        InventorySortHelper.Execute = target => false;
        var noFit = Apply(Preview());
        Check((string)noFit["status"] == "rejected" && !(bool)noFit["layout_changed"], "native no-fit does not report success");
        InventorySortHelper.Execute = target => { stock.unitCount--; return true; };
        Check((string)Apply(Preview())["status"] == "outcome_unknown", "failed stock verification cannot be replayed");
        InventorySortHelper.Execute = target => { pinned.modifiedShape.minY++; return true; };
        Check((string)Apply(Preview())["status"] == "outcome_unknown", "failed anchored pose verification");
        InventorySortHelper.Execute = target => throw new InvalidOperationException("native failed during commit");
        OperationBoundary.Reset();
        Reject(() => Apply(Preview()), "native failed during commit");
        Check(OperationBoundary.Invoked, "exception during native call must be classified as unknown");
        layout.row.Remove("organization_area");
        Reject(() => Preview(), "unsupported_organization_area");
        Console.WriteLine("PASS " + assertions + " native storage organization assertions");
    }
}
