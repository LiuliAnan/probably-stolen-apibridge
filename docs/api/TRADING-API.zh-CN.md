# 交易日与放大镜接口（0.3.0）

普通操作运行于 Unity 主线程，调用 REV12 原版柜台、交易界面和工具回调。没有模拟鼠标或按键，也没有调用视觉模型。官方生命周期、通信、配置和顾客来源标记继续使用 ModHook/ModHelper；官方没有现有交易 UI 的远程结算、暂放和放大镜结果绑定入口，因此这些缺口由固定版本适配器补充，不替换原版结算逻辑。

## 接口

| operation | args | 行为 |
|---|---|---|
| trade.inspect | 无 | 当前顾客编号、姓名、意图、柜台商品、当前报价、拒绝原因、批发总价和原版按钮状态；需求来自 negotiation_texts，已说过的对话来自原版 dialogue_history |
| shop.control | action: open/call/greet/close_trade/dismiss/close，可选 customer_id | 开店、呼叫、打开/关闭交易面板、原版送客和关店；greet 幂等打开交易面板，开场对话仍由原版到店逻辑处理 |
| trade.stage | customer_id、item_id，可选 item_token、side=back/front、count、pose | 尚未购买的当前柜台商品，只能在柜台两侧暂放；不允许拿进玩家库存 |
| trade.select | customer_id、item_id，可选 item_token | 调用原版商品行选择回调，不直接成交 |
| trade.buy | customer_id、item_id、expected_price，可选 item_token | 单买；待结算柜台必须只有这一件未拥有商品；原版 OnBuyAllClick 在单件暂放条件下结算 |
| trade.sell | 同上 | 单件卖出；待结算区只能有一件满足顾客需求的可售商品；调用原版 OnSellAllClick |
| trade.sell.approved | 独立人工审批 CLI 生成的单次请求；需 `approved_sale_v1` | 仅候选构建；在命名测试档用同一原版结算入口，并在调用前复验标的、报价、预算和审批时效。不注册为 MCP 工具，不用 `trade.sell` 回退。见[人工审批流程](GAME-AGENT-V01.zh-CN.md#人工审批普通单件卖出) |
| trade.wholesale | customer_id、expected_price | 整批报价结算，所有未购买商品必须先暂放到 back；调用原版 OnWholesaleClick，保留原版整批折扣和业务回调 |
| shop.report | 无 | 当前结束营业面板和次日夜间报告文字，以及本会话接口成交回执；不是所有手动交易的完整财务账簿 |
| inspection.read | item_id，可选 item_token | 对此物品实际使用放大镜、且检查面板仍打开时，返回原版当前展示的部件词条与文字 |
| inspection.close | 无 | 原版关闭检查面板并清除工具与目标绑定 |
| developer.trade.enqueue | kind: food_supplier/hungry_buyer/stamp_seller | 仅 APIbridge-test 命名档：通过原版工厂加入测试顾客，保留自然队列，并用 SetClientSource 标明测试来源 |
| developer.inspection.samples | 无 | 仅上述测试档、当前已到店卖家：原版 CreateRealStamp(160)/CreateFakeStamp 生成两个未拥有样本并放到柜台；不直接授予鉴定知识 |

`trade.inspect.containers` 提供当前暴露的 stock/front/back 容器编号。自有商品继续用 `items.move` 放入库存或柜台，支持数量和精确 pose。未知、遮挡或关闭的存储不自动递归读取。

资金不足、顾客编号过期、报价变化、物品未暴露、交易按钮禁用、当前业务或锁状态不允许时，执行前拒绝。买卖后核对现金差额与目标所有权，原版调用后异常或校验不符返回 outcome_unknown，停止并查回执，不重发。

送客可能触发自动迎来下一位；收到 invoked 后重新查询顾客编号，不要无条件再 call。close 保留原版关店确认；若队列已清空，原版可直接关店。正常过夜仍走 bedroll → 原版“结束营业”按钮 → 原版夜间报告。

纯对话访客可能在最后一句结束后延迟自行离场；`dialogue_active=false` 不代表可送客，需等待顾客编号变化或 `can_dismiss=true`。REV12 夜间报告在 `AdvCalendarUIManager.nightlyReportSection` 中显示，仅该页及日历根实际激活时返回文字；关闭或切换页签后不导出缓存报告。

## 调用例子

```python
from host.client import Bridge
b = Bridge()
t = b.call('trade.inspect')['data']
g = next(g for g in t['goods'] if not g['owned'])
item_id = g['item_id']
b.call('trade.stage', {'customer_id':t['customer_id'], 'item_id':g['item_id']})
# 再观察原版界面刷新后的报价和按钮状态。
t = b.call('trade.inspect')['data']
g = next(g for g in t['goods'] if g['item_id']==item_id and g['side']=='back')
b.call('trade.buy', {'customer_id':t['customer_id'], 'item_id':g['item_id'],
                     'expected_price':g['offer']})
```

放大镜走通用工具调用：先查可见实体放大镜和目标，再 `items.use({item_id:工具编号,target_item_id:商品编号})`。原版 magnifier 带有允许作用于未拥有商品的能力，目标仍须满足原版可检查条件。返回 `magnifier`，随后也可使用 `inspection.read` 或 `items.detail.magnifier`。

食品券词条读取已激活的商标、芯片、字体、封印和显示额度；香烟读取封条、商标、字体和包装。固定规则来自本机原版渲染与样本构造代码的对应关系：标准部件样式、160额度封印阈值、常见额度40/80/120/160/200。普通查询不读取对象的真假或问题答案标签，也不调用 IsConfrontCorrect。

结果 `assessment` 区分可见异常、符合已核对外观样式和仅展示可见特征；符合样式不承诺隐藏真值为正品。注射器还提供序列号、厂商、型号与外观样式；燃料、食品、义手、果实提供对应原版可见组。后几类尚未全部完成语义规则和实机验收，不把样式编号冒充完整真假判断。检查结果是当前原版检查面板的快照，修改物品后重新使用工具；关闭、换目标或换档后不复用旧鉴定结果。

## 复跑

游戏在主菜单并已启用开发测试时：

```powershell
python -m tools.trade_acceptance
```

脚本新建跳过开场的命名测试档，以开发接口准备资金、固定原版顾客和鉴定样本。实际经营经过原版工具、单买、批发、精确整理、需求拒绝与售卖、自然队列接待、闭店、睡眠和报告流程。每次请求保留回执，只有执行前明确拒绝的位置预检才会换位置；未知结果停止。最终恢复本轮加速设置，全部条件通过才写 PASS。开发准备和正常操作分别记载，不把测试场景宣称为从零资金自然经营。

当前交易范围是普通购买、售卖及批发；易货、租借、借贷、委托、枪械订单、争议确认和各类特殊剧情不在这组结算接口的通用验收范围。未实现通用跨档任务队列、自动争辩或所有鉴定类型的正确答案系统。
