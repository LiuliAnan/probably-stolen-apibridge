# S6 剩余业务实机验收（2026-11-19）

本轮完成 S6 的剩余验收项，最终本地开发版为 0.17.1，安装版游戏为 100-REV13。原始证据、原版操作前置与回执目录为 `D:/CodexArtifacts/APIbridge/s6-remaining-20261119`。实机以独立测试副本进行，过夜均核对原版保险已选且可支付，五个速度均为 1×，InstantText 为 false。开发准备与原版产生的业务结果分别记在证据中。

## 借出与回访

在 0.16.0 的 293 档使用原版 Customer Viewer 安排第 8 天的**借款邀约**，用原版按钮借出 250。六个保险夜晚后，第 14 天开店前现金 640，低于原版按揭 930。开店后原版安排乔治奥回访，原话表示连本带利偿还，钱包实收 1,000。随后按原版按钮支付 930，按揭 11→10 周，最终现金 710，账本对平。证据 `loan-disbursed.json`、`loan-natural-due-before-open.json`、`loan-natural-early-return.json`、`loan-293-early-repay-mortgage-saved.json`。

常规满期分支在 0.17.0 使用 297 独立档。第 8 天经原版邀约借出 2,500，三期各 930 的按揭均如期支付，经历 26 个有保险的原版夜晚。第 34 天原版自行安排回访，现金从 3,859 增至 13,859，实收 10,000，借还净额 +7,500，账本差额 0。证据 `clock-loan-disbursed.json`、`clock-day-*-mortgage-paid.json`、`clock-original-maturity-verified.json`。

## 鉴定与职级

| 实际等级和物品 | 实机结果 | 证据 |
|---|---|---|
| 鉴定师（等级 1），肋明治 | 查原版指南及放大镜图样，取消旧报价后重新检查并以 530 提交，原版给付 135。另一个样本以 0 提交，原版明确拒绝，现金不变 | `ribwich-native-guide.json`、`ribwich-native-paid.json`、`ribwich-native-refused.json` |
| 高级鉴定师（等级 2），等离子燃料匣 | 游戏内指南 7 页。独立样本以 90 提交，原版接受并支付 78，等级进度 0%→4%。两笔不同样本的高估被拒，收费 0 | `fuel-native-guide.json`、`fuel-submitted-*.json`、`rank-fixture-appraisal-rank-*.json` |
| 鉴定大师（等级 3），仿生机械手 | 依可见样式与 4 页指南以 195 提交，原版接受并支付 148。库存可见大师认证证书，游戏原生职级状态为满级 | `hand-master-native-guide.json`、`master-native-validated.json` |

等级 2 和等级 3 由游戏开发命令预置，用来验收各档实际规则。自然入会、达标和首次晋升已在 292 档验收，详见[自然晋升报告](S6-NATURAL-APPRAISAL-20261119.zh-CN.md)。所有估价以原版可见指南、物品与反馈核对。

## 市场委托与恢复

0.17.0 新增 `marketplace.inspect/open/close/quote/deliver/cancel`，详见[接口](../api/S6-SPECIAL-API.zh-CN.md)。294 档通过原版人脉消费 250 恩惠解锁后，用原版按钮完成两笔委托。

| 委托 | 原版结果 |
|---|---|
| 房东特供 | 需求 5 件，缺货时原版按钮不可提交。备货后的原报价取消后失效。新报价交付确切的 5 件废金属，实收 69。相同请求 ID 取回原回执，新请求重复提交被拒 |
| 伦警官的轻食能量棒委托 | 实交 4 件，实收 136。正式宿主进程在持久化回执后退出，游戏保存并正常退出。重启后明确重绑，任务保持暂停，恢复后只验证原请求。原回执保持一笔，现金与账本一致 |
| 给乔治奥的卫生纸 | 原版自然出现，第 21 天剩七天，第 27 天剩一天，第 28 天从原版市场列表消失。全程未交付 |

