# 架构与维护边界

APIbridge 不是自动模型服务，也不直接改写游戏存档文件。游戏运行时、可选 Python 宿主、实机测试工具是不同层，发布范围与测试责任应分别记录。

| 层 | 主入口 | 职责 |
|---|---|---|
| 游戏内生命周期和调度 | [`ModEntry`](../src/ModEntry.cs)、[`ApiRuntime`](../src/ApiRuntime.cs) | 挂载原版生命周期、轮询本地请求、发布心跳、在 Unity 主线程执行观察和原版动作 |
| 探测与原版业务适配 | [`PlayerSurface`](../src/Reused/PlayerSurface.cs)、[`UiCapture`](../src/UiCapture.cs)、[`src/`](../src/) 各原版适配器 | 生成投影与动作表，保留原版可见性、可达性、落位、业务前提及回执后态验证 |
| 本地传输和宿主 | [`client`](../host/client.py)、[`server`](../host/server.py) | 客户端使用游戏本地 ModData；HTTP 可选，仅回环监听，不负责远程认证 |
| 持久化和恢复 | [`RunMemory`](../src/RunMemory.cs)、[`journal`](../host/journal.py)、[`tasks`](../host/tasks.py)、[`rebinding`](../host/rebinding.py) | 游戏记录随原版保存；宿主日志与游戏存档分离。恢复需校验会话、档位、局、目标及原回执 |

## 查询与动作走不同路径

- `heartbeat()` 只读心跳；`state()` 在需要时续完整观察租约。完整观察重新生成可操作快照，普通 `state.query` 默认走完整路径；`capture=light` 仅采 `finance/run/shop`，不续完整租约，也没有可用于执行的版本。
- 客户端创建 `req-<id>.json`，用 `inbox.json` 提醒游戏；游戏在调用原版前写 `dispatch-<id>.json`，最后写 `res-<id>.json`。相同 ID 不能更换操作参数；已有派发但缺回执时不能盲重试。
- 当前可见对象与持续可读的自有库存是不同数据域。关闭窗口不等于库存消失，能查库存也不等于能搬动。动作要重新验证状态版本和当前原版可达性，不能用历史观察、隐藏值或轻查询替代。

## 维护审查结论

- **本地信任边界：**文件入口和 HTTP 均面向本机可信进程。回环地址、Host 检查与请求 ID 不构成用户认证；不要做端口转发、挂远程代理或把 ModData 共享给不受信任的进程。
- **模块重构：**Unity 调度和任务恢复是高风险集中点。此次整理合并了重复的 C# 测试启动器，并区分现行指南、专题、历史。没有为了目录整齐重排游戏动作处理或改写已验收 DLL。
- **后续性能：**0.17.4 已定位并减少 UI 发现；继续细分库存与窗口后再选择小范围优化，不降频或弱化动作校验。见[实测](PERFORMANCE-P2-VALIDATION-20261120.zh-CN.md)。
- **验证边界：**CI 覆盖宿主与文档，不能替代 Unity 编译、原版扫描和指定存档上的验收。真实游戏兼容性以程序集指纹、DLL 哈希和证据链为准。
