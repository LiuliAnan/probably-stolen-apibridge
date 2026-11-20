# S4 遗留边界补验收

日期：2026-11-14（Asia/Shanghai）。三项代表边界实测完成；最终检查点见交付段。

## 基线与改动

沿用 APIbridge 0.11.0、VERSION 100-REV13/build26525552。游戏程序集、安装 DLL 与 manifest 指纹均与11月13日最终候选相同；本轮未修改游戏 DLL，没有把历史生产周期改记成本轮全量回归。DLL SHA256：C29461CFFA0EE29DB772C772B49F75E940EF8022AC8C63AE095320489955E0DF。官方远端候选和 Steam 检查仍使用未到期缓存，远端精确 build 未知，REV14/12月10日迁移未验收。

从283第13天/28827/189件恢复，完整结构对比后重绑实例编号。原209/210指纹核对无变化；操作前备份283。测试最高全局2×，对话/队列/到离店1×，即时文字关闭。证据目录：`.local/s4-boundaries-20261114/`。

官方路径采用 MOD-04/11：真实物品、原版准入/格子预检与当前机器控件，不补丁周期或修改准入。定向核对 REV13 的 PlantHarvest/GraphUtils/MachinePrinter/MachineChemFinisher。水培与打印走原版溢出链；成型机只 TryAcceptAll，原料转移发生在尝试落位之前。官方控件没有可靠成型交付事务，保留原版回调语义并在游戏外补检查，不伪造原版硬阻塞。

宿主新增 `ManufacturingRun.finish_checked`：使用当前可见配方名称和已拥有的单件成品样本，检查该样本在输出区的原版准入及形状；无位置时不按输出按钮。它只覆盖确切样本预检，不是新的游戏 API、并发事务或所有配方保证。另修复关窗助手先选可达关闭动作，避免重叠窗口使流程误停。31项宿主测试通过，含空间不足不调用、空间恢复仍需业务验证、错误样本拒绝及遮挡关窗四项新增测试。

## S4d-09：成型输出不足与恢复

四件显式开发普通电子元件，通过正常搬运合法填满6×4输出区，没有覆盖准入规则。`storage.accepts` 对已有咖啡因药片返回 native_admission=true、placement_available=false。宿主预检返回 blocked，未按输出按钮，真实光谱仪复测原料总体积39.91mL不变。

移出一件电子元件后再次预检并调用原版输出按钮，实际新增一片咖啡因药片并落在成型机输出区。真实光谱仪读数：成品总体积5.00mL、咖啡因458uL（9.16%）；原料39.91→34.91mL。成品低浓度如实保留，不把成型成功写成高纯度。四件占位物与成品均已移出入箱。

证据：`chem-full-preflight.json`、`chem-full-after-scan.json`、`chem-released-output.json`、`chem-new-products.json`、`chem-new-product-scan.json`、`chem-recovered-reagent-scan.json`、`chem-recovery-complete-day14.json`。

没有故意按满输出原版按钮造成丢料；“原版有耗料风险”是静态结论，“宿主预检阻止耗料、释放后实际成型”是本轮实测。成型机不走商店转存链，因此不将填满所有根库存作为必要补测。

## S4f-05：当前构建枪械打印

使用既有枪械零件芯片：原版提示工作量30、金属锭1、金属打印与CNC模组。14夜：电池100kJ且缺料，次日仍100kJ、无产物、未启动。15夜：金属锭齐全但移出电池，原锭仍在原槽、无产物、未启动。13夜同时缺料/无电结果单列，不用它替代两个独立条件。

14天房东收租及15天例行盘查在睡眠前打断脚本。实际读取当前选项，支付租金209、接受盘查并得到“你没问题了。”。保留原始中断 intent 与核对记录，确认当日未睡眠后使用新的续接名称，不重投旧夜晚或重复付款。每个实际睡眠保留保险选中、可支付和夜报。

恢复100kJ电池后，16夜耗一块金属锭、14kJ，进度18/30；17夜再耗14kJ完成。六件普通电子元件合法占据输出，已有枪械零件样本预检 placement_available=false；实际生成的三件枪械零件全部落到主库存，六件占位物未变。不是“输出满则拒绝”，也未把转存写成丢失。三件产物与六件占位物随后移入新成品箱，第二块金属锭按原版开始新批，18夜进度18/30，19夜完成，三件全部落在腾空后的原输出区。两批共耗两块金属锭、56kJ，电池100→72→44kJ，共得到六件零件。

