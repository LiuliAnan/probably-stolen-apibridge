# APIbridge

本机工程已迁至 `D:\CodexProjects\APIbridge`，接口通信位于 `D:\CodexArtifacts\APIbridge\game-transport`；原 C 盘入口保留目录连接。位置、完整性与兼容性记录见[存储迁移](docs/STORAGE-MIGRATION-20261115.zh-CN.md)。

11月15日完成S4b-07/08专用容器与生产销售组合：72条槽位准入、四类实际类型拒绝、两件药片生产与净水售卖、两个正常保险夜晚、现金26461＋(-244)＋63＝26280，差额0。42项宿主测试通过；最终283第32天/26280/323件/103容器冷启动一致，全部1×，进程0。仅使用`.local/s4-integration-20261115/progress.json`继续，旧售卖指针保留历史；见[组合报告](docs/S4-INTEGRATION-VALIDATION-20261115.zh-CN.md)与[计划](docs/S4-INTEGRATION-PLAN-20261115.zh-CN.md)。S4只余S4a-01—08。

0.11.0 在本机 VERSION 100-REV13 / Steam build 26525552 完成 S4c–S4f 主要代表闭环和最终保存重载；本地开发包为 dist/APIbridge-0.11.0-dev.zip。水培/酿酒、化学制剂、养殖与 DNA、枪械制作及现场订单的真实结果和未覆盖边界见 [本轮验收](docs/S4CF-VALIDATION-20261113.zh-CN.md)，逐项进度见 [S4 TODO](docs/S4-TODO.zh-CN.md)。恢复前已核对 [游戏更新](docs/UPDATE-CHECK-20261113.zh-CN.md)；REV14 与 12 月 10 日控制台/files 迁移仍未验收。

11月14日历史批次完成S4b-04/05/06售卖补验收：两次扩容和吸引力升级、三水槽/水源实际准入、三档实扫水、四晚保险正常周期及账目核对；38项宿主测试通过。当轮283第30天、现金26461、324件/103容器，15台机器和5只断连料斗真正退出冷启动重载一致，全部1×，游戏已正常退出。见[售卖报告](docs/S4-VENDING-VALIDATION-20261114.zh-CN.md)与[已执行计划](docs/S4-VENDING-PLAN-20261114.zh-CN.md)。该轮入口`.local/s4-vending-20261114/progress.json`已改为11月15日最新接续的指针。

面向本机测试和后续 AI 的游戏桥接模组。当前分支 codex/apibridge-s4c；只在 283 / APIbridge-test-S4cf-1109 测试，原 209/210 不动，不处理其他新分支。全局测试最高 2×，对话/队列/到离店 1×，即时文字关闭。当前构建与历史交付范围见 [STATUS](STATUS.md)，参数见 [API](docs/API.zh-CN.md)。作者仍为开发占位；本轮按用户授权将源码、宿主、测试和文档同步到既有 Private GitHub 仓库，0.11.0 开发包保留本地。

后续开发顺序和逐段通过条件见[剩余任务与分段验收](docs/REMAINING-ROADMAP.zh-CN.md)。

独立仓库的目录、环境配置和构建方式见[仓库与开发环境](docs/REPOSITORY.zh-CN.md)。首次克隆请将`config/settings.example.json`复制为`.local/settings.json`并修改本机路径；此前 0.10.0 开发包在私有 GitHub Release；当前 0.11.0 开发包保留本地，源码和验收文档按本轮授权同步至私有分支。原始测试证据保留在开发机，仓库收录[精简验收摘要](docs/validation/0.10.0-summary.json)。

0.10.0新增S4b料斗转运与夜间售货/售水：原版连接、筛选、保留数量、顺序和事件触发，机器余额及实际取款分开核算。按用途使用普通/扩建/化学储藏区、机器区、工具箱、啤酒箱与腰包，实测箱间转运、关闭后读取和容量恢复。参数见[自动转运API](docs/AUTOMATION-API.zh-CN.md)，范围见[S4b报告](docs/S4B-VALIDATION-20261108.zh-CN.md)。0.11.0 扩展水培/酒、化学、养殖和 DNA；机器当前控件、化学配方、植物分析与枪匠订单接口见 [S4c–S4f API](docs/S4C-API.zh-CN.md)。

