# APIbridge

APIbridge 是 *Probably Stolen* 的本机开发模组。它把原版界面、库存、经营和任务状态整理成结构化查询，并用原版控件执行支持的操作。游戏内 DLL 使用本地文件通信；Python 宿主可选，默认不启动网络服务、不接模型，也不需要第三方 Python 库。

**当前源码版本：0.17.8 本地候选。** [新增买断结局、产权费用和营业许可权益观察](docs/validation/CASH-BUYOUT-VALIDATION-20261123.zh-CN.md)。0.17.7 的 [库存整理已改为调用游戏原版功能，并保留自选开局、初始特性和难度](docs/api/START-STORAGE-API.zh-CN.md)；0.17.5 的接水和排液也保留。适用本机游戏 **100-REV13**。候选分支为 `codex/mcp-buyout-observation`，基线为 `codex/apibridge-0.17.7-mod`，不包含 MCP、路线 Agent 或外部知识库；实测范围见[当前状态](STATUS.md)。

## 快速开始

1. 退出游戏并备份旧模组目录。使用独立安装包时，核对 SHA-256 后将其中的 `APIbridge/` 放入游戏目录的 `Mods/`；也可以按[开发环境](docs/REPOSITORY.zh-CN.md)从源码构建。安装与运行 Mod 不需要 Python；下方 Python 命令仅供调用本机 API 时选用。
2. 启动游戏并启用模组。使用普通游戏模式加载存档；不要为查询开启原版开发模式。先从查询开始，动作测试只使用明确命名的测试副本。
3. 从**仓库根目录**用 Python 3.10 或以上确认连接：

   ```powershell
   python -X utf8 -m host.client capabilities.list
   python -X utf8 -c "from host.client import Bridge; print(Bridge().query_light('finance'))"
   ```

   `query_light()` 仅支持 `finance`、`run`、`shop`，不生成可用于动作的版本。需要可操作快照时用 `Bridge().state()`；涉及钱物或任务时先读[接口契约](docs/API.zh-CN.md)。

默认通信位置是 `%USERPROFILE%\AppData\LocalLow\Questing Goose Studio\Probably Stolen\ModData\apibridge`。需要本机 HTTP 接口时另开终端运行 `python -m host.server`，只在 `127.0.0.1:18766` 监听；不要映射到外网。`F11` 停止新动作，`F10` 恢复，但不会自动重跑旧任务。

## 从哪里继续读

| 需要 | 入口 |
|---|---|
| 请求、回执、动作版本、快捷键 | [API 总表](docs/API.zh-CN.md) |
| 库存、交易、生产、人脉、恢复等专题 | [文档导航](docs/README.md) |
| 依赖、构建、测试和开发包 | [仓库与开发环境](docs/REPOSITORY.zh-CN.md) |
| 模组、宿主、协议、存档的分层和边界 | [架构说明](docs/ARCHITECTURE.zh-CN.md) |
| 接自来水、排液及复跑方法 | [0.17.5 水龙头与排水口验收](docs/validation/PLUMBING-VALIDATION-20261120.zh-CN.md) |
| 0.17.4 性能实测数据和复跑方法 | [性能 P2 验收](docs/PERFORMANCE-P2-VALIDATION-20261120.zh-CN.md) |

仓库只维护源码、工具、文档和精简验收摘要。本机配置、存档、原始回执、日志、游戏程序集与生成目录不进入 Git。私有开发包不是工坊发布版。
