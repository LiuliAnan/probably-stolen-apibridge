# APIbridge 0.11.0 调用约定

调用：`Bridge().call(operation, args)`。普通查询由游戏数据和原版可见内容生成，不调用视觉模型。返回外层 `request_id/session_id/operation/status/data`；`data` 可能带来源、版本、实际验证与进一步限制。

交易、开闭店报告、购买前放大镜与对应测试准备见[交易及放大镜接口](TRADING-API.zh-CN.md)，包含 `trade.inspect/stage/select/buy/sell/wholesale`、`shop.control/report` 和 `inspection.read/close` 的参数与限制。

0.5.0的`bridge.stop/resume`、`business.inspect`、`knowledge.read`、普通外观词条和会话任务HTTP接口见[会话任务、经营观察与检测历史](TASKS-KNOWLEDGE-API.zh-CN.md)。检测历史始终标明历史来源，当前水质仍须实际使用工具。任务不跨宿主重启或存档恢复。

0.6.0新增`network.inspect/phone/dial/tab/select/purchase/close`，参数和一次性报价约束见[人脉与解锁API](NETWORK-API.zh-CN.md)。`state.network`包含当前人脉页、电话和实际持有的许可权益；`shop.ledger`新增人脉现金支出。开发准备和测试检查点独立于普通任务。

0.7.0新增`afterhours.*`夜间三地点：合法出门/确认/选包/地图/出行与返回、配给站一次性报价和票券采购、垃圾场搜索与实际结果。博士复用`trade/shop/items`，物品装包/口袋/地面和返店入库继续复用存储接口。参数及原版带回规则见[夜间API](AFTERHOURS-API.zh-CN.md)；开发票券样本仅命名测试档。

0.8.0工具、激活/确认、标签和量具接口见[工具与物品API](TOOLS-API.zh-CN.md)。工具必须实际使用，按确切实例绑定；改造体扫描必须传当前已到店的customer_id；历史试纸不能用于实时自动匹配标签。

0.9.0新增`machines.catalog/power.inspect/developer.production.prepare`并扩展`machines.inspect`。九类设备与原版槽位、供电、当前配方条件、控件和进度来源见[能源与基础生产API](PRODUCTION-API.zh-CN.md)。开发样本不进入普通任务；生产仍由原版按钮/持续处理/正常夜间周期执行。

0.10.0新增`hoppers.inspect/open/configure/link/run/close`、`vending.inspect/open/collect`及独立`developer.automation.prepare`。参数见[自动转运与售卖API](AUTOMATION-API.zh-CN.md)。扩展机器目录为十一类；目录不等于全部设备变体、配方或升级通过。机内销售余额和已取款分开，普通任务允许hoppers/vending，开发准备独立隔离。

0.11.0 新增 machines.controls/control、chemistry.recipes/select_recipe、植物分析仪 tools.read/close(kind=plant) 与 trade.order_deliver；修复机器 radio/tabs 可达性、嵌套槽位及控制台数字序列化。目录扩至 24 类，代表范围见 [S4c–S4f 报告](S4CF-VALIDATION-20261113.zh-CN.md)，参数见 [领域 API](S4C-API.zh-CN.md)。

## 查询与正常动作

