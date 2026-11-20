# S6b 人脉与解锁验收 · 2026-11-08

APIbridge **0.6.0** 已完成 **AC47 的原版基础页代表流程**，本地安装及最终版本实机验收通过。下一段为 S6c 夜间采购 / AC48。接口参数见[人脉API](../api/NETWORK-API.zh-CN.md)，未穷举范围见本文末尾。

## 最终构建与证据

| 项目 | 本轮结果 |
|---|---|
| 游戏 | VERSION100-REV12 / 0.46D，本地 Steam build26496118 |
| 游戏程序集 SHA256 | `D9ABC029F6B390619C31175DF5735901AEC6DC071C35C50CE5B3FDF92E3EDE46` |
| APIbridge.dll SHA256 | `0133F176F4299833BC4267683FD62CD544C28FBD5A059CF0F9252824135A7248` |
| manifest SHA256 | `0D6F98094DAA73AE884FCA9AEB64B03BD5BA2E73520C6DE3301A638B34CBEB60` |
| 构建、dist、安装 | DLL及manifest分别相同；安装目录仅这两个文件 |
| 官方自身扫描 | 597个方法，declared none、detected none，manifest覆盖全部检测能力；扫描明确包含最终DLL哈希 |
| 宿主测试 | `python -m unittest discover -s tests -v`：21项通过 |
| 实机存档 | 新建266号 `APIbridge-test-S6b-accept-1108-114946`，跳过开场 |
| 最终回执 | 按request_id去重201条：completed154、invoked20、rejected23、accepted2、returned2；无未知结果或本地化协议status |

最终材料：

- .local/s6b-20261108/release-accepted（本机 `.local/s6b-20261108/release-accepted`）：本轮最终DLL的请求、回执、状态和PASS / DAY-PASS。
- verification.json（本机 `.local/s6b-20261108/release-verification/verification.json`）：哈希、扫描、回执统计、原档、速度和进程核对。
- tests.txt（本机 `.local/s6b-20261108/release-verification/tests.txt`）：本轮宿主测试命令及结果。
- [network_acceptance.py](../../tools/network_acceptance.py)：可复用的准备、重载及跨天验收脚本。

此前candidate、final-*、verification目录保留为研究和早期候选记录，**不能替代本次最终哈希的成绩**。其中较早候选发现过通用反射扫描能力、滚动坐标及电话status字段问题；最终实现已修正并重新完成实机流程。0.5.0基线源码和文档保留于`.local/s6b-20261108/baseline`。

## AC47 实际覆盖

| 验收项 | 实际结果 |
|---|---|
| 原版入口 | 打开档案箱，激活其中已有的王尔德名片；打开电话、拨号并选择当前显示的服务对话。未生成替代名片。重复拨号在通话中拒绝。 |
| 项目与信息 | 当前基础页49项；读取选中原文、前置条件、费用、恩惠、现金、已解锁状态与冷却。查询只投影原版当前构建页面。 |
| 前置与资金 | 未购买I时购买II拒绝；现金和恩惠均为0时拒绝；选择后余额1000变1001，原报价拒绝并要求重选。 |
| 取消与重复 | 选择后关闭窗口取消报价；重开后旧报价拒绝。相同request_id返回同一付款回执；新请求复用已消费报价拒绝；已解锁项目重买拒绝。 |
| 三类支付 | BREWER恩惠100+现金100混合支付；CHEMIST和MINER各恩惠250；许可及服务/供应商使用现金。付款均收到官方解锁事件并核对余额。 |
| 冷却服务 | EVIDENCE_REMOVAL现金500；使用后显示14天冷却、后续价格600，冷却期再次购买拒绝。 |
| 礼包与名片 | 退休农夫水培礼包实际落柜台，含设备、说明、种子、营养液和水；供应商名片到货，以库存实例核对。 |
| 保存与重载 | 原版SaveGame测试检查点后正常退出、重启并加载266号命名测试档；70件库存的名称、数量、格形姿态签名一致；7项一次性升级保留，冷却保留，重买拒绝，无重复奖励或扣款。 |
| 许可证权益 | 购买后当前I/II权益仍为false；显式用F9准备声望后，正常开店使I/II变true，III仍false。未直接调用许可发放方法。 |
| 闭店服务 | 正常完成首日来客队列，关闭店铺、使用睡袋；勾选BUY_REFERAL，再通过原版按钮结束营业。次日原版报告确认已引荐买家。 |
| 后续供应商 | 正常进入第2日并开店；退休农夫自然到店，当前可售商品包含种子。无读取未来队列或强制生成该访客。 |
| 会话任务与隔离 | 实际network.select任务完成；bridge.stop时普通查询拒绝；DevMode开启时人脉查询/动作、开发余额准备和测试检查点共7类请求拒绝，关闭后恢复。 |