证据 `market-insufficient.json`、`marketplace-delivery-validated.json`、`marketplace-task-cut.json`、`marketplace-task-rebound.json`、`marketplace-task-cold-completed.json`、`market-natural-day-21.json` 至 `market-natural-day-28.json`。第 21 天的冷载账本中市场收入 205、鉴定收入 361、现金 10,566，差额 0。最终 0.17.1 再冷载 294，确认第 28 天现金 10,277、两笔原交付仍各记一次、到期委托仍消失，见 `marketplace-294-day28-cold-0171.json`。定制柜台订单的既有代表性交付与重复保护见[S4f 验收](S4CF-VALIDATION-20261113.zh-CN.md)。

## 健康与治安

- Computer Use 从原版开局选中唯一的“麻醉品成瘾”特质，正常难度、跳过开场，生成 295 测试源。实际使用道具在其命名副本 296 上执行。奥克莫吸注射器消耗，原版显示戒断症状减轻，成瘾状态仍真。赛纳普斯注射器消耗，原版显示“你的麻醉品成瘾已被治愈！”，成瘾状态变假。冷载 296 后仍为假。证据 `health-native-starting-slot.json`、`health-pink_alt_injector-native-effect.json`、`health-black_injector-native-effect.json`、`health-cold-verified.json`。
- 294 通过原版 Customer Viewer 安排治安警官。对话显示罪证遗失，警告后离开，钱包未扣款。第 28 天冷载后，原版反馈箱显示治安部声望为 −20.00/200。证据 `security-evidence-gone-native.json`、`appraisal-294-security-cold-reputation.json`。
- 298 通过原版完整开发面板安排例行盘查。干净库存获放行，原版提示声望增加。一次中等情节仅没收一件物品并出具报告，钱包保持 550。另一个样本走实际罚款，钱包 550→425，报告写明没收、罚款 125 和声望下降。证据 `inspection-cleared-native-result.json`、`inspection-seizure-native-result.json`、`inspection-fine-native-result.json`。
- 299 在原版剧情开发面板载入治安新闻模板，从游戏内报纸读取“腐败指控波及治安部高层”和原版反腐调查正文。此项覆盖公开剧情消息的读取。证据 `security-investigation-article-observation.json`。
- 最终 0.17.1 在 300 档复验真实罚款，`shop.ledger.inspection_fine_cost=125`，预期与实际钱包均为 425，差额 0。原版检查报告通过 `business.inspect`、`documents.inspect` 和 `documents.control` 查看及关闭。冷载后重开原回执仍可读取，账本只有一笔罚款。早期构建中 298/299 的未分类差额保留作历史；新分类从新发生的原版结算开始。证据 `inspection-verified-fine-ledger.json`、`inspection-300-cold-verified.json`。
- 验收边界涵盖按揭资金不足和常规满期两种借贷自动回访、三类估价物和实际四个职级、市场委托交付与到期、健康缓解及治愈、实际治安盘查和公开调查消息。更高级职级的自然晋升、治安终局和所有分支组合仍有单独覆盖空间；S7、性能、架构和后续游戏版本兼容继续沿用原安排。

## 构建与存档

- 最终 0.17.1 DLL SHA256 `8357BDA5D838E99631AF61D985218748FF111C1D4E010338FFBF7A689FBC1038`。manifest SHA256 `0F4F739C7F4812B79972093ABBC927511933F2B8B44F7E949BEBA13C7AD00679`。本机安装、dist 和开发 ZIP 的两文件逐字节一致。包为 `dist/APIbridge-0.17.1-dev.zip`，SHA256 `D28AE0DED826061E7985D273220C8260CAA861A20D3B9EAEFAE98FCCEA9651A6`。
- 最终官方游戏扫描 1,084 个方法，declared 和 detected 均为 none。保留七条既有的后续 files 迁移提示。97 项 Python 测试、44 项原版费用边界断言通过。证据 `official-scan-0171-final.json`、`package-0171-verification.json`。
- 初次低资金回访归 0.16.0，鉴定、两笔市场委托及常规满期归 0.17.0。0.17.1 最终实机覆盖检查报告原版控件与罚款、冷载及 294 的委托过期和历史记账回归。候选与最终构建分别留档。
- 游戏已正常退出，全程过夜 39 晚均用原版保险。84 份原先存在的存档指纹逐一一致，新建文件编号 293—300，295 为健康场景的原版开局源。临时完整开发面板标记已清理。见 `original-save-fingerprints-verified.json`、`final-normal-speed.json`、`inspection-marker-cleaned.json`。
