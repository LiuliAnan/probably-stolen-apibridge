# S5 任务与恢复最终验收（REV13声明范围）

日期：2026-11-16（Asia/Shanghai）。开发版 **0.14.0**。S5按当前REV13已声明的代表操作与安全恢复契约闭合；不承诺任意跨run自动迁移、所有副作用类型或未来版本兼容。S6d/e其余、S7及REV14/2026-12-10迁移独立保留。

## 验收对应关系

| 编号 | 通过范围与证据归属 |
|---|---|
| AC09 / AC33 | 0.12.0完成买、卖、制瓶耗电、搬运、保险过夜五类代表×三切点15格、13次新宿主kill及真实回执缺失保护，见[矩阵报告](S5B-EFFECT-MATRIX-20261116.zh-CN.md)。本轮0.14.0补真实DLL生成unknown回执、两次SQLite关闭/重开、原成功回执恢复及冷载后只验证不重派发。 |
| AC10 / AC34 | [S5a报告](S5A-S6A-S3A-VALIDATION-20261108.zh-CN.md)保留严格1倍普通经营日、玩家移动前提变化、停止/显式恢复及真实F11/F10证据。本轮补载入原版提示期间resume/rebind拒绝、接受提示后仍暂停、不同slot/lineage/run不续跑。 |
| AC11 | 开发夹具、故障注入、正常工具检测和业务效果分别记证据；原版DevMode时普通观察/动作被阻断，历史检测不冒充当前真值。既有工具与[游戏保存报告](S5B-GAME-PERSISTENCE-20261116.zh-CN.md)的实际检测成绩保留原版本归属；本轮不补钱/造物/生产。 |
| AC12 / AC35 | 0.12.0宿主SQLite与每局ModData、购买/生产真实保存及冷载；0.13.0命名副本分叉、旧任务隔离；0.14.0第二代分叉冷载、已成功副作用的保存标记、显式rebind后仍暂停及另resume验证完成。损坏副本在当前加载契约的预检查处安全拒绝；语言取消/接受均有真实证据。 |
| AC41 | 0.5.0最终accepted/hotkeys/trade4x证据见S5a报告，不声称在0.14重跑整日。当前0.14回归全局、对话、队列、到离店均1倍、InstantText=false；后续领域回归按受影响范围追加。 |

本轮没有把0.12的15格矩阵、0.5的完整交易日或历史全机器验收改写成0.14同哈希全量复跑。

## 本轮实现

沿用官方ModHook与每局ModData；原版加载界面已有的固定handler继续承担实际载入和确认。没有新增反射目标、Harmony补丁、游戏内网络或进程能力。

- 新`saves.inspect`只在主菜单读取载入菜单及当前原版提示。heartbeat同时提供`load_dialog`。
- `saves.load/confirm`共用`SaveAccess.PollLoad`：当前提示优先于Ready；接受第一条后若出现第二条，继续返回`awaiting_confirmation`，每条分别显式确认。Ready后核对实际slot，绑定不符返回unknown。`saves.confirm`缺少布尔accept在调用原版前拒绝。
- Task创建、推进、resume和rebind检查顶层Ready及原版提示；提示期间暂停或拒绝，取消/接受提示均不自动续跑任务。
- `SaveAccessHarness`编译真实`SaveAccess.cs/OperationBoundary.cs`，仅原版边界用stub；23断言覆盖连续Demo→语言提示、第二次取消、错误slot、损坏预检查和confirm后异常。它不是实机Demo存档测试。

## 实机语言与损坏边界

证据根：`D:/CodexArtifacts/APIbridge/s5-final-20261116`，工程`.local/s5-final-20261116`为其Junction。

原版主菜单临时English下，一次load287返回真实zh→en警告，`saves.inspect`与heartbeat读取同一提示；source287未派发的只读任务resume/rebind被拒绝。提示未关闭时load288拒绝`load_dialog_already_open`；confirm缺accept拒绝`accept_boolean_required`，原提示仍保留。一次显式accept=true后原版载入287，实际slot/run正确，旧任务仍暂停、无结果无pending，直接resume因投影变化拒绝。23994现金不变，未保存287。语言取消分支属于0.13真实验收；本轮已恢复简体中文并目视核对，后续正常载入。

证据：`language-warning*.json`、`task-blocked-during-native-warning.json`、`language-negative-*.json`、`language-explicit-accept.json`、`task-after-language-accept-still-paused.json`。首次读档完成到heartbeat刷新之间的短暂未就绪使创建任务被拒绝；随后只刷新观察成功创建，没有重复load或派发业务。

原版复制287得到新288工作副本和新289损坏边界副本。只对289备份全部字节后写入受控截断内容，一次真实load289返回`rejected/save_not_intact:not a save file`（request `1695688638ac4e0d9e36ba56add50d69`），没有进入原版加载/repair/quarantine，也没有pending提示；finally恢复完整原字节并核对。证据：`damage-load-rejected.json`、`damage-no-native-repair.json`、`damage-original-restored.json`。

**损坏验收证明的是当前桥接预检查安全拒绝，不是原版repair提示已实测。** 现存正式Rev12不满足Demo数字<100的提醒条件；未伪造Demo/未来版本、未破坏原档。连续提示用真实桥接代码harness覆盖；实机Demo原档及未来REV14/12月10日变更归版本兼容后续，当前不支持/不声称已通过。

## 第二代分叉与跨run拒绝

