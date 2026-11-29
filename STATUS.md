# 当前状态 · APIbridge 0.17.8 候选

独立 Mod 适用范围：本机 *Probably Stolen* **100-REV13**；下表按各报告实际验证过的构建记载，不能将不同版本的历史结果合并为一次全量验收。

0.17.7 基线独立分支重建的 DLL SHA-256 为 `D476DF810CAA8B0CA3C8433776F321A422A8545302A00BE97B3D6AD0AD106502`，与原版库存整理专项实机使用的 DLL 字节一致。0.17.8 候选则启动游戏，对下表现金买断用例专项实测并运行原版扫描。

| 范围 | 结论与证据 |
|---|---|
| 现金买断观察 | 0.17.8：[专项验收](docs/validation/CASH-BUYOUT-VALIDATION-20261123.zh-CN.md)。原版买断、产权、房款入账及冷载产权通过；房契只验证当场交接，营业许可办理未验。 |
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
