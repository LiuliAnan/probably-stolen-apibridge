# 任务、经营观察与检测历史

0.16.0增量S5：鉴定、易货、地下第3轮、按揭首期、剧情借出和晋升均通过回执后宿主kill/原请求reconcile/真冷载/显式rebind和resume核后态。普通Task允许`documents.*`；开发工具仍不进入任务。业务参数见[特殊API](S6-SPECIAL-API.zh-CN.md)，历史unknown及第2轮错误UI谓词保持暂停的限制见[报告](../validation/S6-DE-VALIDATION-20261117.zh-CN.md)。完成目录不得再次运行一次性验收脚本。

0.14.0当前S5按REV13声明代表范围闭合，见[最终报告](../validation/S5-FINAL-VALIDATION-20261116.zh-CN.md)。0.12矩阵、0.13首次分叉、0.14unknown/提示/跨run拒绝各保留版本归属；任意跨run自动续跑不支持，未来版本兼容另验。

11月16日0.12.0新增游戏内鉴定/账本保存、原版稳定身份与同slot/run显式任务重绑，见[游戏保存报告](../validation/S5B-GAME-PERSISTENCE-20261116.zh-CN.md)。宿主SQLite首批见[宿主报告](../validation/S5B-HOST-RECOVERY-20261116.zh-CN.md)，当前结论以顶部最终报告为准。

本段对应S5a、S6a、S3a的首批实现。游戏内仍走主线程与原版回调；宿主不调用模型。实际验收范围和最终哈希见STATUS。11月16日后续补齐五类代表副作用×三切点15格，并完成真实搬运后回执文件受控缺失的拒绝重放，82项宿主测试通过，见[矩阵报告](../validation/S5B-EFFECT-MATRIX-20261116.zh-CN.md)。0.13.0补完命名测试副本显式分叉及语言警告取消，见[报告](../validation/S5B-EXPLICIT-FORK-20261116.zh-CN.md)；0.14的unknown/语言accept/损坏预检查/不同run拒绝见最终报告；Demo实机和未来版本兼容未实测，任意跨run迁移不支持。

## 游戏接口

| 接口 | 参数与结果 |
|---|---|
| `bridge.stop` | 停止后续业务请求并恢复本轮9项加速设置；返回`stopped/stop_epoch`。当前已执行的操作仍需核对回执。 |
| `bridge.resume` | 等同恢复游戏桥接；不会自动恢复宿主旧任务。F10/F11保留相同语义。 |
| `state.query {resource:"trade"}` | 交易观察增加`readiness`：到离店锁、交互阻塞、对话收尾、当前柜台商品是否全部可观察`counter_goods_complete`、迎客/关闭交易/整理条件及`wait_reason`。只比较已经放上当前柜台的商品，不读取未来队列；所有条件仍在动作时重新核验。 |
| `business.inspect` | 当前激活的交易需求/限制、选中行的报价拆分文字；日历/状态/晨报的当前页文字；闭店服务行的显示文字、选择和可切换状态。面板关闭时相应块`available:false`。 |
| `knowledge.read {item_id}` | 指定实例最近实际工具结果，分`water/magnifier`，包括检测时间、工具/目标实例、历史来源、有效性及失效原因。允许查询关闭的自有库存中已知实例，无须打开容器。 |
| `items.detail {item_id}` | 增加`appearance`和`knowledge`。外观词条直接来自普通提示，工具细节仍必须实际使用对应工具。 |
| `developer.inspection.samples {family}` | 仅命名测试档；`food_stamp`（默认）/`cigarette`。构造原版标准与异常样本，不授予普通查询鉴定知识。 |

`business.inspect.negotiation.customer_budget`没有原版明确显示的数值时为null，不能解释成0或无限；原版说出的预算可以在显示文字中读取。需求和报价保留原文，不把内部顾客资金、未来队列、隐藏行情、鉴定正确答案补入返回值。商品当前报价/拒绝原因继续见`trade.inspect.goods`。服务费用保留原版显示的文字，是否可切换以实际控件为准。`night_services.rows[].toggle_action_id`对应该服务的原版按钮；用新鲜`state_version`调用`action.execute`，执行后重新读取选择和费用。按钮过期、不可交互或不可达时遵循原版拒绝。

