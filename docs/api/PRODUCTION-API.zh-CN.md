# 生产设备观察 API（0.12.0 / REV13）

0.16.0白天转换器费用通过固定纯观察回调核实并归入`shop.ledger.daytime_converter_cost`，夜间仍归正常sleep周期，避免双算。实机制瓶扣6、off/缺电源不扣费；旧286未分类6不回填。当前证据归属和其他收支字段见[报告](../validation/S6-DE-VALIDATION-20261117.zh-CN.md)。

S4a/S4b 历史范围保留；S4c–S4f 实机范围见 [0.11.0 报告](../validation/S4CF-VALIDATION-20261113.zh-CN.md)。游戏业务仍调用原版移动、工具、按钮和正常睡眠周期，不调用机器的内部生产周期。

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

## 2026-11-15 REV13补验收注意事项

S4a-01/02/05的升级、费率、制瓶容量、输出满/恢复及双机集水、模块整数耗电见[补验收报告](../validation/S4A-FOLLOWUP-VALIDATION-20261115.zh-CN.md)。商用升级后阵列普通提示仍保留基础+2，实际夜间+4，不能只按提示推算；单效率+16%仍耗6kJ，双效率+32%才实际耗5。POWER_HIJACK购买后原版可能移除夜间POWER_SERVICE服务行，应核对实际可见服务和保险，不能固定要求该行存在。

房东对话可通过state.query当前texts/actions读取，再以action.execute选择本次原版按钮；第35天已支付240租金。购买店铺选项只观察、未执行，不据此声明S6e完成。

Speed Up设置是当前运行时状态；冷启动会恢复已有配置。本轮发现实际timeScale=1并不证明对话/到离店设置为1，必须在每次载入前用speed.set明确设置global/dialogue/queue/arrive/leave全部1、instant_text=false，并检查speed.get全部字段。


## 2026-11-15配方、冰箱及控件后续实测

S4a-03/04/07范围见[批量报告](../validation/S4-NEXT-BATCH-VALIDATION-20261115.zh-CN.md)。同一小水瓶经冷藏/冷冻，再转到关闭的加热板，用machines.inspect.displayed_status原版仪表读到25/4/−15°C；99°C是目标。没有导出内部温度，不能将转移后读数冒充冰箱精确设定点。普通冰箱夜间冷特征与连续液体降温条件不同，1kJ只证明不足本次整晚2kJ，不能称全部制冷已停。

冰箱扩容/效率各7次，实际耗电2→16→2kJ，第8次原版拒绝并保留材料；冷藏5×9、冷冻3×9。23机器面板/17控件（13按钮）无requires_hold，当前程序集SetRequiresHold调用为0；没有新增长按实现，未来版本重新盘点。POWER_HIJACK使本档真实停电豁免，S4a-06留待无豁免场景。

宿主ProductionRun.configure_night_services按当前行先检查保险等全部条件，再切换并重读；免费供电缺POWER_SERVICE仅在power=True且实际store_power_on=true时容许。cleaning=True选择JANITORIAL_SERVICE。调用方仍核对费用并自行提交正常睡眠。8项针对测试及50项全套通过；没有DLL变更，S4a-08仍未完成。

财务查询finance可读原版租金、期限、产权/抵押及历史贷款字段。第42天通过当前原版按钮支付251，财务263为下期金额；即时期限仍0，跨日后第44天剩5天，不能据0重复支付。付款按钮若被原版可移动面板遮挡，先用当前windows/actions的panel_move移开遮挡，重新读到明确标注的按钮，再用新鲜state_version执行。历史贷款记录不作为当前应还报价，购买店铺和新增贷款未测试。

报纸在MiscItemDirectory.Newspaper.onCycleEndSlotItemFunc原版销毁；即使先搬入主库存也会每日失效，数量对账需单列，不能算机器耗料或失窃。

## 2026-11-16 最终构建回归

S4a-06/08已按[最终报告](../archive/S4-BLACKOUT-REGRESSION-20261116.zh-CN.md)完成。power.inspect新增blackout_event_active、blackout_affects_player；转换器blackout来自原版IsBlackedOut。store_power_on为原版服务旗标，真实事件期间仍可能true，不能单独当有效市电。按钮未变灰或invoked不证明有产物。

开发入口`developer.power.blackout {action:"start"}`仅命名测试档、无已有事件/豁免，硬拒绝283；激活原版StationWideBlackout（两日），无直接flag覆写，恢复走正常事件到期/电力服务。普通任务禁止该开发入口。

最终249B52D2… DLL实测停电电池制瓶100→96、夜间打印100→92/6瓶；转换器停电无产物且不耗原料，恢复后即时6信用点/1瓶、夜间6瓶；充能器两停电夜98不变，恢复夜→100。净水90.00→99.01%，注入新打印瓶后实扫99.01%；集水首晚850mL、耗6kJ。历史冰箱/熔炉/解序器/全部升级未在最终DLL全量重跑。