实机业务动作均走接口和原版回调；桌面工具仅用于游戏启动/退出环节。资金及声望准备均为显式开发测试准备，不计作自然经营获取。跨天验收以送客完成自然队列，未声称完成一日购销全回归。

## 扣款、账本与跨天核对

混合支付单独保存于`mixed-payment-receipt.json`：BREWER现金1000→900、恩惠100→0，官方事件和升级状态一致。相同request_id读取同一回执，没有再次调用付款按钮。

随后显式准备现金10000、恩惠500并新开账本。CHEMIST/MINER共用恩惠500；现金购买GUN_PERMIT_I 300、GUN_PERMIT_II 600、RETIRED_FARMER 350、BUY_REFERAL 200、EVIDENCE_REMOVAL 500，合计1950，现金10000→8050，未解释差额0。BREWER属于此前单独区间，不重复并入本区间。

重载后另开跨天账本，正常夜间结算现金8050→8035，`nightly_cycle_delta=-15`、未解释差额0。原版服务勾选信息及报告用于证明买家推荐和电费处理；本次`OnHandlingNightlyServices`子区间差额为0，扣款已发生于该子区间前，不能把它说成服务免费，也不能再次叠加到夜间周期总额。

对应材料：`summary.json`、`day-ledger.json`、`service-enabled.json`、`normal-night-report.json`、`permits-before-open.json`、`permits-after-open.json`、`farmer-native-supply.json`和两日customers记录。

23条预期拒绝覆盖通话占用、前置不足、资金不足、失效报价、余额变化、已解锁、冷却、玩家停止与DevMode隔离；具体原因及数量见最终verification.json。拒绝是保护条件的验收结果。

## 实现与测试边界

官方MOD-16覆盖窗口开关、状态与`OnNetworkUpgradeUnlocked`事件；已有升级的选择和付款缺少独立遥控方法，因此在REV12使用固定窗口字段和原版WildNetworkSlot、标签按钮、useButton回调。没有直接调用Unlock，没有新增Harmony补丁。DLL通信仍使用官方自身ModData文件，不增加网络服务或进程启动。

状态比较仅排除悬停时逐帧变化的`windows.entries[].focus_stamp`，保留窗口顺序与可达性。电话原文状态改用`status_text`，避免原文“就绪”成为协议status；最终201条回执全部使用协议状态值。

新增两项宿主回归覆盖：人脉付款超时只查原request_id且不再次发送；报价被人工操作改变时在付款前暂停。全部21项测试通过。任务、账本和鉴定历史仍为会话范围，保存重载通过证明原版升级与物品持久状态，不代表跨宿主持久任务完成。

本轮未穷举其他模组标签页、所有升级效果、满库存礼包落位或14天冷却全周期；没有重跑0.4.0的完整存储/姿态/展示柜套件，也没有重跑0.5.0全部交易、水处理和热键套件。许可证当前权益可查询，完整声望与治安机制仍属S6e。

## 环境恢复与下一段

原209/210存档SHA256与基线一致：

- 209：`7DFEA6C4EAA45E92EFCD49882F56543C6398FB9E5CFD172265EC4F9B685CEE80`
- 210：`5B902684ECD30DAC1B9F88191004E8DDBA6169AE739483BE0BB1F230C4119CCF`

Speed Up恢复为本轮开始时的配置，9项配置完全相同，实际时间倍率为1、无待恢复设置；保留原有SpeedMultiplier4及顾客动画倍率3配置，不将所有配置强改为1。游戏正常退出后进程数为0。无关模组保留，作者仍为开发占位，未发布工坊。

正常过夜可能清除测试档自定义名称；后续加载必须先核对实际列表，只能基于已知测试档重命名副本，继续保护原档。

下一段S6c / AC48：背包选择→合法外出→配给站食品券兑换与博士商店现金采购→返回→物品入库；分别核对营业、日期、解锁、容量与物品遗留提示，垃圾场风险分支单列。
