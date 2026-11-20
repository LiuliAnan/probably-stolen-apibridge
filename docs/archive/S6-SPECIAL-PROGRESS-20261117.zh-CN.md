# S6特殊业务与S5边界：暂停接续记录

2026-11-17 11:36（Asia/Shanghai），用户明确要求暂停。**本批尚未验收交付；游戏保持运行，不能直接退出/重载/过夜。** 不继续业务、构建、安装或测试，等待用户明确恢复。

工程 `D:\CodexProjects\APIbridge`，分支 `codex/apibridge-s4c`。所有既有修改保留，无提交、推送或工坊发布。物理证据 `D:\CodexArtifacts\APIbridge\s6-special-20261117`，本批尚未建立 `.local` Junction。

## 当前现场与持久化区别

- 新测试档 **290 / APIbridge-test-S6special-1117**，288原版复制后显式fork。第44天、现金23909、自有317件；受保护209/210/283/284/285/286/287/288/289九档入口SHA在暂停时全部一致。
- 当前run `484a20c2-725f-455f-8bb1-a52188a6ce22`；290 lineage `e60932bccd504568b4d1a16145f99d9d`。`progress.json`仅本轮重绑后的aliases用于当前进程，不能跨重载直接复用。
- 当前顾客 `customer:-1604890788`，APPRAISAL_SERVICE、已到场且已完成介绍，队列0；已生成四只非自有机械手，尚未执行任何鉴定报价/提交/取消。
- 原版委员会入会已扣85（23994→23909），发放鉴定服务便条、机械手指南、放大镜和初级证书。**四件仍在front，未入库；原版SaveGame不保存front。** `guild-checkpoint.json`不能证明这四件已写入游戏存档；本轮暂停快照亦仅为证据，不是可直接载入的游戏存档。
- 四件当前实例尾号469/470/471/472，scope `deeb91a465594eb0808e4dee4a97f585`，front容器尾号337，stock尾号8，back尾号338。以`paused-live-state.json`为准。
- 暂停时游戏进程1（当时PID41016），验收Python宿主进程0。游戏未按暂停菜单冻结，只停止本次开发任务。

## 已实现的0.15.0候选

- `trade.appraisal.inspect/quote/submit/cancel`：绑定当前顾客、实例、放大镜真实面板和原版估价按钮；单次quote；明确整数估价；原版回调与实际现金/物品后态核对。未调用隐藏正确答案函数。**编译通过，尚未实机验收。**
- `developer.trade.enqueue kind=appraisal`采用原版随机顾客factory；委员会入会通过原版CustomerViewer队列及真实对话完成，不改职级/答案。
- `business.inspect`扩展租金/按揭/权益及当前可见声望、通知、文档；租金倒数使用`GetRentDayCounter`，calendar计数另列。AC49跨周、AC50健康改变尚未完成。
- 账本加入已核验appraisal交易的`appraisal_fees_income`；未改历史转换器6费用差额，尚未实际收取鉴定费。
- 修复`DeveloperAccess.UiAction`原版筛选同步销毁并重建窗口后的旧root遍历：先解析唯一控件及Action，再派发，不在callback后遍历旧root。旧unknown原请求`78c4c7553b1f42ef8127524b870b3757`已核对仅筛选生效、未排队，未重发；修复后筛选/Queue next正常。
- 最后已安装候选DLL SHA256 `6E64F7FAC9E1BCB15C92C606FEC5BF5D7F264C46193757C61E9C6866BC14EC82`，manifest `2746C70B1A1E73CAF9A0A91ED96B6B67F44A20888F3993D0131E2783380F95E3`。`build/build-record.json`生成时间11:15；官方扫描归属见`repaired-official-scan.json`。初候选5977edea…的`official-scan.json`不是最后DLL。
- 90 Python测试、51 codec和23加载边界断言已通过，Python测试早于最后DeveloperAccess修复；不能说最后候选已完成全部回归。尚未最终ZIP、版本summary或新功能冷载验收。0.14历史S5代表范围验收仍有效。

## 新发现：OPEN冷载展示未恢复

原版`EmporiumEntry.Start`不分已加载状态就隐藏front，`StoreShutterButton`初值`isClosed=true`。存档恢复storeState=OPEN后，逻辑营业而前柜/卷帘门展示仍关闭。**不能直接调用整段OpenShutter**：它会重新生成客户、日报/许可/奖励等开店副作用。

