# APIbridge 0.17.4 调用约定

0.17.4 优化完整快照内部的 UI 对象发现，接口参数、动作版本、执行前复验及轻查询契约不变。见[性能 P2 验收](PERFORMANCE-P2-VALIDATION-20261120.zh-CN.md)。

### 轻量只读状态查询

`state.query` 仍默认刷新完整投影。只需要财务、当前局或店铺字段时，显式传 `{"resource":"finance","capture":"light"}`（也支持 `run`、`shop`）。Python 可用 `Bridge().query_light("finance")`，返回原有请求回执结构。`Bridge.heartbeat()` 只读取已有心跳，不续完整观测租约；其中缓存的 `state` 不能代替 `Bridge.state()` 获取已唤醒的投影。

- 轻查询在主线程读取当前原版数据，`data.data` 的字段与对应传统查询一致。`data.capture=light`、`data.sampled_at_ms`、`data.slot_id/run_id` 标明采样范围和身份。`data.state_version=null` 且 `data.usable_action_version=false`，不能用于派发动作；需要动作时仍取完整查询/动作列表并按原合同核验。
- 心跳的 `light_state_query=true` 表示支持；`capabilities.list` 另列 `light_state_resources`。新客户端对旧模组显式请求快路时会在提交前报不支持；可由调用方显式改用传统查询。未就绪或原版开发模式返回不可用；其他资源不支持快路，也不会暗中发起全量扫描。
- 快路不续租、不会覆盖动作缓存或写入存档数据，也不会重置现有观察者的采集周期；仍使用原请求 ID、持久派发意图与回执。`performance.inspect/reset` 自身也不唤醒完整观察。默认 `Bridge.state()`、普通旧查询、完整任务与动作派发语义未变。


0.17.2 的 `shop.ledger` 新增 `rent_cost`（普通周租已核验实付额，支出以正数返回）。本期租金和欠租合并支付时，按原版实扣总额记一笔 `rent_payment`。该字段与 `mortgage_cost` 分开，不回填旧记录，不新增付款 API。详见[周租专项验收](RENT-LEDGER-VALIDATION-20261120.zh-CN.md)。

