# 文档导航

新读者先看[快速开始](../README.md)、[当前状态](../STATUS.md)和 [API 总表](API.zh-CN.md)。以下按用途组织；历史验收只对各自报告里指定的构建和场景负责。

## 使用手册

| 场景 | 文档 |
|---|---|
| 状态查询、回执、动作和快捷键 | [API 总表](API.zh-CN.md) |
| 选择开局、初始特性与库存整理 | [开局与库存整理 API](api/START-STORAGE-API.zh-CN.md) |
| 普通交易、展示柜与特殊经营 | [交易](api/TRADING-API.zh-CN.md) · [特殊业务](api/S6-SPECIAL-API.zh-CN.md) |
| 普通物品、施用、转液、接水、排液、检测工具 | [工具与物品](api/TOOLS-API.zh-CN.md) |
| 机器、供电、料斗与自动售卖 | [生产](api/PRODUCTION-API.zh-CN.md) · [自动化](api/AUTOMATION-API.zh-CN.md) · [专门生产接口](api/S4C-API.zh-CN.md) |
| 人脉、许可与夜间外出 | [人脉](api/NETWORK-API.zh-CN.md) · [夜间](api/AFTERHOURS-API.zh-CN.md) |
| 游戏 Agent（本机只读） | [MCP 与路线规划用法](api/GAME-AGENT-V01.zh-CN.md) |
| 任务、检测历史、宿主中断恢复 | [任务与知识](api/TASKS-KNOWLEDGE-API.zh-CN.md) |

## 开发与验收

- [仓库与开发环境](REPOSITORY.zh-CN.md)：配置、构建、测试、本地安装和私有开发包。
- [架构说明](ARCHITECTURE.zh-CN.md)：进程、模块、通信和持久化的边界；附维护审查结论。
- [性能 P2](PERFORMANCE-P2-VALIDATION-20261120.zh-CN.md)、[性能 P0/P1](PERFORMANCE-P0-P1-VALIDATION-20261120.zh-CN.md)、[周租专项](RENT-LEDGER-VALIDATION-20261120.zh-CN.md)：保留原入口，便于旧链接继续使用。
- [原版库存整理专项](validation/NATIVE-STORAGE-SORT-VALIDATION-20261120.zh-CN.md)：0.17.7，主仓、后方库存、普通储藏区原版整理及冷载。
- [开局选择／旧版库存搬位专项](validation/START-STORAGE-VALIDATION-20261120.zh-CN.md)：0.17.6 配置建档与冷载；旧库存搬位已被原版整理替换。
- [水龙头／排水口专项](validation/PLUMBING-VALIDATION-20261120.zh-CN.md)：0.17.5 实机用量、拒绝条件和冷载。
- [`validation/`](validation/)：各版本验收报告、[0.17.4 精简摘要](validation/0.17.4-summary.json)、[S7 能力表](validation/S7-CAPABILITIES.zh-CN.md)。未检入原始游戏数据与本机运行证据。
- [游戏 Agent v0.1 架构与验收计划](plans/AGENT-V0.1-ARCHITECTURE-ACCEPTANCE.zh-CN.md)：本机 MCP、双知识库、路线选择及筹资／净水实收的验收门槛。另见[首批只读证据](validation/GAME-AGENT-V01-READONLY-20261120.zh-CN.md)及[人工审批卖出离线验收](validation/APPROVED-SALE-GATE-20261121.zh-CN.md)。
- [`plans/`](plans/)：阶段计划、范围和[剩余路线](plans/REMAINING-ROADMAP.zh-CN.md)。旧计划并不代表当前待办，以 [STATUS](../STATUS.md) 为准。
- [`archive/`](archive/)：调研、迁移和历史进度快照，仅用于追溯。