`appearance.terms`是普通玩家提示的可见文字分行，包含名称、厂家、公开类别与描述；不从隐藏标签推导真伪。放大镜的外观标准/异常映射继续由`inspection.read`提供。本批代表是食品券、香烟和水样，不能由此推定所有物品类型已完成。

`counter_goods_complete:false`也可能由交易面板持续遮住部分柜台商品造成，并非始终是动画等待。批发准备先用`trade.close`任务关闭面板，等待该条件为true，再收集全部未拥有商品并逐件移到玩家侧柜台，最后`shop.control {action:"greet",customer_id}`重开报价并调用`trade.wholesale`。现有脚本封装为`TradeRun.prepare_wholesale`。迎客完成只表示可以开始准备本次交互，不承诺每件商品都已经可直接操作。

## 历史检测的边界

`records[].historical:true/current_measurement:false`始终表示过去实际工具的结果。`validity:no_observed_change`表示没有观察到相关变化，**不是当前水质实时读数**。要取得当前内部属性，重新实际检测。

- 以当前投影中的实例对象为键，不按名称共用；完整搬运/旋转/镜像不自动清除历史。
- 普通提示、数量/批次、实例消失或销毁的变化使结果失效；延迟刷新的估价、基础价、购买价及买入时移除的“未拥有”前缀不算样本变化。实际容量、标签及检测提示等内容变化仍会失效。
- 接口混液、其他可能改变样本的工具操作、分堆/合并和机器处理动作使相关记录待复测；原版正常入睡钩子使夜间加工/腐败前的记录失效。
- 即使失效也保留历史证据与原因，不伪造新读数；新实际检测替换该工具类别的最近记录。
- 不读取隐藏状态作指纹比较。未改变普通提示、且不经过已接入动作/睡眠钩子的外部修改无法保证识别，所以历史结果始终不冒充实时值。
- 原版保存后的同slot/run冷载可按原版uniqueId恢复历史，统一标记待复测；进入/退出Dev Mode重建投影时保留记忆，同样不能冒充当前检测。不同局和复制已有ModData档不自动迁移。

## 宿主任务

`host.tasks.Task`每次`tick()`先观察，再执行至多一次副作用，或继续核对此前效果。`snapshot()`返回当前步骤、等待原因、已派发回执、待核对request_id和真实墙钟超时。步骤最多128个；默认每步120秒，可以设1～3600秒；1倍/加速均依据条件推进。

支持步骤：

| kind | 说明 |
|---|---|
| `call`（默认） | `operation/args`，必须提供`verify`可观察完成条件；可提供`until`等待执行条件和`guard`精确实例/顾客前提。回调返回invoked之后只观察，不重复调用。 |
| `wait` | 必须提供`until`；可提供`wait_reason`。 |
| `customer.next` | 等待当前或下一位原版顾客；自动到达优先于等待按铃；到达后原版迎客、仅推进可见普通对话，不选择剧情分支。 |
| `customer.leave` | 必须给当前`customer_id`；可送客时调用一次，之后等待自行离场或原版过渡锁释放。 |
| `trade.close` | 等待到离店锁与交互允许，再关闭交易、等待可整理状态。 |

条件形如`{"path":"state.trade.store_state","eq":1}`。根为`state`（同次完整普通观察）和`result`（最近回执的data）；支持`eq/ne/in/exists`。物品数组可用具体实例id选择，例如`state.items.instance:...:78.container_id`。调用步骤的guard只检查派发前，verify检查派发后；玩家改变后续步骤前提时暂停并要求重新规划。

```python
from host.client import Bridge
from host.tasks import Task
import time

b = Bridge()
task = Task(b, [
    {"name":"开店", "operation":"shop.control", "args":{"action":"open"},
     "verify":[{"path":"state.trade.store_state", "eq":1}]},
    {"name":"迎客", "kind":"customer.next", "timeout":180},
])
while task.status == 'running':
    print(task.tick())
    time.sleep(.25)
```

结果未知或通信异常后保留同一个request_id，不自动重放。`resume()`只读取该id的迟到回执；仍为未知或被拒绝时不会继续。需要重新确认事实、放弃旧任务并提交新计划。读取回执成功后先核对原步骤效果，不重复成交/消耗。`action.execute`因过期状态被拒绝也会暂停，不能默默忽略错误。