证据：`printer-output-no-part-placement.json`、`night16-printer-hydro-after.json`、`printer-congestion-result.json`、`night17-output-congestion-after.json`、`night18-hydro-healthy-harvest-after.json`、`night19-fast-crop-and-printer-after.json`、`night19-new-items.json`。

## S4c-06：自然积累与空间恢复

13–16夜以高污染、无矿物养分的显式开发水样正常生产两批共14个一格小型营养果；它们证明缺养分不统一阻断生产，但没有造成空间不足，因此没有提前判通过。随后以标准密封水配给包倒入空桶、加入真实水培营养片，水质扫描实测矿物质2.22%、水96.29%；新种子17夜8/16、生长评分90%，18夜生成5个普通及2个大型营养果，实际形状均2×2，全部留输出。前三批共占42格，尚未溢出。

下一批采用原版填料草种子继续自然累积。19夜产出4件1×2填料草、1件1×1小型填料草、2粒1×1种子，输出累计占53/54格。将其中一粒种子正常移入种子槽，20夜再收获：4件填料草全部转存主库存，1件小型填料草和1粒种子仍在原输出，六件去向均已核对。已有产物保持原位置，没有向禁止人工放物的水培输出塞占位物，没有直接调用内部生长/收获周期。释放空间后用本轮回收的种子继续。恢复前普通量具提示水量仅411mL，因此正常倒入一份750mL标准配给水，实际变为1161mL；未把开发夹具直接设置成生长完成。21夜因房东对话在睡眠前停止，读取实际选项支付租金219，核对现金27693→27474，再使用新的唯一夜晚名称续接。正常到第22天后新增4件填料草、1件小型填料草、1粒种子，全部落在腾空后的原输出区，证明恢复生产。原始中断 intent 保留，没有重跑已提交睡眠。

证据：`night19-new-items.json`、`night20-natural-accumulation-before.json`、`night20-natural-hydro-output-overflow.json`、`hydro-natural-overflow-result.json`、`night21-rent-interruption-reconciliation.json`、`night21-rent-paid.json`、`night21b-after-rent-hydro-space-recovery-services.json`、`night21b-after-rent-hydro-space-recovery-night-report.json`、`hydro-space-recovery-result.json`。

## 最终交付

最终已整理水培产物及转存物、第二批打印零件和芯片；水培种子/水/输出、打印原料/芯片/输出与DNA输入均空闲，RAS仍保持正常喂养，自动屠宰关闭。普通成品与原料按真实准入入箱，箱子全部保留主库存。

283 / APIbridge-test-S4cf-1109，最终第22天、现金27357、284件物品、93个容器；正常检查点保存、退出、重启并载入283，所有物品数量/位置/格形姿态、容器结构及13台设备签名（含电量/状态）一致。读档后再次全部设为1×，InstantText=false，保存并正常退出，进程0。原209/210、游戏程序集、安装DLL/manifest和本地ZIP哈希均与基线一致；本轮未重新构建、安装或扫描DLL。

最终证据：`final-day22-reload-before.json`、`final-day22-reload-after.json`、`reload-result.json`、`verification.json`。31项宿主测试通过，四项新增回归覆盖预检与关窗。旧 `.local/s4cf-20261109/runtime/progress.json` 已转为最新证据指针，历史第13天记录另存；下一轮从 `.local/s4-boundaries-20261114/progress.json` 接续，不重放旧夜晚。

九晚实际睡眠均保留保险选中和夜报。共3240条唯一回执：2953 completed、275 invoked、2 accepted、10条执行前拒绝，无outcome_unknown；拒绝为6次stale_state、3次item_not_currently_exposed及1次native_target_unavailable，均保留原回执并按可见状态恢复。invoked/accepted未直接作为业务完成证据，生产与重载均核对实际结果。

本轮范围不含所有枪型/配方/物种、全部根库存同时满、S4a/b未勾选项、S5b持久化或S6d特殊业务。
