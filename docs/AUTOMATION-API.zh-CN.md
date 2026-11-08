# S4b 转运与自动售卖接口

适用游戏REV12 / 0.46D，APIbridge 0.10.0。实际通过范围以S4b验收报告为准。

沿用官方ModHelper文件通信、主线程请求处理、ModHook睡眠/服务观察与原版机器面板。官方机器/UI扩展未提供遥控既有料斗选择和店外固定售卖入口，缺口采用本机REV12最小适配：HopperHelper公开连接/筛选方法、原版滑块/开关回调和固定设备OnClick。没有添加生产调度、网络服务或Harmony补丁。

## 料斗

| 操作 | 参数与结果 |
|---|---|
| `hoppers.inspect` | `item_id`；自有关闭库存持续可读。类型、所在容器、连接目标、顺序、时段、按标识符保留数、筛选模式/列表、加入/移动触发设置。只读玩家可配置的料斗状态 |
| `hoppers.open` | `item_id`，可选`item_token`；先打开所在库存并保证料斗可操作。原版激活打开进料斗设置；已打开同一设置时不反向关闭 |
| `hoppers.configure` | `item_id`；可选`order`1..15、`keep_per_identifier`0..20、`filter_mode`为all/allow/block、`filter_item_ids`为确切自有样本实例数组、`on_add`和`on_move`布尔。须已打开该进料斗设置，调用原版UI回调并回读核对；筛选存原版identifier，不匹配物品显示名称 |
| `hoppers.link` | `item_id`为进料斗，`outlet_item_id`为出料斗；两个物品都须当前暴露、可达、自有且原版CanLink允许。目标传null解除。与原版物品互相指定时调用相同Link/Unlink；不需要模拟鼠标拖线 |
| `hoppers.run` | `item_id`；该进料斗原版设置必须打开且可操作。原版“立即转运”使用的RunAndRecord，返回`moved_units`；这是手动料斗转运，不是夜间生产证明 |
| `hoppers.close` | 关闭原版进料斗设置 |

料斗搬运的是进料斗所在库存中的合格物品，目的地是出料斗所在库存；料斗自身不被转走。每个identifier分别保留指定件数。原版判定所有权、移除许可、目标准入及容量，不强塞物品。

进料斗的`linked`表示已连接目标；出料斗是否实际被连接应查`intake_item_ids`。出料斗的`linked`仅表示它自身是可知目标，不能据此认定有进料斗连接。

顺序1..5为普通机器前；6..10为普通机器后、晚期机器前；11..15为晚期机器后。同段按order、原版uniqueId排序。`on_add`/`on_move`还可由原版延后批处理触发。接口不直接调用RunWindow或夜间机器回调，验收夜间自动化必须正常结束营业。

## 自动售卖

| 操作 | 参数与结果 |
|---|---|
| `vending.open` | `item_id`；当前店内已解锁、固定安装的设备，走StoreVendingMachine/StoreVendingFountain.OnClick打开本机窗口 |
| `vending.inspect` | `item_id`；沿用machines.inspect的面板/槽位/电源，再返回原版收款标签同一数值`cash_stored`、生产时段。余额自有库存关闭时也可知。不能用此入口得到真实估价、销售随机结果或未检测水质 |
| `vending.collect` | `item_id`；打开设备窗口后执行当前可达的原版收款按钮，核对机器余额归零与玩家现金增加，返回确切`collected`。再次调用余额为0则收款0，不重复入账 |

装货、装电池和取回物品沿用`storage.accepts`、`items.move.preview/move`。自动售货机槽位role为`power/inventory/core`；售水机为`power/base_water/hq_water/pure_water/core`。售水槽还接受原版指定集水器/净水器作为水源设备；该功能不代表允许存储箱嵌套。

普通夜间循环处理售货；晚期循环处理售水，所以当夜集水/净化可先于售水。整次电量不足遵循原版不运行。商品准入不等于必定售出，未销售原因不读取隐藏随机数。水量和内部成分仍由真实水质扫描或原版量具揭示，不根据售水结果反推实时纯度。

售出所得先留在机器里，玩家现金不会立即增加。`shop.ledger`新增`vending_collected_income`、逐笔`vending_collections`和`vending_uncollected`；取款才计入玩家现金。普通柜台交易、采购、人脉支出与正常睡眠现金差分开；夜间服务是睡眠差额的子区间，不能重复记账。账目仍限当前会话，不声称跨会话持久恢复。

## 测试准备与存储

`developer.automation.prepare {kind:"vending_machine"|"vending_fountain"}`只在已绑定命名APIbridge-test存档执行，209/210硬拒绝。调用原版解锁创建固定设备，已解锁拒绝重复生成；不售货、不推进夜间，不算自然解锁验收。

普通任务可调用hoppers/vending；开发准备不进入普通任务。停止与原版Dev Mode信息隔离沿用统一保护。超时/未知结果只查询原request_id，不自动重复消费或跨日。

本轮采用普通货舱10×10、扩建货舱17×10、化学货舱17×10、扩建机器区11×14、工具箱9槽（初始3槽）、指定啤酒箱8×4。箱子留主存储；原料、工具、水容器、产品分区，生产设备放原版机器区。专用货舱、工具箱和啤酒箱保持原版准入，不将代码里存在的其他箱型声明为全部通过。