`task.pause()`停止后续步骤并通过`bridge.stop`恢复加速；在途操作可能已执行，需要看其回执。F11或`stop_epoch`变化会让任务保持暂停，即使已经按F10。恢复顺序为：先F10或`bridge.resume`，再显式`task.resume()`；后者重新观察会话/存档/投影及原前提。跨存档不能继续使用旧实例id。

## 可选HTTP入口

`python -m host.server`，沿用本机18766端口与原有Host/Origin限制：

- `POST /tasks`：`{"name":"任务名","steps":[...],"rebindable":true}`可选稳定锚点后创建并后台执行；省略rebindable保持原投影策略。
- `GET /tasks`：列出持久任务历史；`GET /tasks/<task_id>`：查询进度。
- `POST /tasks/<task_id>`：`{"action":"stop"}`、`resume`、`cancel`、`reconcile`或`rebind`。reconcile仅核对原pending回执，不启动任务，游戏离线时也能读取。
- 同时只允许一个未结束任务；运行期间`POST /call`仅允许普通状态查询、能力查询与停止/恢复，其他操作先停任务。
- 正式宿主默认使用通信目录同级的 `<目录名>-host/tasks.sqlite3`；可用 `--task-store` 指定目录。记录恢复后保持暂停或待核对，不自动派发；按原request_id核对成功后显式resume。
- `Task(..., journal=TaskJournal(directory))` 或 `TaskManager(..., journal_dir=directory)` 开启脚本写盘；不传参数仍为内存任务。派发前提交意图、完成回执及步骤；写盘失败停派发。同一库只能有一个宿主，格式未知/损坏保留原文件并拒绝恢复。
- 游戏session/identity_scope改变时拒绝直接resume；opt-in任务先reconcile，再在同slot/run/lineage下显式rebind唯一原版ID，仍暂停，另resume。临时顾客/窗口/容器/控件/token要求新计划；不复用旧编号。重启时不沿用旧monotonic值，显式恢复重新计时。
- 取消保留未确认请求和回执；取消不是无副作用证明。它允许调用者重新规划，但不会自动重投旧操作。鉴定历史/账本写入官方每局ModData，仍需原版保存和真冷载确认；当前S5b声明范围已按最终报告闭合，后续新增领域仍需其代表恢复回归。

## 官方路径与版本维护

沿用固定官方快照d0538eacf763的ModHook生命周期、每模组数据目录和配置API。正常睡眠直接接官方`OnGoingSleepEarly`。官方没有读取当前交易控件、检测面板和远程迎送客的专门API，固定REV12适配器只读当前激活的UI，并调用已有原版入口。没有新增Harmony补丁、进程/网络能力或隐藏真值查询。游戏鉴定/账本使用官方每局ModData；宿主SQLite记录意图与回执，无法替代游戏正常保存。新游戏回调等待原版run/slot有效后再创建记忆，损坏/未知格式/绑定不符保留原数据并阻止覆盖。0.13.0支持下述命名测试副本显式分叉；任意跨run迁移仍不支持。

## 0.12.0 保存与重绑契约

`persistence.inspect {}`返回lineage、loaded_revision、revision_in_memory、loaded_receipts。写入ModData只是内存更新，disk_commit_verified始终false；loaded_receipts仅为本次原版载入的派发标记，不能证明业务完成或授权重放。

`items.identities {item_ids?: [...], track?: false}`读取自有物品原版uniqueId及unique_in_observed_inventory；省略item_ids读取全部。track=true须给1—256个确切自有物品，显式分配原版ID；普通读取不分配。相同数量与唯一ID才允许重绑，不按名称/外观匹配。

Python创建`Task(..., journal=journal, rebindable=True)`；重启后`Task.restore`→`reconcile()`→`rebind()`→另行`resume()`。副作用原request_id/session/operation/status必须存在于loaded_receipts；当前已派发步骤保持历史args，只重写verify中state引用，并必须有新鲜状态验证。receipt中的invoked/accepted仅表示调用。

步骤可选`fresh_state_version: True`，实际派发用任务同一次观察版本并先写pending；被拒绝或unknown不会自动重试。取消仍保留pending。恢复原计划不会重复成交、消耗或睡眠。

