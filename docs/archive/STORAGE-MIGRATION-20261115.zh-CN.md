# APIbridge 存储迁移与私有 Git 备份

2026-11-15（Asia/Shanghai）。按用户要求将本任务工程与通信数据迁至 D 盘，并将当前源码、宿主、测试和文档同步到既有 Private GitHub 仓库。当前分支为 `codex/apibridge-s4c`。

## 实际位置

| 内容 | 迁移后的物理位置 | 迁移清单 |
|---|---|---|
| 完整工程，含 `.git`、源码、文档、`build`、`dist` 和历史 `.local` | `D:\CodexProjects\APIbridge` | 39,606 个文件，6,048,409,969 字节 |
| APIbridge 游戏接口通信目录 | `D:\CodexArtifacts\APIbridge\game-transport` | 81,546 个文件，4,107,099,868 字节 |
| 11 月 15 日组合验收证据 | `D:\CodexArtifacts\APIbridge\s4-integration-20261115` | 原先已在 D 盘，继续保留原目标 |
| 本次迁移清单、哈希与验证记录 | `D:\CodexArtifacts\APIbridge\storage-migration-20261115` | 本机保留，未纳入 Git |

原工程入口 `C:\Users\liu\Documents\ChatGPT\深空当铺AI\何小鲁框架正式版本\projects\APIbridge` 为指向 D 盘工程的 NTFS Junction。

原通信入口 `C:\Users\liu\AppData\LocalLow\Questing Goose Studio\Probably Stolen\ModData\apibridge` 为指向 D 盘通信目录的 NTFS Junction。

工程内 `.local/s4-integration-20261115` 继续连接到既有 D 盘组合证据目录。后续从原工程入口构建或保存 `.local` 证据，文件会实际落在 D 盘。游戏存档仍按游戏原有位置管理。

## 完整性与兼容性

迁移完成时，两处目录共 121,152 个文件、10,155,509,837 字节；所有文件的 SHA-256 与迁移前清单一致，目录及既有证据连接也一致。完整清单保留于本次本机记录目录的 `before-manifest.json`，核对结果见 `verification.json`。

C 盘可用空间由约 2.08 GB 回升至约 12.45 GB（十进制 GB，系统后台活动会使读数变化）。目录连接不重复存储目标文件。

本机通过旧通信连接独占创建临时文件时出现 FileExistsError；Python 客户端现于 `Bridge.__init__` 解析物理目录，默认路径和显式旧路径均解析到 D 盘。实际独占创建、原子硬链接、从旧入口读取及 .NET File.WriteAllText 写入检查通过，探针文件已移除。详见 `compatibility-verification.json`。

宿主最终 42 项单元测试通过，日志为 `host-tests.txt`。首次路径修正后的测试曾出现一项 HTTP WinError 10053；该次日志单独保留，随后 HTTP 3 项和全套 42 项复核均通过，未修改 HTTP 实现。本轮为存储迁移及宿主文件操作核对，未启动游戏重跑业务验收。

最新接续仍为 `.local/s4-integration-20261115/progress.json`，阶段 `integration-verified-day32`。此前游戏内结果和覆盖边界继续以各验收报告为准。

## Git 备份范围

同步当前 0.11.0 / S4c–f 实现，以及边界、料斗、售卖、组合验收工具、测试和文档。远端为 `LiuliAnan/probably-stolen-apibridge`，保持 Private；使用现有 `codex/apibridge-s4c` 分支。

`.local`、`build`、`dist`、存档、原始回执、本机配置和游戏程序集按既有规则留在本机。0.11.0 开发包位于 D 盘工程的 `dist/APIbridge-0.11.0-dev.zip`；已有 0.10.0 GitHub Release 保留原记录。

迁移保留全部历史回执以供请求结果查证。日志自动归档与容量上限仍是后续可单独处理的维护项。