| operation | args | 返回/条件 |
|---|---|---|
| capabilities.list | 无 | 当前已实现操作、资源、复用模块及未实现项 |
| state.query | resource，可选 offset=0、limit=128（1..2048） | 当前就绪游戏的数据；数组分页，complete 表示是否完整覆盖该数组 |
| items.detail | item_id，可选 item_token | 当前暴露物品的普通原版提示、物品行、来源与有效性；过期 token 拒绝 |
| items.targets | item_id、target_item_id，可选对应 item_token/target_item_token | 查询原版物品及行为管理器是否允许这次工具使用 |
| items.use | 同上 | 按原版顺序执行工具/倒液；返回前后提示、数量和可用扫描结果；invoked 需按领域复核 |
| items.move | item_id、container_id，可选 item_token、container_token、count、pose | 原版选槽搬运；核对相关实例及两端数量；同库存整理需要 pose |
| items.move.preview | 同 items.move | 执行前原版选槽预检；要求相关窗口暴露，不产生搬运；正式移动会再次检查 |
| storage.layout | 可选 container_id、container_token | 实时自有库存、格子/单槽、每件实际占格及同源文本XY图；关闭窗口和遮挡均可读取 |
| storage.accepts | item_id、container_id，可选 count、pose | 不开窗口查询具体物品的原版标签/类型、容量与落位准入；只表示当前快照，操作前重新验证 |
| storage.open | item_id，可选 item_token、open=true | 原版打开/关闭容器；打开目标必须当前可操作，关闭后库存读取继续有效 |
| showcase.inspect | 无 | 实时展示柜商品、空柜状态、当前实际显示的顾客信息及原版吸客模型 |
| showcase.move | item_id、action=stock/replenish/withdraw，可选 count、pose、token、撤回 container_id | 上架、补货、撤回，复用原版移动与数量核验；操作时打开相关窗口 |
| shop.ledger.start / shop.ledger | 无 | 本会话账本起点/当前核对；接口实际成交、官方正常睡眠周期现金变化和未解释差额 |
| machines.catalog | 无 | 24 类设备和原版驱动方式；不等同全部配方通过 |
| machines.inspect | item_id，可选 item_token | 自有机器持续库存及原版槽位、普通提示、当前供电/配方条件；可见控件及状态，不自动打开窗口 |
| power.inspect | item_id，可选 item_token | 普通显示电量、转换器开关/费率/当前服务条件；阵列原版邻接 |
| water.inspect | item_id，可选 item_token | 已实际对该物品使用水质扫描仪且面板仍打开时，刷新并读取原版检测内容 |
| water.close | 无 | 原版关闭扫描面板，同时清除当前扫描绑定 |
| action.execute | action_id、expected_state_version，可选字符串 value | 从当前 actions 中选择；执行前重验；有领域校验则等待结果，其余返回 invoked |

资源：`all / items / containers / stored_items / stored_containers / inventory / windows / texts / actions / finance / run / shop / last_inspection / displayed_evidence`。

物品信息包括本会话稳定实例编号、显示名、数量、格形/位置/朝向、容器/窗口归属、观察 token。`items.detail` 补充普通提示中已有的分类、描述、显示估值和操作说明。显示估值来自普通提示，不等于读取隐藏真实价值。兼容资源 `items/containers` 保留当前暴露操作投影；持续感知使用 `stored_items/stored_containers` 和 `storage.layout`，沿原版自有存储结构读取全部实际库存，包括关闭或遮挡的箱子、机器容器和未选中页。`action_exposed` 表示是否进入当前操作投影；关闭容器的读取身份不代表可以直接搬运。

`storage.layout` 坐标原点为左上，x向右、y向下；物品先局部X镜像，再原版0..3旋转，最后平移。`occupied_cells` 通过原版 `ForwardTransform` 计算，透明格不占用；`cells` 为 empty/occupied/blocked，只有实际读取不完整才可 unknown，窗口关闭/遮挡本身不导致 unknown。`xy_text` 与结构化数据同源，以空格分列；`.`空、`#`禁用、legend符号对应独立实例。单槽以独立 container_id 表达，owner_item_ids 指向所属箱子/机器。没有箱中套箱操作；材料夹、机器区和其他专用容器遵循各自原版准入。`storage.accepts` 读取原版判断结果，不导出物品内部全标签，也不为不匹配物品修改规则。

财务包括现金、租金及倒计时、贷款及计数、产权、按揭；进度包括槽位、天数、难度、开局、无尽模式、记录版本/保存时间；店铺包括电力、垃圾和未保险计数。时间字段为空时不推断已保存。文字属于当前已显示内容，不能把未分类文字当作已验证承诺或检测词条。

对象编号与 token 按当前会话/观察代次有效，重新载档、Dev Mode 切换或对象内容变化后应重新查询。正常观察排除开发窗口。原版 Dev Mode 会暴露隐藏答案，因此开启时 state.query 返回 unavailable，items.detail/action.execute 拒绝；关闭后重新建立观察身份。