知识恢复保留真实工具证据并标记historical/current_measurement=false、invalidated，当前值必须复测。账本保留ledger_id、期初、交易及夜间差额；`shop.report.transactions_saved_history`与`transactions_this_session`分别返回载入历史和本投影新增交易。历史顾客/物品投影ID仅作审计，不是当前动作引用。

数据限262144字符、256派发标记；不支持自动分叉已有ModData的复制档。缺失保存标记、ID重复、数量变化或绑定不一致都拒绝恢复。AC33五类代表×三切点已补齐，消耗代表是制瓶耗电；不能推广为所有食品、药品或工具操作通过。

验收工具的可选 `probe_missing_receipt:true` 仅用于新建的独立证据目录：真实副作用后临时escrow同原request_id的回执文件，核对pending保留和resume拒绝，然后恢复原始字节。不是正常运行模式，不修改DLL。若工具进程在escrow期间中断，应先恢复确切原文件、核对同一request_id；不能再次运行interrupt。源位置出现不同字节回执时双方均保留，不覆盖。见矩阵报告的故障注入范围和恢复证据。

## 0.13.0 命名测试副本显式分叉

原版DuplicateSlot复制runID和全部ModData。当前载入数据结构有效、run相同但slot不同时，普通操作仍保护拒绝`copied_save_requires_explicit_fork`；`persistence.inspect.fork_candidate`给出source_slot/source_run_id/source_lineage/source_revision/source_sha256/target_slot/fork_token。令牌只属于当前加载；重新载入必须重新inspect。

显式调用参数恰好为以下六项，均取自新鲜候选，不能照抄已完成验收的令牌或重放请求：

```json
{
  "fork_token": "<当前候选令牌>",
  "source_slot": 284,
  "source_lineage": "<候选源lineage>",
  "source_revision": 58,
  "target_slot": 287,
  "confirm": true
}
```

`persistence.fork`仅开发工具开启、Ready、非原版DevMode、APIbridge-test命名副本允许；目标209/210/283/285硬拒绝。不在普通Task白名单。令牌、源/目标、原文变化、不同run、未知schema或损坏内容均不能绕过保护；写前独立恢复验证全部业务域，失败保留原文。

成功生成新lineage、schema2，完整保留鉴定/交易/账本历史，清空源receipts。fork_history追加源slot/run/lineage/revision/schema/receipt_count/原文SHA256和目标slot/run/lineage，最多16代，上限拒绝不截断。分叉后的新调用可产生副本自己的标记；它们不属于源授权。源任务rebind/resume拒绝，不能跨副本续跑；副本新任务仍遵守显式rebind后暂停、另resume。

key仍run_memory_v1；普通schema1不自动升级。0.12不支持schema2，降级保护拒绝。内存写入不证明原版保存，disk_commit_verified仍false；本批原版保存与冷载证据另见分叉报告。历史检测仍invalidated、current_measurement=false，不能当当前实测。

0.14.0在主菜单用`saves.inspect`读取`load_menu_open/dialog`，heartbeat含`load_dialog`。语言不一致时load返回awaiting_confirmation且未进入档，confirm必须带bool accept；每次只处理当前一条，后续若再出现提示仍awaiting_confirmation并另等选择。任务推进/创建/resume/rebind检查提示及顶层Ready，关闭提示不会自动续跑；完成load核对requested_slot/actual_slot/run_id/verified，错误slot为unknown。

0.13真实zh→en取消、0.14真实接受及恢复中文正常载入均通过。受控损坏新289副本在完整性预检查拒绝并恢复原字节，未进原版repair。连续Demo→语言由真实SaveAccess代码harness覆盖；Demo数字<100提醒和未来版本没有实机样本，不伪造、不把正式Rev12当Demo。

0.14真实DLL unknown验收只对一个新测试副本做一次可逆搬运；临时escrow原完成回执并发布完全相同原request以触发既有dispatch保护分支，非正常Bridge策略。生成unknown及原完成回执两份原字节保留，原成功文件恢复后reconcile，原版保存冷载/成功marker/新鲜后态均证明才显式rebind与resume验证；全程没有第二次业务派发。正常unknown继续保持pending/needs_review，不能据此自动改回执或授权重投。
