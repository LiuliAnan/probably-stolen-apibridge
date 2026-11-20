# S4c–S4f 生产 API（0.11.0 / REV13）

目标为本机 VERSION 100-REV13 / Steam build 26525552。实际覆盖、候选 DLL 归属及未测范围见[验收报告](../validation/S4CF-VALIDATION-20261113.zh-CN.md)。11月14日边界补验收见 [收尾报告](../validation/S4-BOUNDARY-VALIDATION-20261114.zh-CN.md)。目录、invoked和配方选择均不代表生产完成。

## 机器与当前控件

沿用 machines.catalog/inspect、storage.open/accepts、items.move/use/activate/toggle。自有库存关闭或遮挡后持续可读；动作须打开相关窗口并满足原版可达性。机器按实际按钮、持续处理或正常睡眠推进，禁止直接调用内部生产周期。

| operation | args | 行为与约束 |
|---|---|---|
| machines.controls | item_id | 当前可见原版控件；返回 control_id、kind、available 及原版值/范围 |
| machines.control | item_id、control_id、expected_state_version，可选 value | button 无 value，radio 为布尔，slider 为数值，range 为 [low,high]，tabs 为零起始页号 |
| chemistry.recipes | item_id | 此成型机的原版配方选择窗口已打开后，返回可见 recipe_id/name/volume_text/dry_text/available |
| chemistry.select_recipe | item_id、recipe_id | 选择当前可达配方并关闭选择窗口；未执行加工 |
| trade.order_deliver | item_id、customer_id、expected_reward，可选 item_token | 当前枪匠订单原版交付；要求当前报价，核对离库及实际奖励 |

控件编号只对当前窗口有效，执行前重新观察 state.query 取得版本。radio 分组只允许选择 true；slider/range 遵循原版范围和回调，tabs 返回 selected_index/tab_available 并逐目标页检验可达性。长按控件当前拒绝，不能以重复按键替代。business_completion_verified:false 要求随后核对实际库存、钱、电量、进度或工具结果。

## 领域路径

- 水培：原版 seed/water/power 等槽，正常跨夜生长与收获；养分用真实材料和原版物品操作。酒瓶从当前发酵按钮启动、正常跨夜，酒架正常陈化。未确认的独立取消入口不提供。
- 化学：量具用 liquid.transfer 或原版 items.use，只支持量具完整转移精度，amount_ml 是核对条件。搅拌/加热用真实控件，蒸发器正常跨夜，成型机选配方后按原版按钮。REV13 成型机只向自己的 output 执行 TryAcceptAll，不能沿用水培/打印机的转存假设；输出不足时存在先耗料而未入库的原版风险。
- 养殖：按原版准入安置动物、鱼、分配器、清洁/屠宰和供水供电；维修、扩建、免疫及手动清洁使用真实物品操作。自动屠宰设置用当前 radio/range/tabs，须核对保护个体和实际产物。
- DNA：电源、种子、数据盘等原版槽；提取/应用正常跨夜自动推进。正在运行时移除种子会被原版拒绝；没有独立开始/取消按钮。成功率是原版显示，不能保证随机成功。
- 枪械：真实芯片打印、框架与零件通过 items.use 组装，模组按原版槽装卸；兼容与空间由原版判断。现场订单交付不等于该顾客后续所有业务完成，也未证明跨日订单持久化。

## 实体检测与历史

plant_analyser 已实装：实际 items.use 后，tools.read {tool_item_id,item_id} 返回当前绑定的植物面板；tools.close {kind:"plant"} 关闭。原版支持种子/生长目标，果实目标实测拒绝。种子遗传使用已开启的实体 gene_scanner 与 tools.genetics；水质用实际 aquascan/water.inspect，化学用实际光谱仪/tools.read。

普通提示、当前检测、手写标签和 knowledge.read 历史分别记录。混合、加工、夜间等变化后旧结果待复测；同名新实例不继承历史。历史与任务仍仅当前会话，S5b 跨会话恢复尚未实现。

普通会话任务允许机器读取/控制、化学配方及已有物品/工具接口；开发准备保持隔离。停止后 bridge.resume 不自动续任务，须显式 task.resume 并重新观察。未知结果先查原 request_id，不能重投耗材、随机加工、交付或睡眠。

宿主验收助手 `ManufacturingRun.finish_checked(machine_alias, recipe_id, product_alias)` 会打开当前配方列表，要求一件已拥有、名称与当前可见配方完全匹配的成品样本，用 storage.accepts 核对该样本在输出槽的原版准入和形状。无合法位置时返回 blocked，不按输出按钮；释放空间后才调用原版按钮。它是现有样本范围的宿主预检，不是新增游戏 API、并发事务或全部配方保证；机器控件 API 本身仍保留原版回调语义，调用后必须核对实际新产物、耗料与工具读数。
