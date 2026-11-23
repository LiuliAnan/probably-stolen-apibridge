# 当前状态 · APIbridge 0.17.7

适用范围：本机 *Probably Stolen* **100-REV13**；下表按各报告实际验证过的构建记载，不能将不同版本的历史结果合并为一次全量验收。

| 范围 | 结论与证据 |
|---|---|
| 游戏 Agent 与本地知识库 | Codex 接本机 SQLite 的[只读 MCP](docs/validation/CODEX-MCP-READONLY-20261121.zh-CN.md)和[单件审批回归](docs/validation/APPROVED-SALE-GATE-20261121.zh-CN.md)通过。[净水实机](docs/validation/WATER-ROUTE-LIVE-20261121.zh-CN.md)：313 学徒筹资、采购和冷载通过；独立水商档 314 原水→实测净化→柜台实收 102，冷载账本只记一次。315 水瓶打印机升级／试产以单列材料夹具过验；当前候选的夜间售水和同一学徒档全链未过验；常驻 MCP 仍仅知识库。 |
| 原版库存整理 | 0.17.7：[接口手册](docs/api/START-STORAGE-API.zh-CN.md) · [专项验收](docs/validation/NATIVE-STORAGE-SORT-VALIDATION-20261120.zh-CN.md)。已替换旧的逐件搬位；主仓、后方库存、普通储藏区通过实机与冷载。 |
| 自选开局与初始特性 | 0.17.6：[专项验收](docs/validation/START-STORAGE-VALIDATION-20261120.zh-CN.md)。原版水商、非默认难度与三项特性冷载一致；该报告的旧库存搬位证据仅作历史追溯。 |
| 水龙头／排水口 | 0.17.5：[专项验收](docs/validation/PLUMBING-VALIDATION-20261120.zh-CN.md)。沟渠水和铁锈水各自接满 25 mL 量筒再排空；普通水瓶补满再排空。冷载核对同一容器。尚无此版本的 GitHub 预发布包。 |
| 全量观察 | 0.17.4：[性能 P2](docs/PERFORMANCE-P2-VALIDATION-20261120.zh-CN.md) 重库存完整采集 p95 三轮中位数从 118.02 降至 66.19 ms（−43.9%）；每 30 秒超过 50 ms 的帧从 49 降到 19–22。采集次数未下降，仍有长帧。 |
| 轻查询 | 0.17.3 引入显式 `finance`、`run`、`shop` 快路：[P0/P1 验收](docs/PERFORMANCE-P0-P1-VALIDATION-20261120.zh-CN.md)。0.17.4 专项复验保持零完整采集，不授权动作。 |
| 普通经营、市场和原版恢复 | 0.17.1：[S7 验收](docs/validation/S7-VALIDATION-20261119.zh-CN.md)与[能力表](docs/validation/S7-CAPABILITIES.zh-CN.md)记录普通三日、跨周、人脉解锁、市场委托以及冷载核对。仅覆盖声明的代表场景。 |
| 普通周租 | 0.17.2：[账本专项](docs/RENT-LEDGER-VALIDATION-20261120.zh-CN.md)核验实际扣款、只记一次及冷载；0.17.4 复核既有记录。`rent_cost` 独立于按揭，不回填历史漏记。 |
| 宿主任务、业务与边界 | [文档导航](docs/README.md)索引按版本归档的服务、故障恢复、生产、工具和销售测试。未核验的副作用不得当作可安全重试。 |

## 尚未覆盖

- 性能下一步先测库存（约 21.5 ms）和窗口（约 18.5 ms）。未重跑 P3 完整业务回归，不保证所有场景的帧率。
- 未确认后续游戏 REV、真实 Demo、完整损坏修复及 2026-12-10 规则迁移。游戏程序集变更时先核对入口和原版行为，不能只替换配置里的哈希。
- 仍有额外剧情、晋升、执法及组合经营变体；详见[规划与历史](docs/plans/REMAINING-ROADMAP.zh-CN.md)。
