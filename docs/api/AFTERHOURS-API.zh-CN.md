# 夜间三地点 API · 0.7.0

S6c / AC48。配给站、杰克逊博士商店、垃圾倾倒场共用原版每晚外出机会。位置、背包、地面物品、货单和搜索结果均来自原版数据或当前界面，不需要视觉模型。营业、教学解锁、日期、地点事件、伤势、追猎和容器限制由原版决定。

| operation | args | 行为与核对 |
|---|---|---|
| afterhours.inspect | 无 | 地点、途中状态、当晚余次、店门提示；地图打开时返回当前页地点和事件文本；选包阶段返回当前可选背包；外出时返回地面及三个携带槽。另含当前配给站、搜刮和本接口发起的确认信息 |
| afterhours.open | 无 | 店门原版回调；须关店、有外出机会且原版允许。柜台未清空时可能先返回 departure_confirmation |
| afterhours.confirm_departure | confirmation_id、accept（显式布尔） | 对本次准确的原版出门提醒确认/取消；绑定日期、文本、原版面板，不能确认其他弹窗 |
| afterhours.choose_bag | choice_id | 从本次 bag_choices 选择；使用原版背包选项回调及其可用性判断。无包选项也有独立choice_id |
| afterhours.close_map | 无 | 原版地图关闭按钮；不消耗外出次数，取消已有出行报价 |
| afterhours.select | location_id | 只选当前原版地图页中可达且可用的地点，返回一次性quote_id |
| afterhours.travel | location_id、quote_id | 原版出发按钮；绑定地点、日期、背包、窗口及余次。等真实抵达后核对地点访问累计数；外出机会在返店时才扣除 |
| afterhours.return | 无 | 当前地点原版返回按钮。地面遗留物会产生原版return_confirmation；不绕过提示 |
| afterhours.confirm_return | confirmation_id、accept（显式布尔） | 绑定当前地点、提示正文、地面物品实例/数量及余次；确认后等返店并核对余次−1。取消保留地点与地面物品 |
| afterhours.commissary.open / close | 无 | 当前配给站原版交易按钮、关闭回调；打开后等待原版控件实际可达 |
| afterhours.commissary.select | product_id | 从当前七类商品中选择，报价绑定日期、控件、价格、库存及票券余额 |
| afterhours.commissary.buy | product_id、quote_id | 原版购买按钮；核对余额−价格、库存−1、现金不变及实际生成的一件自有地面商品 |
| afterhours.commissary.redeem | expected_balance | 原版“兑换有效食品券”按钮；返回实际兑换差额。假券判定留在原版内部，零差额不能单独视为鉴定证据 |
| afterhours.scavenge | expected_attempts | 原版拾荒按钮；核对次数−1，返回本次真实产生的物品、伤势变化。次数变化、用尽或新伤禁止时拒绝；不预测随机结果 |

地点ID为`commissary`、`dr_jackson`、`dumping_ground`。`state.query {resource:"afterhours"}`及`state.afterhours`提供相同观察。地图关闭时不导出隐藏地点定义、未来货单或未来随机结果。`bag_choices`只对本接口打开的选包流程有效。

## 物品、工具和带回

沿用`stored_items/stored_containers/storage.layout`感知所有自有存储，含留在店内的物品和选定背包内容。留在店里的物品仍可被感知，但移动必须在原版暴露的可达库存中进行。用`storage.open`打开实际背包，用`storage.accepts/items.move.preview`预检，再调用`items.move`装包、放入口袋、放到地面或返店整理。布局、姿态和专用容器限制继续使用已有接口。

配给站购买品在地面；垃圾场战利品也在地面。要带回的先装进选定背包或口袋；确实要遗弃的物品保留地面，再接受对应原版提示。废料处置走同一流程：携带真实废料桶到垃圾场→移到地面→确认遗弃→返店核对桶不再属于库存。接口不直接销毁废料或修改处置计数。

手电筒、拾荒扫描仪等必须实际在携带物中才有原版效果。风险读取当前地点的原版显示文本，工具鉴定继续走真实工具操作；不会把背包里的内部标签当作玩家已知属性。

## 博士交易复用

博士当前商品复用`trade.inspect`，不要把地图解锁误认为每件商品都已上架。购买和材料售卖沿用已有交易接口：

1. 等当前货物真正显示，关闭覆盖柜台的交易面板后，用`trade.stage`把一件未购买商品移到后柜台。
2. `shop.control {action:"greet",customer_id}`打开原版议价界面，读取该件当前`offer`。
3. `trade.buy {item_id,customer_id,expected_price}`按原版按钮购买。不要再次stage已在目标柜台的物品。
4. 关闭交易面板，把自有材料用`items.move`移到后柜台，再打开界面读取当前报价/拒收理由；`trade.sell`用相同参数结算。
5. 关闭交易面板并走`afterhours.return/confirm_return`。博士把柜台/地面的自有物品搬回店内，大型机器不要求装进背包；未付款的博士库存不会变成自有物品。

原版单件交易要求后柜台只放该次目标。博士现金购销自动进入原有`shop.ledger`，票券余额单列，不当作现金收入或支出。返店后继续用库存和XY图核对实际接收位置；满库存等边界仍受原版安排空间的能力限制。

## 请求、任务与测试

动作先等前一个真实结果，再读取新观察。`invoked`表示入口已调用，仍需按`next`观察后续；`outcome_unknown`必须查原`request_id`，不能新发付款、旅行或随机搜刮。相同request_id返回同一回执；一次性报价不能用于新请求重买。

普通`afterhours.*`已进入会话任务白名单，任务仍须提供guard/verify，存档/会话变化后不自动续跑。停止和原版DevMode隔离规则与其他玩家接口一致。外出准备的资金、物品生成不能放入普通玩家任务。

`developer.afterhours.samples`仅在明确命名的APIbridge-test档、店内调用：使用原版工厂生成真160票券与假券测试样本，返回明确的开发fixture标记，不授予普通鉴定知识。F9生成背包、工具、材料及废料也仅用于显式测试准备。正常游戏使用实际获得的物品。

主菜单复测：`python -m tools.afterhours_acceptance --new --output .local/新目录`。可用`--phase prepare/commissary/jackson/dump`分段，进度留在progress.json；部分执行失败时先核对具体回执，不能盲目重跑整段。脚本新建跳过开场测试档，原版关店/睡觉推进三晚；不会用开发跳日替代夜间结算。

官方MOD-17覆盖外出地点与状态语义；已有原版选包、地图、商品和搜索按钮缺少独立遥控入口，使用固定REV12成员适配原版回调。没有新增Harmony、网络或进程启动能力；运行目录仍只有DLL和manifest。准确实测范围见[S6c验收报告](../validation/S6C-VALIDATION-20261108.zh-CN.md)。
