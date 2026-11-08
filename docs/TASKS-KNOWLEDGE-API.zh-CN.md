# 0.5.0：会话任务、经营观察与检测历史

本段对应S5a、S6a、S3a的首批实现。游戏内仍走主线程与原版回调；宿主不调用模型。实际验收范围和最终哈希见STATUS。跨进程/跨存档任务与知识恢复属于S5b。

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
- 换档、切场景或进入/退出原版Dev Mode会重建投影；当前记录不跨该边界复用。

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

- `POST /tasks`：`{"name":"任务名","steps":[...]}`创建并后台执行。
- `GET /tasks/<task_id>`：查询进度。
- `POST /tasks/<task_id>`：`{"action":"stop"}`、`resume`或`cancel`。
- 同时只允许一个未结束任务；运行期间`POST /call`仅允许普通状态查询、能力查询与停止/恢复，其他操作先停任务。
- 任务和历史保存在当前宿主/投影内存中；重新启动宿主没有自动恢复承诺。HTTP退出或崩溃后的持久恢复在S5b验收。

## 官方路径与版本维护

沿用固定官方快照d0538eacf763的ModHook生命周期、每模组数据目录和配置API。正常睡眠直接接官方`OnGoingSleepEarly`。官方没有读取当前交易控件、检测面板和远程迎送客的专门API，固定REV12适配器只读当前激活的UI，并调用已有原版入口。没有新增Harmony补丁、进程/网络能力或隐藏真值查询。当前记忆不写ModData，避免把内存记录误报为已保存；跨档设计留S5b。