`pose` 为 `{x,y,orientation:0..3,flipped:bool}`，x/y 对应原版最终格形 minX/minY；orientation 默认0、flipped默认false。无 pose 时由原版寻找合法落位；有 pose 时调用原版格形与选槽验证，非法落位在执行前拒绝。成功回执含本次相关实例的数量账本、verified、result_item_id 与 result_occupied_cells。native_mask 是旋转前局部掩码，旋转后占格使用 occupied_cells，不能直接将局部掩码平移。分堆与合并仅对原版确实支持的物品生效；F9 的 Stack x10 一般是生成十件物品，不保证合并。

展示柜的原版用途为按陈列类型吸引自然顾客，顾客在柜台报价与成交，没有独立货架售价或自动扣货售卖。当天营业开始后补入的商品按原版提示次日才参与吸客；接口调用者需处理这条明确提示后继续。

`shop.ledger` 记录本会话经接口核验的成交，以及官方 OnGoingSleep Early/Late 包围的正常睡眠周期现金差额 `nightly_cycle_delta`。OnHandlingNightlyServices Early/Late 的差额为其中的服务子区间 `nightly_services_delta`，不能重复相加；电费在服务 Early 前已扣除，因此不能只用服务子区间核算。`nightly_other_delta` 表示周期总额减服务子区间，具体费用分类以当前原版夜间报告为准。期望现金为期初现金＋接口售出收入－接口采购成本－人脉现金支出＋正常睡眠周期变化＋已核验售卖机取款；机内未取余额单列为`vending_uncollected`，不计入钱包。周期外手动成交、开发加钱或其他无法归因变化进入 unexplained_cash_delta，非零或周期尚未结束时不得声称现金对平。每笔成交保留当时顾客界面的吸引来源原文。账本尚未持久化，读档重建观察会重置。

打开机器使用当前 actions 中的 item_open；可见且可达的机器控件提供 machine_button、machine_tab_N。按钮通过 MachineryButton.Hover/Press/Select，页签通过 MachineryTabs.Select；不发送鼠标或键盘输入。不开放需要长按的机器按钮。机器槽位保留原版role，如input/output/chip、充能器batteries、冰箱chill/freeze；module兼容为modules，净水器container兼容为water_container，并同时返回native_role。夜间机器按正常开店、关店、bedroll、结算按钮推进；净水器装水与供电后夜间自动生产，无单独启动按钮。机器提示中的产量、质量和耗能是玩家可见文字，未另造统一生产字段。

水质结果含 tool_item_id、item_id、scan_sequence、read_at_ms、tested、labelled、components_text、components；每项成分返回 name/amount_display/percent_display，精度限于原版面板。关闭面板或查询另一水样返回 available:false；不会凭配方授予检测知识。改变成分后应重新使用扫描仪，或在同一有效扫描面板中读取实时刷新。暂未持久化跨档检测知识；试纸、化学光谱仪、X光及基因扫描另见0.8.0工具API。

## 存档

以下操作要求处于主菜单。

| operation | args | 作用 |
|---|---|---|
| saves.list | 无 | 实际槽位、名称、现金、天数、版本、语言和开局 |
| saves.open / saves.close | 无 | 原版载档列表开关 |
| saves.load | slot_id | 选择原版槽位，保留原版完整性/版本/语言提示；核对最终槽位 |
| saves.confirm | accept: bool | 处理前一次载档产生的原版提示；同版本同语言加载通常无需此步 |
| saves.duplicate | slot_id、name（1..48字符） | 原版复制并核对名称；要求开发功能启用 |
| saves.new_test | name（以 APIbridge-test 开头，最多48字符） | 要求开发功能；原版新游戏各屏继续按钮→勾选跳过开场→开始→核对新槽位并命名 |

载入等待使用真实时间，最长 60 秒。返回 awaiting_confirmation 时先查看 dialog；接受后调用 saves.confirm，不能直接重发 saves.load。

每次新建验收游戏均使用 saves.new_test 的“跳过开场”，避免导师及打字机教程。该入口使用原版默认开局/难度选择；首次跳过开场警告属于本次明确操作，由原版确认回调接受。不对已有游戏强改剧情或全局自动关闭对话。

## 开发功能

要求 APIbridge 开发配置开启，并且原版 DevTools.IsEnabled。游戏里的 F8/F9 可以照常使用。

