# S4 停电与0.12.0最终回归（2026-11-16）

S4a-06/08已按声明范围完成。最终运行DLL为249B52D23F17C39EF336CB0E289AA5504A05ED2A7D91D12041AAA589D5C3F86F，manifest为28418DEFCDF0141F34748E3D9F10DD75FC553A5DA88789F539DD09537CFBF314。本机仍VERSION100-REV13 / build26525552，程序集725CB999…；不声明REV14或12月10日迁移通过。

## 独立测试与证据

最终使用286 / APIbridge-test-S4final-1116，跳过开场，新夹具现金30000。原283有POWER_HIJACK，未移除权益或操作该档。证据在`.local/s4-final-regression-20261116`（物理D:/CodexArtifacts/APIbridge/s4-final-regression-20261116）。早期`.local/s4-blackout-regression-20261116`的285保留失败候选，不能作为通过依据。

285冷载发现新游戏回调发生在run/slot赋值前，旧候选保存了空run/-1槽。已修初始化时机并增加codec拒绝；故障档不自动修写，另建286。286在触发停电前已完整保存、退出、冷启动，原版身份、库存签名和记忆恢复通过。

最终官方mod-scan扫描894方法，declared/detected none，7条2026-12-10起files提示保留；见official-scan.json。没有新增网络/进程能力。开发停电入口只在命名测试档、无豁免、无已有事件时调用固定原版StationWideBlackout工厂与ActivateEvent/CheckBlackOutEvent，硬拒绝283；不直接改供电旗标，恢复走正常事件到期与服务。

## 停电与恢复实测

| 场景 | 真实结果 | 主要证据 |
|---|---|---|
| 停电事件 | 原版事件active、affected、转换器blackout均true；夜报明确电力中断 | blackout-start.json / blackout-power.json / blackout-night1-night-report.json |
| 电池制瓶 | 产1个瓶装水（小），电池100→96kJ | battery-bottle-verified.json |
| 转换器制瓶受阻 | 清空输出后调用原版打印按钮，无新物、无扣费 | converter-empty-output-before/after.json / converter-empty-output-blocked.json |
| 停电夜电池打印 | 1份塑料产6瓶，电池100→92kJ | blackout-night1.json / night1-energy.json |
| 停电夜转换器打印 | 服务选中，仍无产物，原料完整保留 | blackout-night1.json / blackout-night2.json |
| 充能器停电 | 两个停电夜98→98→98kJ | night1-energy.json / night2-energy.json |
| 两天到期 | 第3天active=false、blackout=false | night2-power.json |
| 转换器恢复制瓶 | 原版打印产1瓶、现金扣6 | restored-converter-bottle.json |
| 第三个恢复夜 | 转换器打印6瓶、原料消耗；充能器98→100kJ | restored-night3.json / night3-energy.json |

原版isPowerOn是服务状态：此次停电时仍true，CheckBlackOutEvent激活黑暗面板，转换器另查真实事件。按钮可用/未变灰也不能证明有供电。两次初始断言因错误预期字段false、按钮disabled而停止，未重复开启事件；之后以新观察、实际无产物/无扣费及恢复对照验收，保留原失败回执。不能用isPowerOn单独判定有效市电。

## 最终DLL水链

同一真实污染样本：1000mL、90.00% → 正常夜净水99.01%，水990.10mL/化学污染物9.90mL，净水电池100→96kJ。第二晚原版不继续处理这份样本，电量仍96，不能推定必达100%。

集水器首晚收850mL（真实扫描水96.18%），电池100→94；后两晚94→88→82。集水桶始终是原版容器，未靠槽名推断品质。恢复后打印的新瓶经原版注水，再用真实扫描仪测得99.01%、水445.54mL/化学污染物4.45mL；各值仅原版显示精度。见water-before.json、night1-dirty_jug-scan.json、night1-collect_jug-scan.json、night2-water-scan.json、filled-bottle-scan.json。

## 同批S5切点

- 搬运提交前：pending已写盘但尚未发布请求即真正kill宿主；req/dispatch/res均不存在，原实例位置不变。保留pending并显式取消，不重新提交；move-before-dispatch目录。
- 正常保险过夜：dispatch已存在、receipt尚不存在时真正kill宿主（boundary.receipt_present_but_not_read=false）。仅等待并核对原请求；正常天数1→2，保存后真退出冷载，原过夜步骤verify通过，没有第二次睡眠。sleep-after-dispatch目录。
- 原过夜计划的只读后续错误预期充满100，实际98。保留该计划/回执，原睡眠步骤已完成；后续取消并以新只读计划核验98。不能把整个原任务宣称全部completed。见cold-sleep-step-verified.json、followup-cancelled-wrong-charge-expectation.json、fresh-charge98-task.json。

这两组加上284的付款/生产回执后切点，仍不构成AC33三切点×全部业务完整矩阵。

## 财务、清洁与收尾

三晚均选保险、清洁、电力和转换器，费用可支付，夜报确认清洁；无失窃记录。现金30000−289正常夜间总变化−6白天转换器制瓶＝29705。服务差额为整晚子集，未重复扣。现有经营账本尚无白天转换器费用分类，因此ledger.unexplained_cash_delta=-6、cash_reconciled=false，如实保留；6元有本次动作前后实证，不能把账本字段篡改为0。该费用分类可在S6e财务后续补充。

最终286第4天/29705，两个打印输出各6瓶；源原料均耗完，两转换器关，充能器/净水器/集水器电池已卸下入主库存，避免后续过夜继续加工。三只已卸电池100/96/82；制瓶电池96、电池打印机92。打印芯片和产物保留。最终库存、机器、稳定原版ID及水链真退出重载核验见final-verification.json与final-day4-after-cold.json。全部速度1、InstantText=false，最后游戏和验收宿主进程0。

80项宿主测试、22项持久化codec断言通过。原209/210/283哈希及最终安装/ZIP见final-fingerprints.json。本轮未提交、推送或工坊发布。S4闭合仅当前声明的代表范围；全配方穷举、未来版本、S5/S6/S7不据此完成。