0.17.1 支持原版检查报告及例行盘查罚款记账。0.17.0 增加游戏电脑的原版市场委托查询、单次报价、交付及取消，并把经核验的市场收入计入账本。详见[市场委托接口](api/S6-SPECIAL-API.zh-CN.md#市场委托)和[本轮报告](validation/S6-REMAINING-VALIDATION-20261119.zh-CN.md)。

0.16.0新增受限`shop.recover_open_ui`、`trade.appraisal.inspect/quote/submit/cancel`、`trade.barter.inspect/quote/select/submit/cancel`、`documents.inspect/control`及当前义务/可见玩家状态与费用账本。参数和前置见[特殊业务API](api/S6-SPECIAL-API.zh-CN.md)，准确实机范围与各候选归属见[验收报告](validation/S6-DE-VALIDATION-20261117.zh-CN.md)。不包含S7综合测试或剩余性能优化。

0.15.1性能修复：无人查询时只更新心跳，不反复采集界面和库存。更新后的Bridge.state自动维持3秒观察租约并在闲置后等待新鲜观察；state.query仍显式刷新。直接读取state.json须区分observed_at_ms（心跳）和projection_observed_at_ms（投影），检查projection_live。bridge_enabled=false停止请求与采集，bridge.stop/F11停止后台采集，显式允许的查询仍可刷新。

inventory.admission现在为空且admission_complete=false，admission_mode指向storage.accepts/items.move.preview；通过指定item_id/container_id按需查询。通用item_to_*动作附admission_checked=false，表示候选，执行时按原版规则重新验证。默认legacy_request_scan=false；新客户端持续提示原request_id而不重派发。旧无提示客户端恢复可显式开启旧扫描。详见[性能报告](validation/PERFORMANCE-FIX-20261117.zh-CN.md)。

performance.inspect无参数，返回有界帧间隔、主线程阶段耗时及射线/落位探测计数；performance.reset只清空统计。它们不会单独唤醒全量观察，但新Bridge.state本身会维持观察租约；测无人消费场景须让租约过期。统计不是GPU profiler。

调用：`Bridge().call(operation, args)`。普通查询由游戏数据和原版可见内容生成，不调用视觉模型。返回外层 `request_id/session_id/operation/status/data`；`data` 可能带来源、版本、实际验证与进一步限制。

交易、开闭店报告、购买前放大镜与对应测试准备见[交易及放大镜接口](api/TRADING-API.zh-CN.md)，包含 `trade.inspect/stage/select/buy/sell/wholesale`、`shop.control/report` 和 `inspection.read/close` 的参数与限制。

0.5.0的`bridge.stop/resume`、`business.inspect`、`knowledge.read`、普通外观词条和会话任务HTTP接口见[会话任务、经营观察与检测历史](api/TASKS-KNOWLEDGE-API.zh-CN.md)。检测历史始终标明历史来源，当前水质仍须实际使用工具。任务支持宿主写盘与同slot/run显式稳定重绑，完整限制见任务API。

0.6.0新增`network.inspect/phone/dial/tab/select/purchase/close`，参数和一次性报价约束见[人脉与解锁API](api/NETWORK-API.zh-CN.md)。`state.network`包含当前人脉页、电话和实际持有的许可权益；`shop.ledger`新增人脉现金支出。开发准备和测试检查点独立于普通任务。

0.7.0新增`afterhours.*`夜间三地点：合法出门/确认/选包/地图/出行与返回、配给站一次性报价和票券采购、垃圾场搜索与实际结果。博士复用`trade/shop/items`，物品装包/口袋/地面和返店入库继续复用存储接口。参数及原版带回规则见[夜间API](api/AFTERHOURS-API.zh-CN.md)；开发票券样本仅命名测试档。

0.8.0工具、激活/确认、标签和量具接口见[工具与物品API](api/TOOLS-API.zh-CN.md)。工具必须实际使用，按确切实例绑定；改造体扫描必须传当前已到店的customer_id；历史试纸不能用于实时自动匹配标签。

0.9.0新增`machines.catalog/power.inspect/developer.production.prepare`并扩展`machines.inspect`。九类设备与原版槽位、供电、当前配方条件、控件和进度来源见[能源与基础生产API](api/PRODUCTION-API.zh-CN.md)。开发样本不进入普通任务；生产仍由原版按钮/持续处理/正常夜间周期执行。

0.10.0新增`hoppers.inspect/open/configure/link/run/close`、`vending.inspect/open/collect`及独立`developer.automation.prepare`。参数见[自动转运与售卖API](api/AUTOMATION-API.zh-CN.md)。扩展机器目录为十一类；目录不等于全部设备变体、配方或升级通过。机内销售余额和已取款分开，普通任务允许hoppers/vending，开发准备独立隔离。

0.11.0 新增 machines.controls/control、chemistry.recipes/select_recipe、植物分析仪 tools.read/close(kind=plant) 与 trade.order_deliver；修复机器 radio/tabs 可达性、嵌套槽位及控制台数字序列化。目录扩至 24 类，代表范围见 [S4c–S4f 报告](validation/S4CF-VALIDATION-20261113.zh-CN.md)，参数见 [领域 API](api/S4C-API.zh-CN.md)。

0.12.0新增`persistence.inspect`、`items.identities`与opt-in任务rebind，契约见[保存与任务API](api/TASKS-KNOWLEDGE-API.zh-CN.md)；S4最终回归见[报告](archive/S4-BLACKOUT-REGRESSION-20261116.zh-CN.md)。

0.13.0新增`persistence.fork`及schema2来源审计，仅命名测试副本显式分叉；不进入普通Task白名单，不自动迁移不同run。确切参数/降级限制见[任务API](api/TASKS-KNOWLEDGE-API.zh-CN.md)，284→287冷载与语言警告取消实测见[分叉报告](validation/S5B-EXPLICIT-FORK-20261116.zh-CN.md)。0.12.0仍为15格副作用矩阵的验收版本。

0.14.0新增`saves.inspect`与heartbeat `load_dialog`；连续原版提示逐条显式confirm，加载完成核对实际slot；任务在提示/顶层未Ready时暂停或拒绝恢复。当前S5范围及各版本证据见[最终报告](validation/S5-FINAL-VALIDATION-20261116.zh-CN.md)。

## 查询与正常动作

| operation | args | 返回/条件 |
|---|---|---|
| capabilities.list | 无 | 当前已实现操作、资源、复用模块及未实现项 |
| state.query | resource，可选 offset=0、limit=128（1..2048） | 当前就绪游戏的数据；数组分页，complete 表示是否完整覆盖该数组 |
| items.detail | item_id，可选 item_token | 当前暴露物品的普通原版提示、物品行、来源与有效性；过期 token 拒绝 |
| items.targets | item_id、target_item_id，可选对应 item_token/target_item_token | 查询原版物品及行为管理器是否允许这次工具使用 |
| items.use | 同上 | 按原版顺序执行工具/倒液；返回前后提示、数量和可用扫描结果；invoked 需按领域复核 |
| items.move | item_id、container_id，可选 item_token、container_token、count、pose | 原版选槽搬运；核对相关实例及两端数量；手动同库存搬位需要 pose |
| items.move.preview | 同 items.move | 执行前原版选槽预检；要求相关窗口暴露，不产生搬运；正式移动会再次检查 |
| storage.layout | 可选 container_id、container_token | 实时自有库存、格子/单槽、每件实际占格及同源文本XY图；关闭窗口和遮挡均可读取 |
| storage.organize.preview / storage.organize.apply | 前者 `container_id`、可选 `mode`；后者 `plan_token`、`confirm:true` | 检查指定自有库存页能否原版整理；确认后调用游戏自带的整页排序；[开局与库存整理 API](api/START-STORAGE-API.zh-CN.md) |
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
| water.fill | item_id、item_token、expected_state_version | 将单个可达的自有液体容器在原版水龙头补满；须已解锁并能操作水龙头 |
| water.drain | item_id、item_token、expected_state_version | 将单个可达的自有液体容器在原版排水口一次性倒空，不支持部分排液 |
| action.execute | action_id、expected_state_version，可选字符串 value | 从当前 actions 中选择；执行前重验；有领域校验则等待结果，其余返回 invoked |

资源：`all / items / containers / stored_items / stored_containers / inventory / windows / texts / actions / finance / run / shop / last_inspection / displayed_evidence`。

物品信息包括本会话稳定实例编号、显示名、数量、格形/位置/朝向、容器/窗口归属、观察 token。`items.detail` 补充普通提示中已有的分类、描述、显示估值和操作说明。显示估值来自普通提示，不等于读取隐藏真实价值。
`items.detail.water_appearance` 是当前暴露的单件水瓶、水桶或水罐的只读视觉观察：`sprite` 与 `tint_rgb` 来自原版正在绘制的液体图层，
`declared_label` 来自普通提示的标签行（看不到为 `null`）。`color_family` 是原版图层的 `blue/dark/red` 分类，
`assessment` 分别可能是 `no_obvious_discoloration`、`ambiguous_dark_tint`（近蓝边界，不能拒收）、`discolored`、
`suspected_overlabel`（明显变色且标基础水或更高）。无图层、空瓶等报告 `available=false`；`is_measurement=false`、
`strip_used=false`。不公布隐藏水质、不认证可饮用，也不是原版对质按钮。
`items.detail.water_memory` 的 `available` 表示本观察会话中的样本与同一液体批次仍可对上；`current_measurement` 永远为 `false`。
记录仅来自实际原版试纸或 AquaScan 面板。库存移位或改签本身不改水，液体真实写入会使旧样本失效。例外是桥接观察到一次
原版向空普通瓶纯分出且体积守恒，只允许源瓶余水保留证据，并提供累计舍入误差。记录不授予接收瓶；读档后只能查看另存的原版鉴定历史。
液体写入用固定 REV13 观察补丁捕捉变更，不对外返回任何内部液体分量。
兼容资源 `items/containers` 保留当前暴露操作投影；持续感知使用 `stored_items/stored_containers` 和 `storage.layout`，沿原版自有存储结构读取全部实际库存，包括关闭或遮挡的箱子、机器容器和未选中页。`action_exposed` 表示是否进入当前操作投影；关闭容器的读取身份不代表可以直接搬运。

`storage.layout` 坐标原点为左上，x向右、y向下；物品先局部X镜像，再原版0..3旋转，最后平移。`occupied_cells` 通过原版 `ForwardTransform` 计算，透明格不占用；`cells` 为 empty/occupied/blocked，只有实际读取不完整才可 unknown，窗口关闭/遮挡本身不导致 unknown。`xy_text` 与结构化数据同源，以空格分列；`.`空、`#`禁用、legend符号对应独立实例。单槽以独立 container_id 表达，owner_item_ids 指向所属箱子/机器。没有箱中套箱操作；材料夹、机器区和其他专用容器遵循各自原版准入。`storage.accepts` 读取原版判断结果，不导出物品内部全标签，也不为不匹配物品修改规则。

财务包括现金、租金及倒计时、贷款及计数、产权、按揭；进度包括槽位、天数、难度、开局、当前初始特性 ID、跳过开场状态、无尽模式、记录版本/保存时间；店铺包括电力、垃圾和未保险计数。时间字段为空时不推断已保存。文字属于当前已显示内容，不能把未分类文字当作已验证承诺或检测词条。

对象编号与 token 按当前会话/观察代次有效，重新载档、Dev Mode 切换或对象内容变化后应重新查询。正常观察排除开发窗口。原版 Dev Mode 会暴露隐藏答案，因此开启时 state.query 返回 unavailable，items.detail/action.execute 拒绝；关闭后重新建立观察身份。

`pose` 为 `{x,y,orientation:0..3,flipped:bool}`，x/y 对应原版最终格形 minX/minY；orientation 默认0、flipped默认false。无 pose 时由原版寻找合法落位；有 pose 时调用原版格形与选槽验证，非法落位在执行前拒绝。成功回执含本次相关实例的数量账本、verified、result_item_id 与 result_occupied_cells。native_mask 是旋转前局部掩码，旋转后占格使用 occupied_cells，不能直接将局部掩码平移。分堆与合并仅对原版确实支持的物品生效；F9 的 Stack x10 一般是生成十件物品，不保证合并。

展示柜的原版用途为按陈列类型吸引自然顾客，顾客在柜台报价与成交，没有独立货架售价或自动扣货售卖。当天营业开始后补入的商品按原版提示次日才参与吸客；接口调用者需处理这条明确提示后继续。

0.17.8 候选新增 `business.inspect.business_permit.held`（原版营业许可权益，独立于枪械许可）与 `business.inspect.ending`（原版结局页当前可见性、原版 ID 和可见文本，不恢复历史）。现金直接买断在精确核验扣款与产权后记 `transactions.mode=property_purchase`，汇总为 `shop.ledger.property_purchase_cost`；不回填既有记录。见[现金买断专项验收](validation/CASH-BUYOUT-VALIDATION-20261123.zh-CN.md)。

`shop.ledger` 记录本会话经接口核验的成交，以及官方 OnGoingSleep Early/Late 包围的正常睡眠周期现金差额 `nightly_cycle_delta`。OnHandlingNightlyServices Early/Late 的差额为其中的服务子区间 `nightly_services_delta`，不能重复相加；电费在服务 Early 前已扣除，因此不能只用服务子区间核算。`nightly_other_delta` 表示周期总额减服务子区间，具体费用分类以当前原版夜间报告为准。期望现金为期初现金＋接口售出收入＋市场委托收入－接口采购成本－人脉现金支出＋正常睡眠周期变化＋已核验售卖机取款＋鉴定费收入－白天转换器费用－普通周租－现金房款－按揭费用＋乔治奥借还净变化－晋升费用－盘查罚款；机内未取余额单列为`vending_uncollected`，不计入钱包。周期外手动成交、开发加钱或其他无法归因变化进入 unexplained_cash_delta，非零或周期尚未结束时不得声称现金对平。每笔成交保留当时顾客界面的吸引来源原文。0.12.0账本随原版每局ModData保存，须真正保存/冷载确认；0.16.0按确切原版结算新增白天转换器/按揭/剧情借还/晋升分类，完整公式见特殊业务API；未归因变化继续进入差额，旧286费用6和本轮旧候选漏记借出1821均不回填。

打开机器使用当前 actions 中的 item_open；可见且可达的机器控件提供 machine_button、machine_tab_N。按钮通过 MachineryButton.Hover/Press/Select，页签通过 MachineryTabs.Select；不发送鼠标或键盘输入。不开放需要长按的机器按钮。机器槽位保留原版role，如input/output/chip、充能器batteries、冰箱chill/freeze；module兼容为modules，净水器container兼容为water_container，并同时返回native_role。夜间机器按正常开店、关店、bedroll、结算按钮推进；净水器装水与供电后夜间自动生产，无单独启动按钮。机器提示中的产量、质量和耗能是玩家可见文字，未另造统一生产字段。

水质结果含 tool_item_id、item_id、scan_sequence、read_at_ms、tested、labelled、components_text、components；每项成分返回 name/amount_display/percent_display，精度限于原版面板。关闭面板或查询另一水样返回 available:false；不会凭配方授予检测知识。改变成分后应重新使用扫描仪，或在同一有效扫描面板中读取实时刷新。0.12.0可在同slot/run恢复历史，统一待复测；跨局不迁移。试纸、化学光谱仪、X光及基因扫描另见0.8.0工具API。

## 存档

以下操作要求处于主菜单。

| operation | args | 作用 |
|---|---|---|
| saves.list | 无 | 实际槽位、名称、现金、天数、版本、语言和开局 |
| saves.open / saves.close | 无 | 原版载档列表开关 |
| saves.inspect | 无 | 主菜单只读load_menu_open与dialog（open/slot_id/title/text） |
| saves.load | slot_id | 完整性预检查拒绝损坏；选择原版槽位并保留实际版本/语言提示；完成时核对requested_slot/actual_slot/run_id/verified |
| saves.confirm | accept: bool（必需） | 只处理当前一条原版提示；若出现下一条仍awaiting_confirmation，另行显式选择；不自动确认或续跑任务 |
| saves.duplicate | slot_id、name（1..48字符） | 原版复制并核对名称；要求开发功能启用 |
| saves.new_options | 无 | 主菜单读取原版开局、初始特性、难度与当次 `options_token`；不开始新档 |
| saves.new_test | `name`，可选配置模式（见分册） | 要求开发功能；仍支持默认开局；配置模式确认后走原版选项并核对实际档案 |

载入等待使用真实时间，最长 60 秒。返回awaiting_confirmation时先查看dialog或saves.inspect；用saves.confirm显式accept/cancel。每次确认后如仍awaiting_confirmation，下一条需再次选择，不能重发saves.load。heartbeat的load_dialog.open优先于残留Ready投影；游戏载入成功也不自动resume旧任务。

每次新建验收游戏均使用 saves.new_test 的“跳过开场”，避免导师及打字机教程。只传 `name` 时使用原版默认选项；要指定开局、特性和难度，先调用 `saves.new_options`，再执行[配置模式](api/START-STORAGE-API.zh-CN.md)。首次跳过开场警告属于本次明确操作，由原版确认回调接受。不对已有游戏强改剧情或全局自动关闭对话。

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

F11 停止新动作、停止当前等待并恢复加速。停止状态可用 `state.query`、`capabilities.list`、`performance.inspect/reset` 和 `bridge.stop/resume`；F10 也可恢复。恢复不会自动续跑旧任务。

水质扫描和放大镜已绑定本次工具及目标，关闭、换目标或换档后不复用旧结果。全类型鉴定、特殊交易、全机器生产和通用持久队列尚未完整验收，按各领域报告限定声明范围。
