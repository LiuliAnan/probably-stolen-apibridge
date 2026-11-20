# S6特殊业务接口（0.17.1 / REV13）

市场委托增量见[S6收尾报告](../validation/S6-REMAINING-VALIDATION-20261119.zh-CN.md)。既有验收范围和候选归属见[S6d/e报告](../validation/S6-DE-VALIDATION-20261117.zh-CN.md)。普通查询只读原版可见内容、已确认自有库存及玩家当前权益，不调用隐藏估值或未来奖励/调查答案。以下operation可用于普通Task；developer准备仍隔离。

## 营业展示与文档

| operation | args | 契约 |
|---|---|---|
| shop.recover_open_ui | 无 | 仅IN_STORE/OPEN、无开闭店动画/剧情锁时，恢复前柜/门/遮罩；返回before/after钱日顾客队列及实物签名、changed/verified/business_reopened=false；重复幂等 |
| documents.inspect | 无 | 当前已打开原版文档的document_id、current_page、page_count（未知可null）、visible_texts及实际可达导航controls |
| documents.control | document_id、control_id、expected_page（整数） | 按inspect返回的当前control调用原版close/flip_left/flip_right；错页/关闭/遮挡拒绝，结果核验实际翻页或关闭 |
| business.inspect | 无 | 扩展当前按揭/租金/产权、原版声望页/通知、实际许可证、所选开局健康条件、当前文档文字与地下清单文字。打开检查报告时返回 `documents.security_report_texts` |

原版检查报告是一页文档，可从 `documents.inspect` 读取并使用当前 Close 控件关闭。普通纸条可能仅出现在`state.texts`、`business.inspect.documents.paper_texts`及其当前关闭按钮，而不在documents.entries；entries为空不表示纸条不可读。地下清单的物品图示不被伪造成文字或隐藏匹配结果。`credit_loan.actionable_obligation_verified=false`：REV13遗留GetLoan/PaidLoan为空，记录值不证明活动借款。

恢复展示不执行整段开店回调，不生成顾客/奖励。业务动画/其他事件自然改变世界时，签名不符会保留异常/unknown，先核对不盲重试。

## 鉴定

先收妥自有柜台物，再接当前APPRAISAL_SERVICE访客，用真实放大镜检查其物品，阅读对应已打开指南后提供明确估价。

| operation | args | 返回/前置 |
|---|---|---|
| trade.appraisal.inspect | 无 | 当前真实放大镜与鉴定面板、item/customer、已显示估价/texts、可见检测证据、当前有效quote；不读隐藏正确答案 |
| trade.appraisal.quote | customer_id、item_id，可选item_token | 当前非自有柜台物与实际检测面板、原版可达提交按钮；返回quote_id与钱/日/职级/显示估价等premise |
| trade.appraisal.submit | 上述上下文、quote_id、estimate整数0..10000000 | 单次消费quote，写原版输入并调用原按钮；原版拒绝也可completed/outcome=native_refused且收费0；否则按现金、物品与真实反馈核验 |
| trade.appraisal.cancel | customer_id、item_id、quote_id，可选item_token | 绑定当前有效quote后关闭检测面板；不提交、不收费、不销毁物品 |

换人/换物/改钱/改面板会使报价失效；已派发异常须查原request_id，不重新提交。成功后需另读原版鉴定纸条/证书普通提示并把自有纸条入库，front不随原版存档保存。普通提示的显示估值不等于隐藏正确价值。原版晋升用当前对白选择；开发排晋升访客不表示自然进度达到100%。

## 易货、议价和剧情选择

| operation | args | 契约 |
|---|---|---|
| trade.barter.inspect | 无 | 当前原版易货面板与公开terms、premise、仍有效的quote |
| trade.barter.quote | customer_id | 当前已介绍BARTER访客，前柜仅可见非自有奖励、后柜仅自有投入；返回单次quote |
| trade.barter.select | customer_id、direction=previous/next | 调原版选择器；使旧quote失效，新offer须重新报价 |
| trade.barter.submit | customer_id、quote_id | 原版决定匹配后柜投入；返回received/given/retained实例、业务完成与现金不变核验；保留物需另收 |
| trade.barter.cancel | customer_id、quote_id | 关闭面板并作废quote；exchange_submitted=false，后柜物保留，另行取回 |

