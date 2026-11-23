# 工具鉴定与物品操作 API（0.8.0 基础；0.11.0 植物扩展）

目标版本 VERSION100-REV12 / 0.46D。所有游戏业务通过主线程执行原版回调，不调用视觉模型。当前实机覆盖与未测范围见 [S3b验收报告](../validation/S3B-VALIDATION-20261108.zh-CN.md)。

0.11.0 在 REV13 实测植物分析仪的种子/生长目标，果实目标拒绝；见 [S4c–S4f 报告](../validation/S4CF-VALIDATION-20261113.zh-CN.md)。

## 工具结果

先从 `stored_items` 取得确切实例，打开操作所需的库存；关闭或遮挡库存仍可查询自有内容，操作需要当前暴露且可达。用 `items.targets {item_id:工具,target_item_id:目标}` 预检，再 `items.use`。只有实际使用成功并绑定当前原版面板，才能得到读数。

| 操作 | 参数 | 返回与约束 |
|---|---|---|
| tools.catalog | 无 | 本版显式工具路由清单；不代表全游戏工具通过 |
| tools.read | tool_item_id、item_id | 植物分析仪、水质试纸、化学光谱仪、X光当前绑定结果；未使用、已关闭、换目标或已失效返回 available:false |
| tools.close | kind=plant/water_strip/chemical/xray | 关闭本接口绑定的原版面板 |
| tools.match_label | tool_item_id、item_id | 对当前真实水质扫描仪或化学光谱仪测量按原版按钮匹配标签；需要自有样本、当前面板和可用按钮 |
| tools.genetics | tool_item_id、item_id | 自有基因扫描仪原版开启后，取得支持种子的原版基因词条 terms_text；关闭时无结果 |
| items.toggle | item_id，可选 item_token | 执行原版开关，返回库存普通提示变化 |
| items.activate | item_id，可选 item_token；改造体扫描另需 customer_id | 执行原版激活；改造体扫描必须绑定已到店当前顾客，按原版扣电与防重复；结果由扫描仪普通提示呈现 |

试纸只返回原版 tested/labelled/purity_display，是一次性试纸保存的读数；不凭此展开杂质成分，也不允许以历史试纸执行实时自动匹配。要读各杂质含量，实际使用 `aquascan` 的 `water.inspect` 或化学光谱仪。化学光谱仪返回原版成分、总体积与效果文字，精度限于原版显示。X光只提供原版黑色轮廓的占格和通用名称 Scanned Item，不提供锁箱内部真实名称、编号或标签。

`knowledge.read` 保存确切实例的历史证据，关闭面板仍可读；`historical:true/current_measurement:false`。混液、加工、数量/普通提示变化或夜间处理使旧记录待复测；另一个同名物品不继承结果。历史仅当前游戏投影会话有效，重新载档须重新检测。标签与测量分开，手写标签不构成鉴定证据。

## 物品操作

| 操作 | 参数 | 行为 |
|---|---|---|
| items.confirmation | 无 | 拆包等激活后等本地化稳定，返回 confirmation_id、源 item_id、原文与按钮 |
| items.confirm | confirmation_id、accept:bool | 执行原版确认或取消；单次ID绑定源物品与确切回调，被替换或重复则拒绝 |
| labels.inspect | item_id | 实际标签机已用在目标后，读取当前类别、选项和 quote_id；蓝色标签机返回自定义名称 |
| labels.set | item_id、quote_id；普通标签用 category、index，蓝色用 text | 原版回调；quote单次，文字遵守输入长度与格式约束；不会替用户查询真实答案 |
| labels.close | 无 | 关闭对应标签面板并退出打字状态 |
| liquid.transfer | item_id、target_item_id，可选 amount_ml | 至少一端是原版量具，两端自有，目标不装过滤器；按原版完整转移，核对两端量并返回 transferred_ml/verified |

