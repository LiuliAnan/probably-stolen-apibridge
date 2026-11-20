# S5b 已有ModData复制档的显式分叉验收

日期：2026-11-16（Asia/Shanghai）。本批完成APIbridge **0.13.0** 的命名测试副本显式分叉、真实原版保存与冷载、任务隔离，以及原版语言不一致提示的取消流程。S4按此前各批声明范围闭合；S5尚未整段完成。

## 变更与契约

定向核对本机REV13的`SaveFiles.DuplicateSlot`：原版复制完整存档文件，因此保留原runID及旧ModData中的slot绑定。此前副本因绑定不同被保护拒绝；现在只有结构有效、同run而不同slot的副本可提供一次当前加载有效的`fork_candidate`。普通读取仍返回`copied_save_requires_explicit_fork`并阻止覆盖，不能自动续接源任务。

沿用官方`GetModData/SetModData`及key `run_memory_v1`。`persistence.inspect`增加`schema_version/fork_history/fork_candidate`。`persistence.fork`必须显式提供候选令牌、源slot/lineage/revision、目标slot和`confirm:true`；确切参数见[任务API](../api/TASKS-KNOWLEDGE-API.zh-CN.md)。仅开发工具开启、有效Ready身份、非原版DevMode及命名APIbridge-test副本可用；209/210/283/285硬拒绝。普通Task白名单不允许该操作。

写前再次核验源原文完全相同，并用独立PlayerSurface恢复校验鉴定、交易及账本格式。成功后生成新lineage、改为schema2、清空全部源派发标记，保留业务历史。来源审计包含源slot/run/lineage/revision/schema/receipt_count/原文SHA256及目标slot/run/lineage。多代审计完整追加，最多16代；达到上限拒绝，不截断历史。

普通schema1不自动升级。未知schema、额外字段、损坏审计、不同run不给分叉入口，保留原文。0.12.0不认识schema2，降级会保护拒绝；这不是任意跨run迁移。ModData写入内存后`disk_commit_verified`仍为false，落盘必须另用原版保存和真实冷载证明。

## 真实284→287结果

证据物理目录：`D:/CodexArtifacts/APIbridge/s5b-explicit-fork-20261116`；工程`.local/s5b-explicit-fork-20261116`为其Junction。原始证据、存档及研究源码不进入Git。

| 项目 | 实际结果 |
|---|---|
| 来源 | 284 / APIbridge-test-S5b-1116，schema1，revision58 |
| 副本 | 287 / APIbridge-test-S5fork-1116，schema2 |
| 两者run | `484a20c2-725f-455f-8bb1-a52188a6ce22`，原版复制保留 |
| 源lineage | `e3e208fb6f9645eeacf5cb2d1d99d113` |
| 新lineage | `57a15a8cb00d40c28b640e0095393225` |
| 源ModData原文SHA256 | `9edc22d6f2ac33df70cfae36fd1244c13ff49e0f301664a644f948b59f3b2ea9` |
| 冷载后 | 第44天、现金23994、313件/134容器，完整库存结构签名一致 |
| 稳定身份 | 源已知310个原版稳定ID及数量保留 |
| 历史 | 采购120仅1笔、账本unexplained=0；shop.report载入历史1笔、本会话0笔 |
| 检测记忆 | 真实历史保留，但historical/invalidated，当前水质仍须重新实测 |
| 源派发标记 | 全部清空；副本冷载的标记与源request_id无交集 |

错误令牌和成功后重复分叉均被拒绝。源284暂停任务在287显式rebind返回`rebind_save_or_lineage_mismatch`，直接resume返回`session_save_or_projection_changed`，没有派发。287自己新建的只读任务经原版保存、退出冷载后，显式rebind仍暂停，再resume仅执行一次`shop.ledger`并完成。分叉本身的新回执可作为副本自己的标记保留，不等于继承源标记。

本批未新增采购、生产、付款或过夜。209/210/283/284/285/286六档字节均与入口相同。287在语言测试前后字节亦相同。旧任务与已完成分叉不可再次运行。

## 原版语言提示

主菜单通过原版下拉临时从简体中文改为English。一次`saves.load {slot_id:287}`真实返回`awaiting_confirmation`，文本明确保存语言zh、当前en及是否继续载入；此时heartbeat `ready:false`。随后一次`saves.confirm {accept:false}`取消，关闭载入菜单，没有进入该档。

通过原版菜单恢复Simplified Chinese并目视核对中文菜单；显式全1倍速度后正常载入287，无语言提示，核对第44天/23994及新lineage不变，再全1倍、InstantText=false正常退出。见`language-load-warning.json`、`language-warning-heartbeat.json`、`language-warning-cancel.json`、`language-restored-load287.json`及`language-restored-persistence.json`。未测试“接受语言警告后继续”的分支，也未把源任务跨档拒绝归因于语言警告。

定向核对`LoadGameUI.OnLoadClicked`：语言不同走原版确认；版本提醒针对Demo版本数字<100。现存Rev12正式版不能冒充Demo版本提示样本。原生损坏分支会尝试修复/隔离，当前载入预检查先拒绝损坏；未修改原档造样本，因此原生损坏提示及Demo/未来版本确认仍未实测。

## 构建、测试与交付

| 产物 | SHA256 |
|---|---|
| DLL | `082F178290B2ACD5AEA03D2D19FEEA99493C4FB5BB910EE0F155D1C358CA0F51` |
| manifest | `F2C004A286B7121D58D1DC63DD4AAA0771F65318D8918090B1AA5327AD80A65F` |
| dist/APIbridge-0.13.0-dev.zip | `4566C5CE216CF6278ADE3F284FE89EC54B3539DF60C04EB300CFDE89A1E4B6D3` |

build/dist/安装目录及ZIP中对应文件一致。ZIP仅`APIbridge/APIbridge.dll`与`APIbridge/manifest.xml`。官方扫描901方法，declared/detected none、manifest覆盖；7条2026-12-10起files提示保留，没有规避。84项Python测试、真正RunMemory代码的51项codec断言通过，含schema兼容、源原文变化、错误确认、审计损坏、多代和16代上限。完整日志在本批证据目录。

0.13只做受影响的持久化、身份、历史、库存和任务回归；[15格副作用矩阵](S5B-EFFECT-MATRIX-20261116.zh-CN.md)归属0.12.0 DLL249B52D2…，没有冒称在0.13重新执行或全机器复测。本机仍REV13/build26525552；Steam远端本轮重试success=false，精确远端build未知。官方文档成功缓存不足10天，未重复抓取。

## 接续与剩余

287唯一证据入口为本批`progress.json`（phase=`s5b-explicit-fork-cold-verified-day44`）及`final-slot287-after-cold.json`；最终语言检查另见`language-restored-run-finance.json`。其中投影ID是各自采集时历史，后续载入必须重新观察和唯一重绑。286矩阵分支仍第5天29614/82件/41容器；其白天转换器6费用尚未分类，unexplained=-6，不能用287差额0替代。

S5剩余包括原生outcome_unknown的实机证据、原生损坏/Demo或未来版本提示，以及其他跨局恢复边界；任意跨run自动迁移/续跑不受支持。S6d/e、S7和REV14/12月10日迁移另行验收。最后游戏及验收宿主进程0、全1倍、InstantText=false、中文恢复；本批无提交、推送或工坊发布。
