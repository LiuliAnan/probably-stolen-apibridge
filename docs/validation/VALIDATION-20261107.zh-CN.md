# APIbridge 0.1.0 本轮验证

日期：2026-11-07，Asia/Shanghai。仅声明下列实测范围，完整工具鉴定与经营流程仍待后续阶段。

## 构建身份

游戏 `VERSION 100-REV12 / 0.46D`，Steam build `26496118`；Unity 运行时 `2021.3.45f2`。本地编译器来自已安装 Unity 编辑器，引用的是实际游戏程序集，并未把它们复制进运行包。

游戏 Assembly-CSharp.dll SHA256：`D9ABC029F6B390619C31175DF5735901AEC6DC071C35C50CE5B3FDF92E3EDE46`。

最终 APIbridge.dll SHA256：`167427E3213EB4870F2F47BAABC89F2FDD46BCCAFDA5F816C7D21815BC63A372`；manifest SHA256：`5F7E9911EC9242B83213B48D86B3A3271062FF1145A8FA341226A768A580FE56`。

当前 DLL 已编译无警告，通过原版加载器启用；官方 mod-scan 扫描353方法、declared none、detected none、manifest covers everything detected。证据：构建记录（本机 `build/build-record.json`）、扫描回执（本机 `.local/runtime-0.1.0-final/smoke/scan.json`）。这是当前扫描器的检测结果，不代替功能测试。

## 入口与原版能力

复用官方 IMod、生命周期Hook、ModConfig、ModLog、ModHelper独立数据文件与开发按钮扩展。IPC使用文件，DLL无网络监听、进程启动或任意成员调用。

REV12 的公开载档API能打开列表，但没有选择指定槽位的公开方法，因此固定调用 `LoadGameUI.OnLoadClicked(int,string,string)`，保留原版完整性、版本与语言判断；确认提示也使用固定原版回调。开发窗口通过固定 `CustomUIManager.windowsById` 跟踪；旧窗口模块保留两个固定chrome字段。未将内部成员名作为调用参数开放。

F8直接调用QuantumConsoleProcessor。F9枚举原版Button并调用onClick；图标使用原版IPointerClickHandler。当前支持范围和参数见 [API](../API.zh-CN.md)。

## 实机结果

回归脚本为 `python -m tools.runtime_smoke --test-slot 211`，实际结果：PASS（本机 `.local/runtime-0.1.0-final/smoke/PASS.txt`）。完整回执位于同目录。

| 场景 | 观察到的结果 |
|---|---|
| 选择存档 | 原版复制210→211，名称APIbridge-test-20261107；载档列表可开关；载入请求与实际槽位均为211；无效槽位拒绝 |
| F8 | help原版结果；首轮还验证user-commands与paper-list；当前DLL扫描结果如上 |
| F9 | 30个main/7个modding按钮；Add 500 Credit把550变1050；重复读取同request_id没有二次加钱 |
| 指定样本 | 在原版生成器输入bottled_water；由当前控件id调用图标左键回调；普通查询由12变13个物品；新增水瓶提示显示0ml/750ml和普通显示估值 |
| 普通物品查询 | 区分同名实例；读取数量、格形、容器/窗口与普通提示；未导出全标签/隐藏真实值；正常身份随Dev Mode切换重建 |
| 正常动作补测 | 新水瓶库存→柜台→库存；两次均completed并核对实际实例、数量和容器成员变化，见normal-move-back/stock.json |
| 正常资源 | finance/run/shop/items/containers/windows/texts/actions均有实际查询结果 |
| 开发隔离 | 开发窗口中bottled_water内部ID和Add 500 Credit未进入普通观察；原版Dev Mode开时普通投影暂停、物品详情拒绝；关闭后恢复 |
| 过期引用 | 过期item_token与expected_state_version在调用前拒绝 |
| 停止接管 | 首轮F11使stopped=true、实际timeScale恢复1，动作请求被拒绝；F10恢复。最终修订未改动该分支 |

本轮使用3个已安装工坊模组：Speed Up1.0.7、Smart Inventory Arrange3.17.47-mono.1、No Hint Start1.0.0。原始209/210档没有载入做修改；原版复制会更新saves_index并保留新211测试档。

## 加速与恢复

通过 `ModConfig.Find("nicokobo.speed-up")` 读取并修改该模组已注册配置；不改动其DLL。全局范围0.5..10，对话1..32，进离店1..8。

| 设置 | 真实秒 | Unity缩放秒 | 实测倍率 |
|---|---:|---:|---:|
| 全局1 | 2.0117 | 2.0416 | 1.0149 |
| 全局4 | 3.0209 | 12.1666 | 4.0275 |
| 恢复原值 | 2.0067 | 2.0347 | 1.0140 |

4倍配置同时设置对话8、队列4、进离店4、即时文字开启；测试结束逐项核对9个原配置值，均已恢复。全局11拒绝。倍率证据为measure1/measure4/restored-measure；这只证明Unity缩放时钟，并不说明所有使用独立计时的系统等倍率。

## 通信、备份和退出

8项Python测试全部通过：测试输出（本机 `.local/runtime-0.1.0-final/python-tests.txt`）。覆盖同ID并发竞争不可覆盖请求、请求/dispatch/结果冲突、超时后不重新提交、已有dispatch不重放、过期心跳、非法路径ID、部分写入结果、HTTP本机请求与外域来源拒绝。

备份目录 `.local/pretest-20261107-165452`，包含原始存档/索引及当时相关根目录设置文件和哈希。最终原始209/210档的SHA256与备份前相同，见 原档核对（本机 `.local/runtime-0.1.0-final/original-save-integrity.json`）。测试副本保留。最终speed状态为实际1倍、GlobalSpeedEnabled=false、原配置恢复；正常application.quit后游戏进程已退出，见验证记录。

首轮 `.local/runtime-0.1.0` 与当前DLL哈希不同，保留作开发过程证据。最终构建、官方扫描和完整回归都以 `.local/runtime-0.1.0-final` 为准。

## 尚未验证/实现

同语言同版本存档没有触发确认提示，saves.confirm分支未实测。损坏档与旧版本迁移未测。F8适配28命令，F9其余按钮业务未逐项执行，返回invoked不能当作完成。

普通Tooltip复用已经完成，但独立外观词条映射、水质工具检测记录绑定、工具消耗、跨档知识恢复、多步任务队列与完整经营流程尚未完成。开发生成样本不会计作正常工具鉴定成绩。当前测试不支持“全部原bridge信息与功能均已迁移”的结论。
