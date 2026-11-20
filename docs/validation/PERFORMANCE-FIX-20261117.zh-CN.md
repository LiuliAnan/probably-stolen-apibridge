# APIbridge 0.15.1 性能修复

2026-11-17，本机 VERSION 100-REV13 / build26525552。用户反馈不加载 APIbridge 时正常、加载后严重低帧，本轮只处理性能及受影响的查询/传输边界。S6业务仍未验收。

## 结论与对照

同一290命名测试档、相同冷载画面、全五项1倍、InstantText=false、前台、垂直同步1。每段约22秒，FPS按1000/平均Unity帧间隔计算，属于本机场景对照，不是所有场景的帧率保证。

| 指标 | 旧逻辑（仅加入耗时统计） | 0.15.1持续宿主观察 | 0.15.1无人查询 |
|---|---:|---:|---:|
| 平均帧间隔 | 22.059 ms | 8.577 ms | 6.948 ms |
| 平均FPS | 45.3 | 116.6 | 143.9 |
| 最长帧间隔 | 701.405 ms | 138.892 ms | 17.605 ms |
| 状态发布平均耗时 | 294.251 ms | 113.509 ms | 1.914 ms（缓存心跳） |
| 全量采集次数 | 43 | 37 | 0 |
| 实际射线检测 | 39795 | 4216 | 0 |
| 全组合落位探测 | 12384 | 0 | 0 |
| 全历史目录扫描 | 2次，平均390.140 ms | 0 | 0 |

旧逻辑没有宿主查询仍采集；新逻辑持续观察段每0.25秒读取宿主state以维持观察租约。新发布周期从完成采集起计时，并合并同帧采集，所以采集次数不同；改进并非单纯调低频率，单次完整发布也从294降到114 ms。持续完整观察仍有约0.1秒的同步主线程采集尖峰，本轮没有将其宣称为零卡顿。手动游玩、无消费者时已回到约144 FPS。

旧测量DLL `06E8D6DD0EA58F02C040A8E424051D752F7E193FFBBD6E7C1A4A771A2AF399B0`；除轻量计数与performance接口外保持原采集逻辑。原0.15.0候选DLL和修改前代码单独备份。最终0.15.1 DLL `6C131335D2ADD7E054BBC459AC638E8653C2A3C51FF12052A2D491D7AAFADABA`，manifest `6566DA97252EDD18B2571729FC957E69E5A70367807AB9FB642E9660CBAF029A`。

## 修复内容

- 将轻量心跳与全量观察分开。宿主读取state续约3秒观察租约；无人观察、F11/bridge.stop、bridge_enabled=false均停止后台全量采集。心跳继续，缓存投影保留真实的projection_observed_at_ms；宿主在返回闲置投影前等待新鲜观察。
- 删除周期采集的物品×容器落位试算；inventory.admission明确为空且admission_complete=false。通过storage.accepts或items.move.preview查询确切一对。通用item_to_*是候选动作，附admission_checked=false，执行时仍重新检查原版容量、准入和可达性，确认原版变更前才标记派发边界。
- 单次同步采集共用TreeNode/TMP发现、可见性、矩形、屏幕点与同坐标射线。缓存由using/finally释放，不跨帧，也不用于实际动作校验。跳过没有可调用动作的装饰Pixel节点。
- 用结构比较取代全投影克隆和字符串指纹；仍只忽略原有last_effect、窗口focus_stamp及动作屏幕坐标。库存数量、token、窗口锁、顺序和可达性继续影响state_version。
- 默认关闭legacy_request_scan。官方ListModDataFiles会递归枚举并排序整个历史目录，Take(32)发生在其后，无法避免阻塞。新客户端每0.5秒重新提示同一个持久request_id，补偿并发或丢失的提示；原请求、dispatch和receipt路径/去重规则均保留。可显式开启旧客户端恢复扫描；大型目录可能重新带来卡顿。没有删除任何历史证据。
- 活跃异步验证最多每0.1秒检查一次；同帧不重复完整采集。action.execute和machines.control在版本比较前重新观察。
- 增加有界performance.inspect/reset统计；每帧只记录数值，查询统计时才排序。租约损坏/过期/跨session不授权采集；Windows读取期间替换冲突可识别同会话有效租约并短暂重试。

官方路径：继续使用ModHook生命周期、GetConfig和ModHelper的模组独立数据文件助手；没有新增Harmony、通用反射入口、网络监听或DLL内进程启动。参考框架MOD-01/08/09与固定官方指南。此次不更新游戏或官方兼容基线。

## 验证与边界

97项Python测试、51项真实持久化codec断言、23项SaveAccess边界断言、40项真实结构比较断言通过。新增覆盖丢提示后原字节提示重发、观察唤醒、跨session、禁用桥接拒绝、Windows共享冲突及新session立即续约。

最终DLL官方mod-scan：956方法，declared/detected none。原有7条2026-12-10起files提示保留，不声明已适配该日期之后规则。

实机通过：四客户端并发查询、storage.accepts单对查询、过期动作版本拒绝、普通物品提示动作、完整库存签名和现金不变；观察租约过期后22秒零采集/零射线/零历史扫描；bridge.stop后6秒零采集，resume不自动恢复任务；闲置后首次Bridge.state确实等待新观察。bridge_enabled=false的主线程路径与客户端拒绝有代码/单元验证，本轮未另做配置开关的实机矩阵。

本轮开始时游戏已经退出、APIbridge被用户停用。通过原版界面重新启用后正常重启。290写盘状态是第44天/23909/313件/134容器；此前暂停记录中front四件入会物品在进入本轮前已未保留至冷载，未重放入会、生成物品、排顾客或鉴定。不能继续用旧暂停scope/customer/物品ID。OPEN冷载的门/前柜展示问题仍未修复，shop.recover_open_ui仍待后续。

收尾：恢复全五项1倍、InstantText=false，正常退出。九保护档及290相对本轮入口文件哈希核对；保存结果在final-verification.json。无买卖、搬运、睡眠、存档重写、提交、推送或工坊发布。0.15.1沿用0.15.0尚未验收的S6接口，不把性能验收扩大为S6验收。

## 证据与使用

物理证据目录：`D:/CodexArtifacts/APIbridge/performance-20261117`。重点：baseline-idle.json、final-observing.json、final-idle.json、final-stopped.json、official-scan.json、final-concurrent.json、final-stale-action.json、final-wake.json、final-before/after.json、final-verification.json及原request_id回执。fixed-*属于中间候选，最终以final-*和上述DLL为准。

本机已安装0.15.1；重新启动游戏即可。宿主使用本仓库更新后的host/client.py；直接读取state.json的自定义客户端须识别observation_mode/projection_live/projection_observed_at_ms，并使用新Bridge或发送显式state.query。旧客户端无提示或提示丢失的恢复可启用legacy_request_scan，优先升级客户端。原有未知结果仍按同request_id核对，不能用新编号重派发。