| operation | args | 作用 |
|---|---|---|
| developer.console.catalog | 无 | 当前支持的 28 个 F8 命令名 |
| developer.console.execute | command、可选 arguments: string[] | 调用原版 QuantumConsoleProcessor，返回原版 value/logs |
| developer.f9.open / developer.f9.catalog | 无 | 打开原版 F9，枚举当前 main/modding 按钮 |
| developer.f9.execute | name、可选 panel=main/modding | 按清单中唯一精确名称调用原版按钮 |
| developer.ui | 无 | 本次跟踪到的开发子窗口、文字和控件 |
| developer.ui.action | window_id、control_id，可选 value | 按当前控件 ID 调用按钮/输入/开关/下拉/原版左键点击回调 |
| developer.close_windows | 无 | 关闭本桥接跟踪的开发窗口 |
| application.quit | 无 | 请求正常退出；返回 accepted 后需核对进程退出 |
| developer.water.prepare | item_id，可选 item_token | 仅当前 APIbridge-test 命名存档；往自有空容器加入1000mL固定污染水测试配方，不授予检测信息 |

F8 的 `arguments` 最多 8 项，内容限制为字母、数字、空格及 `_./:+-`，每项最多 160 字。用 `man` 查原版签名。`mod-scan` 仅扫描 `apibridge`，`loot-roll` 数量限制 1..1000。不提供任意方法反射调用，异步原版返回尚不支持。原版返回错误文字仍可能是 returned，调用者必须检查内容。

F9 使用原版 onClick 和 IPointerClickHandler，未重写调试业务。加 500/10000/清零信用点有实际现金核对，其余默认 invoked。生成器流程：执行 Open Debug Spawner → developer.ui 找输入框 → ui.action 筛选 → 重新 ui 取目标 pointer_click → ui.action → 关闭开发窗口后查 items 核对新增实例。控件 ID 会随重建改变。

## 加速

| operation | args | 作用 |
|---|---|---|
| speed.get | 无 | Speed Up 配置和实际 Time.timeScale |
| speed.set | 可选 global(.5..10)、dialogue(1..32)、queue(1..32)、arrive/leave(1..8)、instant_text(bool)、enabled(bool) | 修改已安装 `nicokobo.speed-up` 的原版 ModConfig 条目；默认 enabled=true |
| speed.measure | seconds，1..15，默认3 | 比较 Unity 缩放时钟与真实时间，仅就绪游戏可调用 |
| speed.restore | 无 | 恢复本次第一次修改前的全部相关配置 |

支持的是已安装 Speed Up 1.0.7 的配置。全局上限是 10，dialogue 的 32 不代表全局 32 倍。菜单保持原速。独立使用 unscaled time 的子系统可能不会随全局倍率改变。

## 请求、状态与恢复

ModData/apibridge 下：state.json 为心跳；req-<32hex>.json 为请求；dispatch-<id>.json 为执行意图；res-<id>.json 为回执。Python 使用官方数据目录中的这些文件，发布请求时原子创建且不覆盖同 ID 的竞争请求。

默认等待 65 秒，提交前要求心跳在 5 秒内。请求绑定游戏会话并有到期时间；过期会话/请求拒绝。超时只表示客户端未拿到结果，不能断言操作失败。用相同 ID 查结果；相同 ID 携带不同参数会冲突。已写 dispatch 且没有 receipt 时不重新执行。请求和回执当前需开发者在游戏关闭后自行归档，尚无自动清理策略。

状态：completed（本操作定义的同步结果/校验完成）、returned（原版命令返回）、invoked（回调已调用但业务未证实）、accepted（请求已安排）、awaiting_confirmation（载档提示待处理）、rejected（调用前条件不符）、outcome_unknown（调用后异常/验证超时/旧 dispatch 无回执）。不要把 returned/invoked/accepted 等同于游戏业务已完成。

F11 停止新动作、停止当前等待并恢复加速；停止时仅接受 state.query/capabilities.list。F10 恢复。旧动作结束后不会自动续跑。

水质扫描和放大镜已绑定本次工具及目标，关闭、换目标或换档后不复用旧结果。全类型鉴定、特殊交易、全机器生产和通用持久队列尚未完整验收，按各领域报告限定声明范围。