0.9.0新增S4a能源与基础生产：机器槽位与当前条件、普通电池电量、转换器与阵列邻接查询，配合原版搬运、控制和正常过夜。九类设备、代表配方及异常恢复按[S4a报告](docs/S4A-VALIDATION-20261108.zh-CN.md)声明；参数见[生产API](docs/PRODUCTION-API.zh-CN.md)。测试结束营业前启用保险并核对费用；水质仍使用实际工具。

0.8.0新增S3b工具与物品操作：试纸、化学光谱仪、X光轮廓、基因扫描开关、当前顾客改造体扫描，以及原版拆包确认、维修扩容、模组提取装卸、量具转液和贴标。参数见[工具与物品API](docs/TOOLS-API.zh-CN.md)，逐项实机范围见[S3b报告](docs/S3B-VALIDATION-20261108.zh-CN.md)。

0.7.0完成S6c夜间三地点：背包/地图/出门确认、配给站票券兑换和七类商品、博士现金采购与材料收购及自动运输、垃圾场搜索/风险结果/装包/废料遗弃；三晚正常结算、任务/开发隔离及存档重载已验证。详见[夜间API](docs/AFTERHOURS-API.zh-CN.md)和[S6c验收报告](docs/S6C-VALIDATION-20261108.zh-CN.md)。

0.6.0新增S6b人脉与解锁：原版名片/电话入口、当前升级及前置/冷却、一次性报价与恩惠优先付款、礼包及许可权益查询、服务和供应商效果核对。详见[人脉API](docs/NETWORK-API.zh-CN.md)及[验收报告](docs/S6B-VALIDATION-20261108.zh-CN.md)。S6c现由0.7.0完成三地点代表闭环。

0.5.0实施Wiki计划的首批S5a/S6a/S3a：会话任务按实际迎送客/对话/商品可见性条件等待，提供进度、停止和显式恢复；经营查询读取当前需求、报价明细、日历与闭店服务；实际工具检测后按具体物品保存会话历史。详见[任务与鉴定历史API](docs/TASKS-KNOWLEDGE-API.zh-CN.md)。后续按当前路线继续工具鉴定和逐批机器；[Wiki候选清单](docs/WIKI-REVIEW-20261108.zh-CN.md)。

已复用旧 bridge 的 7 个模块，提供当前可见物品、容器、窗口、文字、普通物品提示和财务/进度/店铺信息。新实现提供存档选择、F8 命令、F9 原版控件以及已安装 Speed Up 模组的配置控制。普通查询不使用视觉模型。

0.4.0 增加持续库存感知、结构化格子坐标和文本 XY 图。`stored_items/stored_containers/storage.layout` 可随时读取自有库存，关闭窗口、遮挡或未选中页面不使内容变未知；移动时打开相关库存并遵循原版准入。箱子放主存储区，不做箱中套箱；材料夹、机器区和工具/机器槽按各自原版标签和类型限制判断。`storage.accepts` 提供具体物品准入查询，`items.move.preview` 提供动作预检。

0.4.0 同时增加展示柜上架、撤回、补货与会话账本。展示柜按原版陈列吸引自然顾客，实际成交仍在柜台；账本记录接口成交、正常睡眠周期现金差额和未解释差额。采购→整理→陈列→自然吸客成交→补货→闭店核算已完整验收。

0.2.0 增加原版工具使用、精确格子搬运及旋转镜像、水质扫描绑定、机器槽位和原版控件适配。新建测试游戏统一勾选“跳过开场”；关店、睡袋与结算直接调用原版回调。游戏内交互优先使用接口，水处理验收全程不发送鼠标或键盘输入。

游戏内 DLL 只通过官方 ModHelper 读写自己的数据目录。Python 客户端在游戏外提交请求；可选 HTTP 宿主单独启动，不由 DLL 启动。运行包只有 `APIbridge.dll` 与 `manifest.xml`。

0.3.0 增加普通单买、需求售卖、原版整批批发、开店迎客送客、闭店报告和购买前实体放大镜检查。商品入库与精确整理继续使用 `items.move`；查看[交易与放大镜接口](docs/TRADING-API.zh-CN.md)。报告只读取当前激活的原版界面，交易账本仅含本会话经接口执行的成交。