液体转移的原版操作没有任意毫升输入：空滴管从目标吸液，非空滴管/普通倾倒按自身容量与剩余空间决定整次转移。`amount_ml` 是本次完整转移的核对条件，不能强行设定任意剂量；不相符在执行前拒绝。已验证5mL滴管和25mL量筒。成分变化后重新使用真实扫描工具核对，不通过转移接口提供未检测成分。

## 水龙头与排水口（0.17.5）

| 操作 | 原版效果 |
|---|---|
| `water.fill` | 用水龙头把容器补满，容器可以已装部分液体。需在人脉系统解锁原版供水；游戏决定水源、水质及容器自身过滤行为。已满时拒绝。 |
| `water.drain` | 用排水口清空容器内的全部液体；液体不可回收，容器保留。已空时拒绝。 |

两者只接受 `item_id`、`item_token` 和 `expected_state_version`。从同一次新的完整 `state.query` 的 `items` 结果取 `item_id`、`observation.token` 及回执中的 `state_version`；水龙头或排水口也须在当前界面可达，不需要传设施的 ID。只支持原版允许施用的单个自有容器（不是堆叠）、普通游戏模式；不接受 `amount_ml`，也不会自动开窗、解锁或购买供水。满／空判断在执行当下用原版规则。接到的水不等于净水，水质需另外实际检测。

```python
from host.client import Bridge

b = Bridge()
r = b.call('state.query', {'resource': 'items', 'limit': 2048})
assert r['status'] == 'completed' and r['data']['available']
q = r['data']
# selected_item_id 是要用的容器实例 item_id，而不是储物格 ID。
row = next(x for x in q['data'] if x['item_id'] == selected_item_id)
receipt = b.call('water.fill', {
    'item_id': row['item_id'],
    'item_token': row['observation']['token'],
    'expected_state_version': q['state_version'],
})
```

确认要排空时，重新查快照并用同样的参数调用 `water.drain`。`completed` 且 `verified:true` 才表示同一容器已接满或排空。量具回执额外含 `before_ml`、`after_ml`、`transferred_ml`；普通水瓶可用 `items.detail` 查看原版显示的容量文字。回执不提供成分或纯度。若收到 `stale_state` 或 `stale_item_token`，重新观察后决定是否操作；超时或 `outcome_unknown` 只核查原 `request_id` 和容器状态，不换 ID 重做。详见[实机验收](../validation/PLUMBING-VALIDATION-20261120.zh-CN.md)。

## 其他物品操作与安全边界

维修、扩容、开锁、提取模组继续使用 `items.use`，由真实工具/材料与原版目标规则控制。`inventory_delta` 含自有普通库存的 created/removed/changed，用于核对耗材和结果；`invoked` 仅代表已调用，须按结果完成验收。机器模组装卸使用 `storage.open`、`machines.inspect` 的 modules 容器和 `items.move`，维持槽位准入。锁箱内物品只有原版解锁后才能获得完整信息。

所有消费、随机加工、支付或确认遇到超时/`outcome_unknown` 均先查询原 request_id，禁止换ID重复执行。普通会话任务允许 tools/labels/liquid/water，开发准备不在任务白名单。`bridge.stop`和游戏DevMode开启时正常接口停止。

## 开发验收与固定场景

`developer.tools.prepare` 只允许命名 APIbridge-test 存档及已启用开发测试环境：

- `scenario=damaged_cage,item_id`：固定笼健康40，准备维修测试。
- `scenario=stuck_module,item_id`：原版卡住模组，准备提取器耗材测试。
- `scenario=crate_sample`：原版工程补给箱工厂，交付自有库存。
- `scenario=water_offer`：当前真实卖家已到店后，在柜台生成非自有污染水测试样本。

开发样本不授予正常鉴定知识。新测试从主菜单运行 `python -m tools.tool_acceptance --output .local/new-tools-run`，完成checkpoint退出后重新启动，执行同目录 `--phase reload`。中途失败先查已有回执，不能重跑已消费的阶段。
