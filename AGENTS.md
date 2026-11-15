# APIbridge 接续

先读本目录 README、STATUS 和 docs/API.zh-CN.md，再查具体模块。独立克隆的环境见docs/REPOSITORY.zh-CN.md；在完整本机框架内工作时，其根框架AGENTS.md同时适用。

- 当前范围：用户要求先完成版本/入口、选择存档、F8/F9 与 Speed Up 控制，并尽量复用旧 bridge 的查询。其余阶段不自动宣称完成。
- 后续已新增水处理完整接口验收、机器间搬运；每次新建测试游戏跳过开场。交互优先使用接口/原版回调，减少按键模拟。0.2.0实际范围与证据见STATUS及水流程报告，不将净水器通过扩大为全机器通过。
- 0.3.0新增普通交易日、单买/批发/需求售卖、入库整理、闭店报告及购买前实体放大镜。准确参数见docs/TRADING-API.zh-CN.md，最终成绩见STATUS与交易验收报告。剧情访客可自行离场，等待原版状态，不能强制送客或盲选剧情选项；不将普通交易通过扩大为特殊交易通过。
- 0.4.0按用户要求实施S0—S2。持续库存感知使用stored_items/stored_containers/storage.layout，窗口关闭、遮挡或未选中页不使自有库存变未知；动作仍要求打开相关窗口及原版可达性。箱子放主存储区，不做箱中套箱；专用容器保持原版类型/标签限制。分堆样本为显式开发物品，不改变普通弹药的堆叠规则。展示柜按原版吸客后在柜台成交，账本使用官方正常睡眠周期现金差额且服务子区间不重复记账。
- 0.5.0实施S5a/S6a/S3a首批，准确接口见docs/TASKS-KNOWLEDGE-API.zh-CN.md。任务只在当前宿主会话内，F10不自动续跑旧任务；超时/未知结果先核对原request_id。知识按确切实例记录，始终是历史证据，不能冒充实时内部值。批发商品可能长期被交易面板覆盖，先关闭面板再等待counter_goods_complete，使用TradeRun.prepare_wholesale；迎客应使用满足条件的同次观察，避免自然离场被误判为队列结束。S6b现由0.6.0承接，不能将首批声明为S3/S5/S6整段完成。
- 原版显示与隐藏真值必须分开。普通物品详情走原版普通提示；禁止导出 state/modifiedState、全部标签、真实估价或内部答案到正常查询。PlayerStore.devMode 开启时，暂停正常观察和动作。
- 所有游戏对象调用在 ApiRuntime.Update 的主线程执行。官方文件助手覆盖当前通信，不向 DLL 加进程启动或网络服务。
- 发生原版调用后异常，回执应为 outcome_unknown；不得报告无副作用，也不得自动重发。保留 dispatch 和 receipt 用于查证。
- Reused中7个文件的可移植来源记录见src/Reused/SOURCE-PROVENANCE.json，本机原始记录为.local/reuse-source.json；允许按新工程要求调整，保留来源说明。旧工程的验收不能替代本项目测试。
- 固定内部入口仅用于当前 REV12 的公共接口缺口，记录准确类型和成员。构建、官方扫描、运行验收分别记录 DLL 哈希。
- 实机变更仅在 APIbridge-test 命名副本中进行。原始 209/210 档哈希与备份路径见 STATUS。保留无关模组与存档。
- 用户要求后续过夜测试启用原版保险；结束营业前核对INSURANCE_SERVICE已选且可支付，保存服务/报告证据。保护期结束后不能继续依赖免盗保护；若失窃，先按报告核对实际缺失，不把丢失样本算成生产消耗。
- 发布前需确认作者署名；当前只有本地开发包，不能把占位署名用于工坊发布。