## 本机使用

1. 启动游戏，在模组管理中启用 APIbridge，正常重启。开发功能需要游戏原有 `dev.txt`，并在模组配置中启用开发测试。
2. 在本工程目录运行 `python -m host.client capabilities.list` 和 `python -m host.client saves.list`。
3. 用下面的 Python 接口传递参数，避免 PowerShell 对 JSON 引号的处理差异。

```python
from host.client import Bridge
b = Bridge()
print(b.call('saves.list'))
print(b.call('saves.load', {'slot_id': 211}))  # 先核对实际列表
print(b.call('state.query', {'resource': 'items'}))
print(b.call('developer.f9.catalog'))
print(b.call('speed.set', {'global': 2, 'dialogue': 1, 'queue': 1, 'arrive': 1, 'leave': 1, 'instant_text': False}))
print(b.call('speed.measure', {'seconds': 3}))
print(b.call('speed.restore'))
```

F11 停止请求并恢复本轮加速设置，F10 恢复请求处理；旧任务还须显式`task.resume()`并重新核对。也可使用`bridge.stop/resume`。F8/F9 测试可修改当前游戏；回归脚本只接受名称以 `APIbridge-test` 开头的测试副本。

可选启动 `python -m host.server`，仅监听 `127.0.0.1:18766`。提供 `GET /health`、`GET /state`、`GET /result/<request_id>`、`POST /call`及任务创建/进度/停止恢复接口`/tasks`。不配置或调用任何模型。

## 开发与验证

本机配置在 `.local/settings.json`，构建执行 `tools/build.ps1`；游戏关闭后执行 `tools/install-local.ps1` 安装。脚本核对游戏程序集与构建文件SHA256；不分发引用的游戏程序集，已有自身安装先备份。

```powershell
& .\tools\build.ps1
python -m unittest discover -s tests -v
# 游戏在主菜单，211 必须是已命名的测试副本：
python -m tools.runtime_smoke --test-slot 211
```

回归脚本实际测试载档、F8/F9、加钱去重、生成瓶装水、查询、Dev Mode 隔离、1 倍/4 倍测量与恢复。会改变测试副本中的运行状态。测试后需正常退出游戏；脚本异常时不会自动重发未知结果的请求。

水处理回归：游戏在主菜单且开发功能启用时，执行 `python -m tools.water_acceptance run`。脚本新建 APIbridge-test 命名存档，准备污染水及设备，逐步扫描、过滤、紫外线处理、加药、供电过夜、装瓶复测，再检查两台净水器之间直接搬运，最后恢复加速设置。每个请求和回执写入 `.local/water-acceptance-时间/`；仅全部成功后写 PASS。已知执行前的 stale_state 拒绝会重新观察后选动作，结果未知则停止。

交易日回归：主菜单执行 `python -m tools.trade_acceptance`。脚本新建跳过开场的命名测试档，以开发接口准备资金、顾客和样本，然后通过原版接口完成购买前鉴定、单买、批发、整理、需求售卖、全天队列、闭店及正常过夜，恢复加速；全部通过才写 PASS。测试准备不计作自然经营成绩。

S1/S2回归分别执行 `python -m tools.storage_acceptance --output .local/new-storage-run` 与 `python -m tools.retail_acceptance --output .local/new-retail-run`。每个脚本单独从主菜单运行，证据目录使用新名称；结束后正常退出再启动下一流程。

首批1倍速回归：主菜单执行`python -m tools.next_stage_acceptance --new --output .local/new-next-run`，包含食品券/香烟购买前鉴定、水样历史、停止/接管、单买/批发/需求售卖、服务切换与正常过夜。真实热键验收另用`tools.hotkey_acceptance`配合实际F11/F10，业务动作仍全程走接口。

工具覆盖以S3b逐工具表为准；其他工具变体、全类型机器、特殊交易和跨档任务恢复仍按S3—S7开发。当前检测需要对应实际工具及有效原版面板；`knowledge.read`可在关闭面板后读取历史，始终标记为过去结果，混液、加工、夜间处理等变化后待复测。持续库存感知不自动揭示内部属性。会话任务与历史不跨宿主/游戏投影重建恢复。
