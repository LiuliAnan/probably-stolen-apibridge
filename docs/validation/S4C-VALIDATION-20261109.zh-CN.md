# S4c 水培与酿酒接续记录

> 本页保留早期只读接入记录。0.11.0 当前实机范围已由 [2026-11-13 验收](S4CF-VALIDATION-20261113.zh-CN.md) 承接，不再以此页的“未完成”作为当前摘要。

日期：2026-11-09（Asia/Shanghai）。分支：`codex/apibridge-s4c`。源码基线0.10.0；本机游戏VERSION100-Rev13。**本记录确认编译、官方扫描和模块初始化检查；S4c 生产实机验收未完成。**

## 本轮完成

- 源码目录定义中确认 `hydroponic` 由 `MachineHydroponic.Hydroponic()` 创建、`wine_rack` 由 `MachineWineRack.AgeWell()` 创建；这只证明本目标版本存在这些目录入口，不证明已在当前存档取得设备或其生产时序。
- `machines.catalog` 加入上述两项，明确返回 `native_cycle_unverified_inspection_only` / `native_aging_cycle_unverified_inspection_only`。复用既有 `machines.inspect` 读取通用原版库存和当前可见面板，不调用生产周期。
- 确认已有 `tools.genetics` 可读取原版基因扫描仪开启时确切种子的遗传词条；它不是植物分析仪或成熟度/健康检测。
- 补充 API 边界、候选工具未确认项和后续真实验收要求，见[S4c API 接入](../api/S4C-API.zh-CN.md)。
- 本轮 DLL 编译成功，SHA-256：`5465591038812462594BD33BEDC679FE062BF0269E531A93E7CAD91E78E46B78`；manifest SHA-256：`15DEC5605BFDBA68B5FDF33419BA488F15AA2F0357E0D91D283CEFFB2B4ACC31`。build 与 dist 中 DLL 哈希一致。
- 宿主单元测试最终重跑 **25/25 通过**。第一次与编译并行运行时，1 项 HTTP socket 用例报连接重置；隔离重跑和顺序全量重跑均通过。
- 使用 REV13 当前 `Assembly-CSharp.dll`（SHA-256 `725CB999D019DFF1FF31BED353C7F9BB8D81A7605A15DE1F80F5A3A6CF7B1D05`）重新完整编译成功。构建产物 SHA-256 `5465591038812462594BD33BEDC679FE062BF0269E531A93E7CAD91E78E46B78`，与游戏已加载/已安装候选一致。
- 在游戏中执行只读 `mod-scan apibridge`：扫描807个方法，清单覆盖当前检测到的能力，fingerprint `11d0331b4f049a3d3f3965c87c7495b63eea8df8165e1d87ab1a246b269a7c77`。扫描器另报告从 **2026-12-10** 起计数的7个文件访问点，标为该日期前不计入；本次扫描未拒绝模组。
- 游戏桥接确认 `game_version=VERSION 100-Rev13`，`capabilities.list`与 `mod-scan` 返回成功。首次只读检查时尚无载入存档；随后使用原版 `saves.new_test` 创建 `APIbridge-test-S4c-20261109`（槽位282），回执验证 `skip_intro=true`、`verified=true`。后续 S4c 查询均在此新档中执行。
- 本机 `.local/settings.json` 的构建指纹已更新至 REV13 当前程序集哈希，避免标准构建继续按旧 REV12 哈希误拒绝；配置仍在忽略目录，不进入 Git。

## 本轮未执行 / 待验收

- 本轮仅创建并使用槽位282命名测试档；未载入或修改任何既有存档。测试档被开发夹具写入设备/材料；未推进游戏日期。
- 未从空设备开始种植或收获，未启动发酵/陈化，未进行正常睡眠周期、失败恢复、保险核对或真实退出重载。
- 已确认植物分析仪实际存在并读取其普通提示；未实际操作该工具。未确认发酵容器/配方、酒架/催陈器实物、作物与酿酒原料控制及周期。
- S4c 生产运行回执尚无；官方扫描已完成，宿主25项测试通过。未核对保险或重载。
- S4c-01、S4c-02 仅完成部分目录/库存/普通提示核对，尚不满足完整覆盖条件；S4c-03—13及S4-X03/X04/X05/X08/X11/X12/X14 的相关运行验收仍未通过/未验证。不要从0.10.0旧版S4a/b结果推算通过。