287→288显式分叉读取当前候选六参数，保留284→287→288两代完整审计、鉴定/交易/账本历史，清空源派发标记。288新lineage=`3d58c7527e2c4e5d97996032ac76cf05`，同run=`484a20c2-725f-455f-8bb1-a52188a6ce22`。源287 lineage=`57a15a8cb00d40c28b640e0095393225`，源revision60。普通schema1和最多16代限制不变。

source287旧任务在同run但不同slot/lineage的288上rebind/resume均拒绝。另一次真正冷启动载入286，其run=`2092c80c-48e5-4a1a-afb4-3f736fd80c5c`，同一任务rebind拒绝`rebind_save_or_lineage_mismatch`、resume拒绝`session_save_or_projection_changed`。rebind只派发`items.identities/persistence.inspect`观察，任务步骤`shop.ledger`未派发，结果/pending均空。286只读后退出，29614/82件/41容器不变且没有保存。证据：`source-task-refused-on288.json`、`different-run-native-refused.json`、`cross-run286-readonly.json`。

同slot不同run边界有本轮单元测试；以上实机不同run同时也是不同slot，不混称同slot实测。任意跨run迁移/续跑明确不支持，拒绝就是当前恢复契约的验收结果。

## 真实DLL unknown与冷载恢复

一次Task将288现有printer_b电池从打印机电源槽搬到主库存，实际`storage.accepts`通过。桥接拿到真实完成回执后，验收包装器仅对这一笔向宿主抛TimeoutError，模拟成功效果未被Task记账，pending保持原ID、results为空。没有新增购买、消耗、生产或过夜。

原request=`df205946e856431993b0320caf357aa9`。保存原dispatch和原完成receipt字节，将完成receipt临时escrow，再由验收脚本发布**完全相同原ID/原request内容**，触发生产DLL现有`previous_dispatch_without_receipt_no_replay`分支。DLL真实生成`outcome_unknown`，原dispatch字节未变、原版搬运未再执行。这是明确的传输故障注入，不是游戏自然异常，也不是正常Bridge主动重投策略。

两次关闭/重开SQLite后restore/reconcile/resume都保留pending和needs_review，拒绝`pending_effect_not_confirmed_no_replay`，index0/results空。保存生成unknown的原始字节，exclusive恢复原成功receipt；同原request核对后Task停在verify，未resume。原成功/unknown两份证据均保留，通信目录恢复原成功字节。见`native-unknown`目录的intent、两个原回执、两个journal-reopen记录、restored与reconciled记录。该两次为SQLite关闭重开，真正宿主进程kill归0.12矩阵，不混称本轮kill。

288经原版SaveGame、正常退出、真实新进程冷载后，完整313件/134容器结构签名、财务、第44天、两代审计一致；保存中的原成功items.move标记存在。旧投影直接resume拒绝；正式Task.rebind重建稳定实例引用后仍paused，另resume只验证电池位于stock/数量1后completed，恢复期间新增items.move派发为0。验收助手完整签名重绑与正式Task.rebind分开记录，前者不冒充产品算法。API的`disk_commit_verified:false`保持原语义，磁盘保存由实际冷载外部证据证明。

唯一最新288入口：`progress.json`，phase=`s5-final-cold-verified-day44`，最终`final-slot288-after-cold.json`、`final-persistence288.json`、`cold288-verification.json`与`unknown-task-cold-completed.json`。24台机器的普通显示/供电/槽位签名也逐台与保存前一致。稳定ID尾号4719水样的历史records与源287冷载证据完全相同，仍historical/invalidated、current_measurement=false，见`final-known-history288.json`；未给无历史的另一水样补造记录。printer_b电池现在主库存，不在打印机槽；没有消耗电池能量。已完成脚本、分叉和任务均不可重跑。

核心冷载任务完成后，附加`knowledge.read {}`因缺item_id安全拒绝，随后按确切实例补齐参数。一次仅扫描旧通信文件的冗余审计进程已停止，改按文件时间筛出本次46个候选记录完成核对；没有在该审计中再执行业务，不把这次停止计为AC33宿主中断用例。

## 测试、产物与收尾

90项Python测试、51项真正RunMemory codec断言、23项真实SaveAccess代码边界断言通过。官方游戏内扫描903 methods，declared/detected none，manifest覆盖；7条2026-12-10起files提示如实保留。build/dist/安装/ZIP对应文件字节一致，ZIP仅DLL与manifest。

| 产物 | SHA256 |
|---|---|
| APIbridge.dll | `59B4511DAF18BD974DC15438419E652369C99E9C7AE656215868004C906207AC` |
| manifest.xml | `B8F4567E60136F89A2F405025B4B001A54B90DE8F9079D20B5552C898E9384DB` |
| dist/APIbridge-0.14.0-dev.zip | `773607ED8BC29AEB47F11F630102790C14513AE170F7AD6D9B476A1087132AE9` |

本机REV13/build26525552，程序集SHA256=`725CB999D019DFF1FF31BED353C7F9BB8D81A7605A15DE1F80F5A3A6CF7B1D05`。官方成功缓存11月13日不足10天，Steam11月16日失败不足24小时，不重复抓取；精确远端build未知。

原209/210/283/284/285/286/287七档字节与入口一致；新289完整恢复。288最终第44天/23994/313件/134容器。全1倍、InstantText=false、简体中文，正常退出后游戏与本批验收宿主进程0。最终核验见`final-verification.json/final-fingerprints.json/PASS.txt`。286历史白天转换器6费用仍unexplained=-6，未用288账本差额0覆盖或凑平。

当前分支codex/apibridge-s4c，保留全部既有改动。本轮无提交、推送或工坊发布。下一阶段为S6d/e其余或S7普通多日组合；未来版本迁移仍需新样本和新扫描。
