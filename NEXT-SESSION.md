# 最近接续 · APIbridge 0.17.4

先看[当前状态](STATUS.md)和[实机 P2 验收](docs/PERFORMANCE-P2-VALIDATION-20261120.zh-CN.md)。当前已验证的是重库存性能与代表性冒烟回归，不是 P3 全量业务回归。

- 0.17.4 实机完成后已正常退出；报告记录 98 份已有存档及速度配置不变。现有钱物、夜晚、任务日志和周租记录不得重放。重新打开游戏前核对当前进程、实际配置及新的会话 ID。
- 维护工作可先跑 `python -m unittest discover -s tests`、`python tools/check_docs.py`。需要本机游戏 SDK 时再跑 `tools/test-managed.ps1` 和 `tools/build.ps1`；运行游戏并非离线测试的前置。
- 下一项如继续做性能，优先拆测库存与窗口，保留完整快照的身份、版本和动作复验；如验证经营，按相应报告新建命名测试副本。未确认的任务先核原请求，不续跑旧 journal。
- 完整本机交接、会话 ID、存档位置与原始回执保留在本机，不随 Git 同步。历史文档按[文档索引](docs/README.md)查阅。