## 2026-11-09 兼容性与只读运行检查

- 安装路径为 `E:\SteamLibrary\steamapps\common\Probably Stolen\Mods\APIbridge`；安装前备份在 `.local/install-backup-20261109-110431-331`。当前已安装 DLL 与 REV13 重建产物哈希一致。
- 完整构建针对运行时 `Assembly-CSharp.dll` SHA-256 `725CB999D019DFF1FF31BED353C7F9BB8D81A7605A15DE1F80F5A3A6CF7B1D05` 成功；`mod-scan` 已对该确切 DLL 完成。构建、dist、已安装 DLL 同为 `5465591038812462594BD33BEDC679FE062BF0269E531A93E7CAD91E78E46B78`。
- 用户已在游戏中自行处理匿名数据分享弹窗。桥接在线并回报 APIbridge 初始化；首次检查处于 `save_slot=null`、`ready=false`，后续原版新档流程成功载入槽位282（`ready=true`）。
- 不能通过游戏窗口截图确定界面：Computer Use 返回的目标窗口截图实际是 Codex 桌面。本轮没有在该错误画面上点击或输入。只读 `mod-scan apibridge` 返回807个方法及 `manifest covers everything detected`；扫描器列出2026-12-10起才计数的7处文件访问调用，不影响本次扫描结论。
- 槽位282中只读 `state.query items` 初始返回18件，运行开发菜单中的原版“Spawn Hydroponic Kit”后返回31件；新增库存包括水培系统、植物分析仪、营养果/种子、孢子、营养片、瓶装水及《水培农业手册》。该开发夹具只用于建立测试样本，不计作正常生产。
- `machines.catalog` 实际返回 `hydroponic` 与 `wine_rack`，两者仍标记为未验证周期/只读检查。`machines.inspect` 对确切水培系统实例成功返回普通原版提示、6类已知槽位（power/module/water/seed/output/note）和完整库存成员；示例设备提示显示生长进度 `8/18`、需要 `6/天` 能量，配套二型电池当前普通提示为 `226/250kJ`。`window_open=false`、`controls=[]`，故这次只证明关闭状态持续库存/提示读取，不证明操作控制可用或进度已由本模组推进。
- 植物分析仪的普通原版提示确认其用于分析植物生长状况；但 `tools.catalog` 没有植物分析仪路由，本轮没有实际使用分析仪。种子遗传、植物分析、成熟度/健康检测尚未验收。测试档当前库存快照未见酒架、发酵容器或催陈器，酒类链路未开始。
- 游戏窗口状态捕获仍错误地呈现 Codex 桌面窗口；本轮没有据此操作 UI。仅通过 APIbridge/原版回调创建命名测试档及只读查询；没有推进日期或运行生产周期。
- S4c 的种植控制、投入/收获、缺料/故障恢复、发酵、陈化、水链联产、保险、跨夜和真实退出重载仍未通过。先取得酒架/酿造设备并补齐可验证的原版操作路径，再继续后续验收。

## 后续接续

继续使用 `APIbridge-test-S4c-20261109`（槽位282）。先从开发夹具确认样本与窗口可操作性，补上植物分析仪的真实操作路由，并取得发酵/陈化设备；再选择实际支持的种子与酿酒配方。所有植物/水/酒质属性仅采用实际工具或原版显示。正常跨夜前核对保险已选且可支付。分别保留生产前后库存/电量/水样读数、正常夜间报告、真实退出重载状态和最终构建/扫描证据。未知动作结果按原 `request_id` 核对，不重投。
