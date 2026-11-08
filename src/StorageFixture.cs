namespace APIbridge
{
    // Explicit developer-spawned sample; never inserted into natural loot or customer generation.
    // Tests native quantity/split/merge paths without making ordinary ammunition stackable.
    internal static class StorageFixture
    {
        internal static void Register(ModItemDirectory directory)
        {
            directory.Add("apibridge.stack_sample", () => {
                var item = DirectoryMaster.Item("small_pistol_ammo", true);
                item.identifier = "apibridge.stack_sample";
                item.name = "APIbridge 堆叠测试样本";
                item.mayStackItemFunc = (a, b) => a.identifier == "apibridge.stack_sample" && b.identifier == a.identifier;
                item.maxSlotAmountItemFunc = (a, inventory, slot) => 10;
                return item;
            });
        }
    }
}
