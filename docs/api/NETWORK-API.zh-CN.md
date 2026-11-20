# 人脉与解锁 API · 0.6.0

S6b（AC47）。普通操作使用原版电话、名片、当前人脉页和原版付款按钮，不使用视觉模型。游戏访问仍在 Unity 主线程。

| operation | args | 返回与条件 |
|---|---|---|
| network.inspect | 无 | 当前人脉页项目、选中详情、前置提示、费用、现金/恩惠、冷却、电话当前可见联系人和当前许可证权益。菜单关闭时项目不可用；许可证权益可持续查询。也包含于state的network。 |
| network.phone | open=true/false | 原版电话世界对象OnClick打开、PhoneUIManager.CloseUI关闭；保留原版暂停/电影/世界锁。 |
| network.dial | number；可选card_item_id/card_item_token | 从当前电话簿中可达联系人快拨；名片路径仅支持已打开、自有且当前可操作的joe_card及其对应号码。已有通话时拒绝。返回invoked，继续等待原版对话并选择显示选项。 |
| network.tab | index | 点击当前可达的原版标签页；取消旧报价。 |
| network.select | upgrade_id | 在当前原版页选择项目，必要时将原版滚动区移到目标。返回详情和一次性quote_id；选择本身不付款。被遮挡目标仍须处理遮挡。 |
| network.purchase | upgrade_id、quote_id | 核对同一窗口、目标、日期、费用、余额、前置、冷却及按钮可达性，调用原版useButton。只在官方解锁事件、扣款和升级/冷却状态一致时verified:true。 |
| network.close | 无 | 官方ModHelper.CloseWildNetwork关闭并取消报价；没有付款的选择可直接取消。 |

入口示例：打开档案箱→对原版名片执行当前`item_activate`动作→`network.phone`→读取电话簿→`network.dial`→等待`[浏览王尔德的服务]`按钮并用`action.execute`选择。不要把菜单打开或`invoked`当作升级成功。

```python
n = b.call('network.select', {'upgrade_id': 'BREWER'})['data']
receipt = b.call('network.purchase', {
    'upgrade_id': 'BREWER', 'quote_id': n['quote_id']})
assert receipt['status'] == 'completed' and receipt['data']['verified']
```

原版付款先用恩惠、不足部分用现金，不提供改变付款顺序的开关。`cost`来自原版GetCost，已经包含本局难度/天赋。`quote`绑定付款前状态，变价、余额或日期变化需重新选择；同一报价在调用原版按钮前被消费。相同request_id取原回执；新request_id重复使用报价会被拒绝。结果未知时核对原request_id、现金/恩惠、库存和升级，不自动再次付款。

`upgrades`仅当前原版标签页已构建的项目，排除原版隐藏定义；选中详情读取原版TMP文字。`cooldown_remaining`是原版当前冷却，`unlocked`是官方本局状态；重复服务用完可能`unlocked:false`而冷却大于零。没有读取隐藏物品真值、NPC预算、未来队列或所有标签。

`permits.firearm_i/ii/iii`来自原版PermitHelper当前玩家权益，表示当前持有的许可，**不等于购买了同名升级**。实际发放仍由原版声望和开店逻辑决定；详情中的声望条件保留为原文，不自动发许可证。许可证、供应商名片、礼包的实物位置用持续库存/XY接口核对；供应商后续实际到店用普通交易查询，不能把后台未来队列当作已发生的效果。

`shop.ledger`新增`network_cash_cost/network_payments`，只记本会话经接口核验的人脉现金支出。恩惠单独列在各付款回执，不当作现金；开发准备和原版额外现金变化仍进入未解释差额。账本不跨读档恢复。

开发准备：`developer.network.prepare {cash,favor}`只修改命名APIbridge-test档的余额（各0..1000000），不改解锁或授予检测知识。`developer.test.checkpoint`只允许命名测试档，调用原版SaveGame并保留现有测试名；供重载验收，不能作为普通玩家任务调用。

复测：主菜单运行`python -m tools.network_acceptance --output .local/新目录`，正常退出后重新启动，再运行同命令加`--reload 实际输出槽号`。两段全部通过才写PASS；重载段再加`--day-effects`会显式准备声望，运行正常许可发放、闭店服务及次日供货验收，通过写DAY-PASS。脚本会改动自己新建的跳过开场测试档。

实现选择：官方MOD-16已覆盖窗口开关、运行时状态和解锁事件；原版已有项目的选择/支付没有独立ModHelper遥控API。适配只读取固定REV12窗口frame/selectedId/currentTab，使用公开WildNetworkSlot、原版标签按钮和useButton回调；没有新增升级定义、Harmony补丁或DLL网络/进程能力。外部研究文件不随运行包分发。

范围限制：目前单一原版基础页通过；其他模组新标签页、满柜台礼包交付和所有升级逐项效果未穷举。跨宿主持久任务属于S5b。
