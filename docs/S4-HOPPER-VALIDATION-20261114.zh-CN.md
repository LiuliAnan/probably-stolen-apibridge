# S4b 料斗补验收

日期：2026-11-14。S4b-01/02/03已完成；最终283检查点为第26天、现金26871、307件、95个容器，正常退出冷启动重载一致。

## 范围与基线

目标S4b-01/02/03；283 / APIbridge-test-S4cf-1109，从第22天、现金27357、284件恢复。程序集仍REV13/build26525552，安装DLL为C29461CF…，未改动或重新安装DLL。远端更新检查沿用11月13日未到期缓存，远端精确build未知，REV14与12月10日迁移不在本轮范围。

官方MOD-04/11负责真实物品、库存/面板；宿主沿用已有HopperHelper连接、筛选与原版UI回调。机器生产和三个夜间调度时段仍完全由原版正常营业/睡眠执行，不直接调用生产或RunWindow，不把手动run算为夜间证明。新增宿主HopperFollowupRun只负责对面板、配置、逐实例转移及同名产品整体数量核对；34项宿主测试通过。

本轮开发箱子和料斗明确作为夹具，箱子均留主库存，未套箱。最高全局2×、对话/队列/到离店1×，InstantText=false。每夜保险与费用、夜报独立保留；超时/未知结果先查原request_id。

## 准入发现

机器局部SetupOutputGrid拒绝普通物品，但完整原版准入对料斗有例外。实机storage.accepts对进料斗返回：水培输出native_admission=true、placement_available=true；水培种子/模块槽false；成型输出true。第一次宿主负向预期不符在搬运/生产前停止，实际回执均正常，没有未知副作用。随后按真实规则调整路线，不覆盖准入、不修改标签。

证据：new-domain-hopper-admission.json、admission-plan-adjustment.json。实际放置与生产结果见后续段落。

## 晚期双来源接力

第22夜，两只输入料斗同order11，分别位于水培输出和成型输出，指向中转箱同一出料斗；中转箱输入料斗order12指向独立成品箱。on_add/on_move全部false。正常睡眠后实际新生长7件填料草类物品及1件真实成型药片，全部经过中转落入成品箱，水培/成型输出只留各自料斗。逐实例核对既有药片数量不变，同名药片整体实例集合没有新增或丢失。没有调用hoppers.run；保险及夜报保留。

证据：late-relay-before-day22.json、night22-late-dual-source-relay.json、late-relay-result.json。宿主结果检查曾按中文“料斗”匹配，但原版显示名称为编号；改用已验证的确切料斗实例编号核对。逐物品重复查询容器的只读宿主脚本已停止并改为单次查询，没有重跑睡眠。

## 逆序滞留与恢复

第23夜将中转出料提前为order11，两路输入改为order12。第二粒种子来自上一晚真实收获，水量不足时正常倒入标准配给水，另按原版按钮生成第二片药片。正常睡眠后新收获7件填料草类物品与第二片药片全部留在中转箱，第一片仍在成品箱；证明同属晚期时段仍按order决定接力是否赶得上。未调用手动run，未把滞留当成丢失。第24夜不再投入种子或另做药片，中转料斗保持order11，正常睡眠后此前滞留的7件作物和第2片药片共8件全部转入成品箱，逐实例和同名物整体数量守恒，中转箱只留两只料斗。

证据：flow-refill-water.json、flow-product2-native-finish.json、early-relay-before-day23.json、night23-reversed-late-relay-buffer.json、early-relay-buffer-result.json、buffer-recovery-before-day24.json、night24-buffer-drain-recovery.json、buffer-drain-recovery-result.json。

## 单格共享目标争用

使用原有空腰包3×3、出口料斗占2×2，四粒真实收获种子按原版搬运占位，预期只留一个1×1药片位置。两只同order11输入料斗分别从成型输出和中转箱运送本轮的两片原生药片；实际预检占用8/9格，两个药片各自单独预检均可放入。第25夜两只输入同order11、即时触发关闭，结果只有一片进入腰包，另一片留在原来源；两片及所有同名药片的确切实例集合和数量均不变。没有依据内部uniqueId预告胜者，按实际结果记录。

证据：capacity-race-before-day25.json、capacity-one-cell-preflight.json、night25-one-cell-shared-target-contention.json、capacity-race-result.json。随后将一粒占位种子正常搬入成品箱，释放一格；在成型源与腰包窗口可达时调用原版“立即转运”，第一次moved_units=1，剩余药片进入腰包；再次moved_units=0。两片及所有同名药片实例集合/数量守恒。这是明确的手动容量恢复，未重跑夜晚。证据：capacity-recovery-intent.json、capacity-manual-recovery-run.json、capacity-empty-repeat-run.json、capacity-recovered-day26.json、capacity-recovery-result.json。

## 最终交付

清理后5只料斗均保留在主库存中的中转箱：三只进料斗已断连、allow空列表、on_add/on_move=false，两只出口没有输入连接。两片成型药片和占位种子收回成品箱，原腰包恢复空，水桶归化学箱；水培种子/水/输出、成型输出、打印芯片/原料/输出与DNA输入空闲，RAS保留喂养、自动屠宰关闭。没有继续过夜。

全部倍率恢复1×、InstantText=false，检查点保存后正常退出。新进程与新bridge session冷启动载入283，第26天、现金26871、307件、95个容器；完整库存布局、13台机器签名、5只料斗设置及最终断连状态一致，再次保存并正常退出。此处核对的是收尾后断连状态，不宣称运行中的生产连接跨重载复跑。

四晚正常睡眠的服务与夜报均在本轮证据目录：

| 天数 | 服务前现金 | 已选服务合计 | 保险 |
|---|---:|---:|---|
| 22→23 | 27357 | 122 | 已选、可支付且夜报确认已支付 |
| 23→24 | 27235 | 122 | 已选、可支付且夜报确认已支付 |
| 24→25 | 27113 | 121 | 已选、可支付且夜报确认已支付 |
| 25→26 | 26992 | 121 | 已选、可支付且夜报确认已支付 |

34项宿主测试通过（新增3项，防额外同名实例、数量损失和错误去向）。唯一回执1994条，状态{"completed": 1841, "invoked": 147, "rejected": 4, "accepted": 2}，拒绝原因{"stale_state": 4}；没有outcome_unknown。completed/invoked/accepted仅为接口阶段，业务结论由实际实例、夜报和重载证据单独核对。

游戏进程0，209/210、目标程序集、安装DLL与manifest及ZIP哈希均和基线相同。仍REV13/build26525552；本轮未重构建、安装或执行官方扫描，845方法扫描属于11月13日历史证据。远端精确build仍未知；共享缓存中官方成功检查未满10天、Steam失败未满24小时，不把本地版本核对写成远端最新确认。

最终证据：`.local/s4-hoppers-20261114/verification.json`、`PASS.txt`、`final-day26-reload-before.json`、`final-day26-reload-after.json`、`reload-result.json`。最新接续只用`.local/s4-hoppers-20261114/progress.json`，旧runtime和边界进度入口已改为指针并保留原记录备份。

未穷举所有料斗数量/同顺序竞争排列、全部根库存满或随机事件；既有满目标不转运/恢复证据保留原版本归属。