为保留现场，本轮通过原版F8控制台、computer-use技能手工执行过以下明确操作；这些没有加入普通API白名单：

1. `set-active "Node FrontInvWindow" true`：仅GameObject active不足以恢复PixelWindow逻辑可见状态。
2. `call-instance EmporiumEntry ShowFrontArea Single`：front窗口逻辑变为open，但仍被`other_ui`遮挡。
3. `call-instance StoreShutterButton ToggleShutterDoor Single`：卷帘门画面已打开，当前顾客及四件自有物品/四只机械手都已肉眼可见。**API仍判front不可达，不能据画面声称修复完成。** 最可能还缺原版OpenShutter末尾coroutine的`blockerMaskObject.gameObject.SetActive(false)`，需恢复后核查，不能先假定。

操作后现金23909、日期44、顾客同一、队列0。`native-open-ui-restored.json`取名不表示接口可达已恢复；之后原计划检查front自有goods数量时断言失败，**发生在第一件move之前**，没有搬走四件。`appraisal-customer.json`是在这次脚本中写出的当前快照，里面仍无front goods；不要当成成功鉴定证据。`guild-items-secured.json`、`front-secured-state.json`不存在，物品未收妥。

用户已要求把指令/恢复操作放进MOD接口。已承诺添加受限`shop.recover_open_ui`，只在IN_STORE、营业中、无开闭店动画/剧情锁时恢复原版纯展示，固定读取`isClosed`做幂等判断，并返回现金、天数、顾客、队列及实物签名前后核对。**此接口在暂停时尚未实现，现有DLL不可调用。** 不添加通用任意方法反射入口。当前DLL不能直接热替换，必须先安全保管front物品；不要为了安装先退出丢失物品。

定向源码在证据根`source`。`StoreTransferButton.OnClick`原版会在front逻辑可见且有物品时尝试将全部front物品移到back，否则将自有柜台物品收进库存；此处只记录线索，本轮没有点击/执行它。另有原版固定`EmporiumEntry.TransferOwnedItemFrontToInv`，没有执行。恢复后按可达性和容量选择安全保管路径，不能直接隐藏强搬或重复生成代替原物。

## 一倍速与帧数

用户反馈低帧后暂停业务，重新`speed.set`：global/dialogue/queue/arrive/leave全部1，InstantText=false。前后`speed.get`均为全1、`actual_time_scale=1`，证据`fps-speed-reset.json`。前台且停止测试查询后两次截图均约30 FPS，未看到调速改善，尚未做性能归因或修复。后续保持1倍；不要称低帧由加速造成。

## 恢复后的待办顺序

1. 用户明确恢复后先确认仍是本现场，四件还在，速度全1。若游戏已退出，不直接载入并假称四件保留；先据存档/证据说明缺失，不能自动重放入会或补生成。
2. 安全收妥front四件，解决遮挡并实现受限`shop.recover_open_ui`；核对仅展示改变、重复调用幂等，无钱日队列/物品变化。保管后才原版保存、正常退出安装和重启；新心跳后载入前仍显式全1倍。
3. 真读指南/证书与放大镜显示，鉴定取消、非法输入/错客户/错quote执行前拒绝、原版0估价拒绝、基于可见证据的合理估价成功、收费和反馈纸条、quote重复消费拒绝。收妥每件新的自有纸条。
4. 实际鉴定费账本核对及该新副作用的S5 receipt落盘/Task未记账、原版保存冷载/显式rebind仍paused/另resume仅verify代表。保留原请求，未知结果不重派发。
5. 余力再做按揭/特殊交换及健康可见状态；最终回归、保护SHA、准确扫描归属、ZIP、文档交付。实机Demo/repair、REV14和12月10日迁移仍未验收，不扩大承诺。

**严禁重跑**`bootstrap.py`、`reload-after-repair.py`、`guild-join.py`、`appraisal-prepare.py`，或任何旧矩阵、旧付款/夜晚/升级/已完成journal。后者超时仍已排出当前鉴定顾客，不能重排。当前`phase=paused-s6-appraisal-live-front-unsecured`。

暂停只读证据：`paused-live-state.json`、`pause-verification.json`、`paused-protected-fingerprints.json`。没有最终PASS，本批不声称完成AC51或整段S6/S5扩展。
