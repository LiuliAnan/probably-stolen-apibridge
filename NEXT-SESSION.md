# 最近接续 · APIbridge 0.17.7

先看[当前状态](STATUS.md)和[水龙头／排水口验收](docs/validation/PLUMBING-VALIDATION-20261120.zh-CN.md)。本机已构建、安装 0.17.7；[库存整理接口](docs/api/START-STORAGE-API.zh-CN.md)已替换为原版菜单的整页整理入口，并完成[专项验收](docs/validation/NATIVE-STORAGE-SORT-VALIDATION-20261120.zh-CN.md)，游戏已正常退出。0.17.6 开局配置证据继续有效，旧整理证据只供追溯。0.17.5 水路证据保留。独立 Mod 分支 `codex/apibridge-0.17.7-mod` 只同步源码；本地安装包仅含 DLL 和清单，不含 MCP 或知识库。此前 0.17.4 的[实机 P2 验收](docs/PERFORMANCE-P2-VALIDATION-20261120.zh-CN.md)仍是性能基线，不是 P3 全量业务回归。

- 0.17.5 的水路取证只在独立命名副本进行；已冷载核对两个原版容器仍空，既有编号槽和快照未变。现有钱物、夜晚、任务日志和周租记录不得重放。重新打开游戏前核对当前进程、实际配置及新的会话 ID。
- 维护工作可先跑 `python -m unittest discover -s tests`、`python tools/check_docs.py`。需要本机游戏 SDK 时再跑 `tools/test-managed.ps1` 和 `tools/build.ps1`；运行游戏并非离线测试的前置。
- 下一项如继续做性能，优先拆测库存与窗口，保留完整快照的身份、版本和动作复验；如验证经营，按相应报告新建命名测试副本。未确认的任务先核原请求，不续跑旧 journal。
- 完整本机交接、会话 ID、存档位置与原始回执保留在本机，不随 Git 同步。历史文档按[文档索引](docs/README.md)查阅。