易货的given按此次确切实物进入原版sold容器核验，不能只读OWNED标记，也不扫描隐藏已售档案。取消/选择不是普通买卖。

议价图标由当前actions提供`打开/关闭议价`，用`action.execute(action_id,expected_state_version)`；议价面板的明确数字输入与接受按钮同样从本次actions获取。对质只提交真实工具已检测的问题，不读取隐藏成功/离店概率。窗口移动或关闭后重新query。

按揭、借出与还款、晋升通过当前原版对白/合同按钮操作，不暴露任意反射或任意命令为普通接口。`action.execute`必须带本次观察`expected_state_version`，invoked只表示回调已派发，剧情后续钱物还须核对。无法识别的新承诺停下来，不当普通买卖成交。

## 市场委托

先按原版人脉解锁市场委托，再通过店内电脑查看。界面打开后等待原版按钮就绪。报价以当前可见的委托和原版会选中交付的确切自有实例为准。

| operation | args | 返回/前置 |
|---|---|---|
| marketplace.open / marketplace.close | 无 | 打开或关闭原版店内电脑。关闭时作废未提交的报价 |
| marketplace.inspect | 无 | 返回当前可见原版委托、所需数量、期限、奖励和可达性。界面关闭时无行 |
| marketplace.quote | row_id | 仅对未到期且能交付的原版行报价。返回单次 quote_id，premise 含日期、现金、条件及确切实例 |
| marketplace.deliver | row_id、quote_id | 原版按钮结算。逐项核对委托消失、实例移出自有库存和确切现金增量。若核验不齐则 outcome_unknown，按原 request_id 核对 |
| marketplace.cancel | row_id、quote_id | 作废报价，委托仍属于原版市场列表 |

新报价取代旧报价。跨日、换行、钱物或条件变化后重新观察和报价。重启后已有交付回执可显式重绑后验证，旧报价不跨会话。开发用 `developer.marketplace.prepare` 仅在已解锁的命名测试档安排原版固定模板，普通任务不能调用。

## 收支记录与恢复

盘查罚款的分类来自原版罚款对白的实际结束回调和同次钱包差额。回调未扣款时无罚款条目，账本保留未归类的其他现金变化与既有历史。

`shop.ledger`新增已核验`appraisal_fees_income`、`daytime_converter_cost`、`mortgage_cost`、`georgio_loan_cash_delta`、`appraisal_promotion_cost`、`marketplace_income`、`inspection_fine_cost`；Georgio借出为负、回收为正。各transaction保存mode、price、cash_before/after、day/source。仅确切钱包变化和当前结算上下文符合时记账，其他变化继续unexplained；不补写历史。

0.17.2 后续补充：`rent_cost` 只计已核验的原版普通周租实付（`mode=rent_payment`），与按揭和夜间费用分开。不回填 0.17.1 历史租金；未支付和仅累计欠租不计支出。详见[周租验收](../RENT-LEDGER-VALIDATION-20261120.zh-CN.md)。

转换器仅记录自有设备白天成功Supply，夜间由官方正常睡眠现金差额覆盖，避免重复。按揭记录真实首付和周数减少的首期支付。剧情费用需当前已到店DIALOGUE访客、活动原版对白与确切金额；不能使用交易介绍旗标代替剧情时序。

记忆随原版ModData下一次正常保存提交，返回disk_commit_verified=false不能直接当落盘。恢复原请求只reconcile，显式rebind保持暂停，另resume只验证后态；见[任务API](TASKS-KNOWLEDGE-API.zh-CN.md)。本批完成目录禁止重跑；历史unknown和地下第2轮错误UI谓词保持原状。