- 0.6.0新增S6b，参数见docs/NETWORK-API.zh-CN.md；付款只用原版useButton，quote_id消费后不复用，未知结果查原request_id。许可证购买和PermitHelper当前权益分开，后续发放遵循原版声望/开店逻辑。network加入会话任务白名单，开发准备/检查点不允许普通任务。S6c现由0.7.0承接。focus_stamp每帧增长不代表窗口操作前提改变，状态比较忽略它，保留顺序和可达性。

- 0.7.0完成S6c三地点代表闭环，参数见docs/AFTERHOURS-API.zh-CN.md、最终成绩见S6C报告。外出机会在返回时扣除；配给站/垃圾场地面需显式遗弃确认，博士走原版助手运输。出门提醒本地化完成后才提供确认编号；先inspect再确认。报价单次消费、搜索未知结果绝不重投。afterhours进入会话任务白名单，开发样本不进入普通任务。actions屏幕坐标不参与版本比较，身份/可达性及窗口变化仍保留。最终证据只用.local/s6c-20261108/release-validated及release-verification；不要把早期候选当作最终成绩。该轮到S6c结束；当前由下述0.8.0承接。

- 0.8.0新增S3b工具与物品操作，参数见docs/TOOLS-API.zh-CN.md，逐工具覆盖/未测见S3B报告。试纸是历史读数，禁止直接自动匹配实时标签；化学/水质扫描需当前真实面板。X光仅原版黑色轮廓，锁内真实名称和编号不可读取；持续库存从固定根和可见物品二次遍历均须检查锁定状态。普通关闭/遮挡库存仍持续可读。改造体扫描须当前到店customer_id；拆包确认绑定源实例与确切原版委托，quote单次。液体仅原版量具完整转移，amount_ml为核对条件，不是任意设定。最终证据只认.local/s3b-20261108/release-accepted与release-verification；更早候选不替代最终哈希验收。下一项S4a，本轮不自动开始。

- 0.9.0新增S4a，参数见docs/PRODUCTION-API.zh-CN.md、范围见S4A报告。machines.inspect自有库存持续可读，返回原版role/兼容role、整次供电及打印配方谓词；checks_complete:false不是必定成功预测。power.inspect只解析普通电量/转换器当前条件/原版同容器邻接。正常加工用按钮或正常过夜，开发电量和便签不能计作生产。打印输出可能按原版转存，便签形状留下的缝隙须按产物核对。模块会改变实际耗电，不能固定用基础耗电。原版自动保存清名字，仅同一已绑定测试slot+run、名为空时恢复原名，209/210硬拒绝。该轮止于S4a，S4b现由0.10.0承接。

- 0.10.0承接并完成S4b显式范围，参数见docs/AUTOMATION-API.zh-CN.md、范围见S4B报告。料斗使用原版Link/SetFilterList/UI回调/RunAndRecord，夜间实测须正常睡眠；手动run不冒充自动生产。自动售货/售水固定入口走vending.open，槽位power/inventory/core及power/base_water/hq_water/pure_water/core保持原版准入。机内收入不自动计钱包，取款核验后才入账；服务差额是睡眠子区间，不重复加。普通任务允许hoppers/vending，developer.automation.prepare仅绑定命名测试档。281号测试档多种箱子均留主存储，内部持续读取、动作先开箱；原版允许的水源设备组合与箱中套箱分别处理。出料斗实际连接看intake_item_ids。最终证据只认.local/s4b-20261108/release-runtime内首次包含最终DLL哈希扫描之后的回执及release-verification，不混早期候选；下一项S4c，本轮止于S4b。

- GitHub仓库要求保持Private；仅提交本工程源码/宿主/测试/文档/配置示例。保持.local、build、dist、存档和游戏引用程序集不进入Git；开发包使用私有仓库Release附件，不能把本次私有备份当作工坊授权。

