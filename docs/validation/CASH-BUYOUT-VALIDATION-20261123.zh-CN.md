# 0.17.8 · 现金买断观察专项验收

2026-11-23 · 游戏 100-REV13 · 本地候选；没有重新验收全部桥能力。

- `business.inspect.business_permit.held` 读取原版营业许可权益，不把枪械许可、当前报价或文件在柜台上当成营业权益。测试现场核对了未持证状态；购买、费用归类与冷载仍未验。
- `business.inspect.ending` 仅在原版结局层正在展示时返回 `visible:true`。`id` 来源于同一界面实例实际调用的 `SetEnding`；没有捕获到原版 ID 时返回 `null`，不从钱包变化或翻译反推结局。`reason_text` 是当前可见文本。关闭、切至统计或冷载不提供历史结局。
- `shop.ledger.property_purchase_cost` 是正数支出，按已核验的 `transactions.mode=property_purchase` 相加，从 `expected_cash` 减一次。原版 `BuyOutStore` 前后准确扣报价、取得产权且退出租/按揭才纳入；旧差额不回填，不与租金、按揭重复。账本应在经营前开始，并随原版保存。

## 实机

从 286 复制并明确分叉命名档 317 `APIbridge-test-MCP-candidate-1123`，从第 5 天按正常过夜推进至第 7 天。原版房东报价 12,000；在当前快照中精确定位一次 `[买下店铺（12000信用点）]`。回执 `b3e8debb058c468082105ac9dbda681c` 为 `invoked`，随后读取到钱包 **29,425 → 17,425**、产权 false→true、租金失效、新出现的自有房契、可见原版 `ending.id=buyout`。账本只新增一笔 12,000 房款；继承的未解释差额 **−6 → −6**，没有变成“账本对平”。

分别通过结局和统计的原版“继续”，测试检查点调用原版 `SaveGame`，退出后用新进程载入。同一 lineage 下钱包、产权和账本房款均保留，冷载不显示旧结局，**未在自有库存投影中找到房契**。没有把当场交接标为文书冷载通过；不由 Mod 补发文书。测试副本原先有足够现金，不证明自然盈利或从新局通关。

## 版本与扫描

- 候选 DLL SHA-256：`279C24FE8F54AFBEA2171C059DF7171A31D1F136C4831E596F0A7587EC0D5793`；游戏程序集：`725CB999D019DFF1FF31BED353C7F9BB8D81A7605A15DE1F80F5A3A6CF7B1D05`。
- 原版 `mod-scan apibridge` 为该 DLL 扫描 1,182 个方法，当前 `declared: none`、`detected: none`。原版也预告 2026-12-10 起 8 条文件调用将计入；未验新规则，不视为未来版本通过。
- 104 项宿主测试；7 组 C# harness，原版费用夹具 65 条断言。原始回执留在独立 MCP 本机验收目录，不入 Mod Git。
