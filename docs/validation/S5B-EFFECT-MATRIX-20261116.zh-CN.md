# S5b 副作用中断矩阵补验收（2026-11-16）

后续0.13.0显式分叉、语言警告取消及最新287检查点见[新报告](S5B-EXPLICIT-FORK-20261116.zh-CN.md)。本报告按当批版本保留历史，不代表0.13全量重跑。

本批补齐 AC33 的 **五类代表操作 × 三切点，共15格**，并实测真实搬运后回执文件缺失时宿主保持待核对。消费代表采用原版制瓶耗电，不扩大到所有食品、药品或一次性工具。S5 整段仍未完成，复制已有 ModData 存档的显式分叉/迁移、跨局及实际可达的版本/语言/损坏提示仍待完成。

本批沿用最终 0.12.0 / REV13 / build26525552，DLL `249B52D23F17C39EF336CB0E289AA5504A05ED2A7D91D12041AAA589D5C3F86F`。没有 C#、构建、安装或 ZIP 变化，没有重新声称全功能扫描或全机器复跑。新增实现只在游戏外验收工具；官方 ModData、主线程业务和原版保存路径不变。

## 当前检查点

- 独立 **286 / APIbridge-test-S4final-1116**，从第4天29705推进到**第5天29614，82件/41容器**。
- 物理证据：`D:/CodexArtifacts/APIbridge/s5b-effect-matrix-20261116-1258`；工程入口 `.local/s5b-effect-matrix-20261116-1258` 为 Junction。
- 当前实例：`progress.json`，phase=`s5b-effect-matrix-cold-verified-day5`；最终快照 `final-day5-after-cold.json`。
- 总核验：`matrix.json`、`final-verification.json`、`final-fingerprints.json`、`unit-tests.log`、`PASS.txt`。
- 所有证据目录都已执行，**不能重新 interrupt、cold-resume 或重放其中夜晚、采购、销售、制瓶**。

## 三切点矩阵

发布前要求 pending 已提交且 req/dispatch/res 均不存在，取消仍保留 pending。严格派发后要求 boundary 明确记录 `receipt_present_but_not_read=false`。回执后要求原版回执已落盘而 Task 尚未记录；不能仅凭配置里写了 after_dispatch 就算严格窗口。

下表路径默认在本批证据根；`S4旧证据`指 `.local/s4-final-regression-20261116`，仅复用已有证据，没有重跑。

| 代表操作 | 发布前 | 已派发且尚无回执 | 回执落盘、Task未记账 |
|---|---|---|---|
| 购买营养果 | buy-before-dispatch | buy-after-dispatch | buy-after-receipt |
| 按顾客需求售果 | sell-before-dispatch | sell-after-dispatch | sell-after-receipt |
| 制瓶消耗4kJ | consume-before-dispatch | consume-after-dispatch-strict | consume-after-dispatch |
| 电池搬运 | S4旧证据/move-before-dispatch | move-after-dispatch | move-after-receipt |
| 原版保险睡眠 | sleep-before-dispatch | S4旧证据/sleep-after-dispatch | sleep-after-receipt |

本批13次真正终止自己创建的宿主子进程，加上复用的两个旧切点，共15格。每一格的实际状态、proof路径和边界在 `matrix.json`，不是按请求配置推断覆盖。

制瓶第一次 after_dispatch 切点实际已出现回执，因此归入第三列；另建 strict 目录捕获第二列。两次都实际各产一瓶，没有重试同一副作用。旧过夜证据只采用其第0步冷载核验通过，原后续误期望充电100已取消，不把原整任务说成 completed。

## 钱物与原请求恢复

两笔采购各12，两笔销售各14；均走原版柜台结算。发布前切点现金、所有权和天数不变。实际交易均核对原 request_id；部分任务同投影显式恢复，末笔销售及制瓶严格切点在真冷载后显式重绑并完成。恢复不重新派发原动作。

制瓶电池96→92→88kJ，输出增加2个小瓶；原转换器关闭并卸下，生产使用现有电池，没有补电或补钱。两次测试搬运把充能电池放充能器、净化电池放净水器，冷载核对目标及数量后取回主库存。最终充能器、净水器、集水器无电池，两转换器关闭；打印机旧输出各6瓶保留，制瓶机新输出2瓶、供电电池88。

只执行一个新夜晚，第4→5天；原版保险和清洁均选择且可支付，夜报确认保险与清洁，实际扣95。钱包：`29705−24采购＋28销售−95夜费＝29614`。原账本累计正常睡眠差额−384，本批交易4笔，历史白天转换器费用6仍未分类，继续如实 `unexplained_cash_delta=-6 / cash_reconciled=false`，没有把差额凑成0。

三次完整退出、冷启动、原版载入，分别验证搬运/首轮制瓶、交易/严格制瓶、最终过夜。第二次冷载前83件中有一份柜台 front 临时报纸，原版不保存，单列 `native-unsaved-front-items.json`；其余82件完整库存签名一致。最终第三次冷载82件/41容器签名一致，不把报纸算作销售、失窃或耗料。

## 真实文件缺失的受控试验

`move-after-dispatch` 在一次真实搬运后，将**该原请求唯一的真实回执文件**移到证据目录 escrow，保留原始字节及 SHA256。文件确实缺失期间，reconcile 保留 pending；显式 resume 报 `pending_effect_not_confirmed_no_replay`，tick 不派发。随后恢复完全相同的原始字节，核对同一个 request_id 后暂停，最终冷载只验证搬运结果。

这是受控通信故障注入，不声称游戏自然丢回执。证据：`receipt-loss-intent.json`、`escrow-native-receipt.json`、`missing-receipt-blocked.json`、`receipt-loss-restored.json`，均在该切点目录。没有伪造游戏业务结果，没有替换 request_id 或删除原始证据。没有为了制造原生 `outcome_unknown` 故意破坏游戏；该状态、processing和回执冲突继续由宿主单元测试验证拒绝重放，原生未知结果实机诱发仍未覆盖。

`tools/effect_recovery_acceptance.py` 增加上述可选探针和更密集的派发切点观察。探针异常时恢复原始文件；若位置出现不同字节的新回执，保留双方并报错，不覆盖。进程若在 escrow 期间崩溃，先恢复该原请求的 escrow，再核对，不能重跑 interrupt。

## 检查与剩余

82项宿主测试通过，包括新增的原始回执字节恢复和探针异常恢复测试。安装 DLL、清单、build/dist及 ZIP 对应内容哈希一致；ZIP条目为 `APIbridge/APIbridge.dll` 与 `APIbridge/manifest.xml`，原包 SHA `B922B0392A4AADD76BFC546AE3093650A7E3BAAD0DEE51EC30FB68735A0DAEA5`。

原209/210/283及本批未操作的284/285存档字节均与入口一致。最终全部1×、InstantText=false，正常退出游戏，无验收宿主遗留。没有提交、推送或工坊发布。Steam来源按24小时失败重试规则重新检查，官方接口仍返回 success=false，远端精确build继续未知；官方文档成功缓存未满10天，未重复获取。未来REV14及12月10日迁移未验收。

下一批优先实现已有ModData复制档的**显式**分叉/迁移：保留源slot/run/lineage审计，不允许旧任务跨局直接续跑。目前仍硬拒绝不同绑定，不可静默修写285。其后补可达的版本/语言/损坏提示与跨局拒绝，以及S6d/e和S7；不要把本次代表矩阵扩大为S5/S6/S7整段完成。
