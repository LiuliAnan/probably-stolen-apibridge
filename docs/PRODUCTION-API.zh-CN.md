# 生产设备观察 API（0.11.0 / REV13）

S4a/S4b 历史范围保留；S4c–S4f 实机范围见 [0.11.0 报告](S4CF-VALIDATION-20261113.zh-CN.md)。游戏业务仍调用原版移动、工具、按钮和正常睡眠周期，不调用机器的内部生产周期。

| operation | args | 行为 |
|---|---|---|
| machines.catalog | 无 | 本批设备目录和驱动方式；目录不是所有配方的通过声明 |
| machines.inspect | item_id，可选 item_token | 普通提示、原版面板角色、已知库存成员、整次供电检查、当前可见控件和状态 |
| power.inspect | item_id，可选 item_token | 电池普通提示中实际显示的 kJ 数值；转换器开关、费率及当前供电服务条件；能量阵列原版邻接关系 |
| developer.production.prepare | item_id，scenario 默认为 battery_energy、energy_kj=0..100 | 仅命名 APIbridge-test 测试档；普通电池电量样本准备，不算充电生产 |
| developer.production.prepare | item_id，scenario=block_output/release_output | 仅命名测试档的熔炉/3D打印机、当前已打开暴露输出；临时放入明确开发便签阻挡物，或移除本会话创建的阻挡物；恢复原版准入回调。不得将开发便签当成生产产物 |

`machines.inspect` 的 `containers` 同时有稳定 `container_id`、`panel_index`、`native_role`、兼容 `role`、`members`、`content_complete` 和 `action_exposed`。原版 `module` 保留兼容名 `modules`，净水器的 `container` 保留 `water_container`；其他角色直接使用原版角色，避免把冰箱冷藏区、充能器电池区误判为模组槽。持续感知自有库存不要求打开机器；搬运仍要求相关库存打开和原版可达。

0.11.0 目录扩至 24 类，包含水培、酒、化学、养殖和 DNA；提供当前原版按钮、radio、slider、range、tabs 及化学配方选择。准确参数见 [S4c–S4f API](S4C-API.zh-CN.md)。目录不代表所有物种、配方或升级均已验收。

`condition_checks` 是当前库存、供电和原版配方判断的快照。`checks_complete:false` 表示没有统一的“必定成功”预测；不能据此推断全部故障原因、未来随机结果或未显示的内部质量。打印芯片的机器要求与材料检查来自原版公开谓词。缺少进度显示的机器不额外捏造进度百分比。

`power_source` 只把普通提示中已有 `(当前/最大kJ)` 解析为数值；没有显示则为 null。转换器通过原版普通提示及当前服务条件返回开关/费率/停电，不导出全部标签。店铺供电 `store_power_on` 与电池是否足够整次加工分别返回。

`controls` 只列机器窗口中当前可见原版按钮，含文字、禁用状态、是否需要长按及是否可操作。取 `action_id` 后重新查询 `state.query`，使用其中当前 `state_version` 调用 `action.execute`。控件执行前再次验证；需要长按的按钮尚未开放。`invoked` 只说明回调已调用，必须核对钱、物、电量、读数或原版进度，不能自动重试。

正常操作复用 `items.move`、`items.move.preview`、`storage.accepts`、`storage.open`、`items.use` 和 `items.toggle`。转换器开关走物品原版切换。夜间设备按开店→正常关店确认→睡袋→原版服务设置→结束营业→报告推进。店铺供电在原版闭店服务中设置；不能直接写 `isPowerOn` 冒充服务切换。

能量阵列的 `adjacent_items` 来自 `FindAdjacentType<GameItem>`，仅返回已知实例。判断以原版库存图为准，屏幕上看起来相邻、不同容器中的相同XY坐标都不能充当连接证据。

过夜测试在原版结算面板启用保险，核对已选状态及服务费用可支付后结束营业；保存该次服务设置和次日夜间报告。免盗保护期结束后不能继续依赖保护期。失窃按报告和实际库存单列，不能计作机器耗料。输出开发便签的形状可能留下小型产物能放入的间隙，应按实际产物落位核对满输出；便签数量不能单独证明所有形状的输出都满。

请求超时或结果未知时查询原 request_id，核对库存/电量/天数后再决定后续步骤，不更换 ID 重投消费操作。开发准备不进入普通宿主任务；machines/power 查询允许进入会话任务，任务仍须提供可观察验证条件。
