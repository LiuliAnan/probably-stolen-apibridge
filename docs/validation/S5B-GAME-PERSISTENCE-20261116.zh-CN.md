# S5b 游戏保存与显式任务恢复（2026-11-16）

后续0.13.0显式分叉、语言警告取消及最新287检查点见[新报告](S5B-EXPLICIT-FORK-20261116.zh-CN.md)。本报告按当批版本保留历史，不代表0.13全量重跑。

后续更新：五类代表副作用×三切点15格及真实回执文件受控缺失保护已按[矩阵报告](S5B-EFFECT-MATRIX-20261116.zh-CN.md)补齐；82项Python测试。286最新为第5天29614/82件/41容器，实例入口以该报告为准。下文“矩阵仍待”是上一批历史；已有ModData复制档显式迁移、跨局和实际提示边界仍待，不扩大为S5整段完成。

0.12.0 将鉴定历史、交易与经营账本写入官方每局 ModData；宿主继续用 SQLite 保存任务。原版保存、正常退出、冷启动载入后，任务可以显式按原版物品 uniqueId 重绑；任何历史副作用均不自动重发。

## 已验证范围

独立副本 284 / APIbridge-test-S5b-1116，第44天，现金24114→23994。

| 场景 | 实际结果 | 证据（本机 .local/s5b-game-persistence-20261116） |
|---|---|---|
| 原版水质工具与历史保存 | 冷载后历史保留，标记 invalidated、historical、需复测 | knowledge-before-save.json / knowledge-after-cold-load.json |
| 实际购买后终止宿主 | 食品券120信用点，只扣一次；原 request_id 核对、冷载重绑后只核验 | purchase-crash/cold-resume.json |
| 实际生产后终止宿主 | 原版制瓶产1个瓶装水（小），电池100→96kJ；冷载产物仍1个、能量仍96 | production-effect-verified.json / production-cold-native-proof.json / production-crash-v2/cold-resume.json |
| 账本跨冷载 | ledger_id、期初24114、采购120保留，未解释差额0 | ledger-paid-after-cold-load.json |

这些场景真正 kill 自己的宿主子进程，切点在游戏回执落盘、Task记账之前；游戏随后原版保存、退出和冷启动。购买在早期候选6DF68D2A…执行，生产及其冷载在9EE5EE61…执行；最终249B52D2… DLL及新增切点证据见[S4最终回归报告](../archive/S4-BLACKOUT-REGRESSION-20261116.zh-CN.md)，不能把候选全部实机成绩写成最终DLL全量复跑。

第一次生产任务因缺少 expected_state_version 被原版执行前拒绝，原能量未变。保留 production-crash 原记录，成功生产单列 production-crash-v2。一次把已自动入库食品券再入同库存被拒绝，也未重买。原版不保存柜台临时未购物品，2券及1份报纸单列 native-unsaved-front-items.json；不算失窃。

## 实现与契约

- `src/RunMemory.cs` 使用官方 GetModData/SetModData，key=run_memory_v1，schema1，绑定 slot/run/lineage。写入内存不等于落盘；接口始终 disk_commit_verified=false，真正冷载证据另列。
- `persistence.inspect {}` 返回加载版本及 loaded_receipts。后者只包含这次从原版存档恢复的派发标记，后续内存标记不混入；completed/invoked/accepted仅说明派发记录已保存，业务结果仍须新鲜状态验证。
- `items.identities {item_ids?:[], track?:false}` 返回当前自有物品原版ID与唯一性。track=true显式调用原版GetUniqueID；只读不分配。身份只用于该slot/run，不按名称猜同一件。
- `Task(..., rebindable=True)` / HTTP创建相同字段捕获稳定锚点。重启先reconcile原回执，再rebind，仍暂停，最后另行resume。加载存档必须包含该副作用原request_id/session/operation/status标记。
- 数量改变、原版ID重复、不同slot/run/lineage、未知引用、临时窗口/顾客/报价/token及控件均拒绝猜测重绑。当前已派发步骤只重绑verify中的state引用，保留历史args，永不重新派发。
- `fresh_state_version:true`在实际派发时使用任务同一次观察的版本，并在调用前写入pending；不重试旧拒绝。
- 知识只记录真实工具证据，重载一律为历史待复测；不读取隐藏state/tags校验。账本保留正常夜间总差额与服务子区间，不重复相加。
- `shop.report.transactions_this_session`只含加载后新交易；`transactions_saved_history`单列恢复的交易。
- 原版新游戏回调先于runID/slot赋值：已修为等待有效身份再建记忆，codec也拒绝空run/负slot。285号早期候选的无身份数据保留并拒绝覆盖；新档286用于修复后冷启动验证。
- 损坏、未知字段/格式或身份不符时保留原数据、阻止写入和普通业务；不静默重建。最多262144字符，最多256条已保存派发标记；找不到标记时拒绝恢复，不能推断已执行或没执行。

官方路径采用固定快照d0538eacf763的ModHook与每局ModData；宿主SQLite和进程中断工具仅在游戏外。新增接口只固定原版存档身份，没有增加网络/进程能力或任意反射调用。

## 验收与剩余

最终80项Python测试、22项真正RunMemory codec断言通过（早期为19项，新增3项新游戏身份断言）；最终日志位于.local/s4-final-regression-20261116。

S5b仍未整段完成：AC33买卖/消耗/搬运/过夜×三切点完整矩阵、真实缺失/unknown回执、复制已有ModData存档的显式分叉/迁移、跨局恢复，以及实际可达的损坏/语言/版本提示仍待补测。当前仅同slot/run显式稳定重绑，不能宣传为通用自动续跑。新档与候选故障均保留证据。

本轮未提交、推送或发布工坊。原209/210/283保持，最终状态及哈希见STATUS。

最终DLL再次冷载284核验：313件/134容器完整库存签名一致，现金23994、采购120仅一笔、账本差额0；已产瓶仍1个、电池96，鉴定按确切原版ID找到并恢复为历史待复测。shop.report加载历史1笔、本会话0笔。证据final-build-slot284.json、final-build-verification.json、final-build-report-history.json、final-build-knowledge.json；没有重复付款或生产，正常退出。

最终DLL另在286验证搬运发布前kill无请求/无效果，以及过夜dispatch存在、尚无receipt时kill、同原请求核对与冷载原过夜步骤verify。误预期充能100的只读后续保留并取消，新任务只读核验实际98；不能把原整任务写为completed。详细证据和范围见S4最终报告。
