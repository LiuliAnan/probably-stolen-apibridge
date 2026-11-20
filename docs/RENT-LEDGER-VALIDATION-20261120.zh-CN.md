# 0.17.2 普通周租账本专项验收

**2026-11-20 · 100-REV13 · 通过。** 本次只补普通周租的支出归类，没有改动原版价格、扣款、到期规则或付款入口。不重跑 S7 全套，也不回填 0.17.1 的 302 号历史账本。

## 实现

- 房东接受付款后调用原版 `PlayerStore.OnRentPaid()`。REV13 在该方法里直接扣钱包，绕过通用 `ModCash()`。观察器取付款前原版应付总额（含欠租），并用同日精确钱包扣款、欠租清零和收租计数重置验证。无扣款不记；实际发生不匹配扣款时保留未核验记录，不归入租金总额。
- `shop.ledger` 新增正数支出 `rent_cost`，由当前账本中已验证的 `rent_payment` 记录汇总，从 `expected_cash` 减一次。普通周租不归入 `mortgage_cost` 或夜间费用。使用既有交易记录和原版保存链，不需要存档迁移。

## 原版实机

测试档 `APIbridge-test-S7-rent-1120`（306）从 301 显式分叉；已有 0.17.1 账本正常读取，`rent_cost=0`。第 4 天以 985 建立新账本，其后用原版营业、闭店和保险过夜推进，未开发加钱、改租金或跳夜。第 7 天从房东原版选项「支付租金（200）」付款。

| 检查点 | 钱包 / 账本 | 租金 |
|---|---|---|
| 第 7 天付款前 | 943，账本对平 | 本期 200，无欠租，`rent_cost=0` |
| 第 7 天付款后及重复读账 | 743，预期 743，差额 0 | `rent_cost=200`、`mortgage_cost=0`、一条已核验 `rent_payment` |
| 第 8 天正常过夜、保存与冷启动重载 | 730，预期 730，差额 0；`985 − 55 − 200 = 730` | 仍同一条租金记录；下一期 209，剩 6 天，欠租 0 |

首次与冷载后的 session 不同，slot/run/lineage 和账本 ID 相同；夜间周期、交易记录和租金义务一致。97 份旧档 SHA256 不变，仅新建 306；306 冷载前后 SHA256 不变，游戏正常退出，Speed Up 落盘设置未变。欠租合并、无实扣、错误扣额和错误后态是费用夹具断言，不声称全分支实机验收。

## 构建及证据

- 97 项 Python 宿主测试、59 项原版费用断言、51 项持久化编码断言通过。
- 原版 `mod-scan apibridge` 扫描 1,088 个方法，`declared: none`、`detected: none`。构建、安装、扫描和 ZIP 核对同一 DLL。
- DLL SHA256 `B2534E9B56B5010F45B6FD8BF5223C6E26D9E49BB9ED2488568707CE124DCC6A`。
- 本地包 `dist/APIbridge-0.17.2-dev.zip` SHA256 `8BC2AE1B5030B942755CA9BB8C3A091CD64BC0DB97A62F53F4C141DAA0DF873E`。未提交、推送或发布工坊。
- 证据根 `D:/CodexArtifacts/APIbridge/rent-20261120`：`rent/payment-intent.json`、`rent/after-original-payment.json`、`rent/before-cold-reload.json`、`rent/cold-reload-verified.json`、`final-verification.json`、`official-scan.json`、`package-verified.json`。`rent_live.py` 为本次执行脚本；实机动作不可对已归档现场重跑。