- 0.11.0 承接S4c–S4f，参数见docs/S4C-API.zh-CN.md；历史候选与11月13日最终DLL归属见docs/S4CF-VALIDATION-20261113.zh-CN.md，不冒充同一DLL全量重跑。11月14日完成c-06/d-09/f-05，见docs/S4-BOUNDARY-VALIDATION-20261114.zh-CN.md。仍REV13/build26525552、最终C29461CF…，11月14日后续完成S4b-01/02/03四晚保险料斗补验收，见docs/S4-HOPPER-VALIDATION-20261114.zh-CN.md；本轮不重构建/安装/扫描DLL，34项宿主测试通过。料斗轮历史检查点283第26天/26871/307件/95容器完整退出冷启动重载一致、进程0；料斗轮历史证据在.local/s4-hoppers-20261114，最新接续指针见末条。三只进料斗最终断连且allow空列表/on_add/on_move关闭，两只出口没有输入连接；原腰包已清空，药片和种子归成品箱。最高全局2×，对话/队列/到离店1×，InstantText=false，结束全部1×。最终水培种子/水/输出、打印芯片/原料/输出及DNA输入均空闲；RAS喂养保留、自动屠宰关闭。成型原版先耗料且无转存链，宿主finish_checked仅用已拥有确切样本预检，不是事务保证。原209/210不操作，不回放初始化或已完成夜晚。REV14和12月10日控制台/files迁移、S4a/b未勾选项、S5b/S6d仍未完成；只本地交付，不上传或处理别的新分支。

- 11月14日历史接续（已由11月15日条目取代）：S4b-04/05/06完成，见docs/S4-VENDING-VALIDATION-20261114.zh-CN.md。仅使用.local/s4-vending-20261114/progress.json与final-day30-reload-after.json，旧料斗/边界/runtime入口为指针。283第30天/现金26461/324件/103容器，15机器/5断连料斗冷启动重载一致；38项宿主测试，原档/安装/ZIP不变，全部1×、进程0。售货机容量8×4/吸引力20/4kJ，售水机吸引力25/3kJ；永久升级保留，货源/水源/电源和余额均清空，原集水器电池复位。升级走核心耗材items.use；同名品可同时放入，销售选择未知，水槽名不证明品质，必须实际扫描。S4b-07/08仍未完成，不回放本轮初始化或已完成夜晚。

- 11月15日最新接续：11月15日完成S4b-07/08专用容器与生产销售组合：72条槽位准入、四类实际类型拒绝、两件药片生产与净水售卖、两个正常保险夜晚、现金26461＋(-244)＋63＝26280，差额0。42项宿主测试通过；最终283第32天/26280/323件/103容器冷启动一致，全部1×，进程0。仅使用`.local/s4-integration-20261115/progress.json`继续，旧售卖指针保留历史；见[组合报告](docs/S4-INTEGRATION-VALIDATION-20261115.zh-CN.md)与[计划](docs/S4-INTEGRATION-PLAN-20261115.zh-CN.md)。S4只余S4a-01—08。 本轮不改DLL/安装/ZIP；chem原料保留，售卖空闲、五料斗断连。本机版本未变，Steam本轮重试失败，远端精确build未知；REV14/12月10日迁移仍待完成，不回放旧初始化或夜晚。

- 11月15日存储与Git备份：用户已明确授权迁移到D盘并上传Git。当前工程物理位置为 `D:\CodexProjects\APIbridge`，原C盘工程入口为Junction；通信物理位置为 `D:\CodexArtifacts\APIbridge\game-transport`，游戏原通信入口也为Junction。`Bridge`初始化解析物理路径以支持独占临时文件和硬链接。完整框架文档仍从 `C:\Users\liu\Documents\ChatGPT\深空当铺AI\何小鲁框架正式版本` 读取。仅将工程源码/宿主/测试/文档/配置示例同步到既有Private仓库的当前分支，原始证据、存档、build/dist继续留在本机。迁移后42项宿主测试通过；位置与完整性见docs/STORAGE-MIGRATION-20261115.zh-CN.md。
