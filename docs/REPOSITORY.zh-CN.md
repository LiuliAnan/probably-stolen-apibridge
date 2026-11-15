# 仓库与开发环境

此仓库为 APIbridge 独立工程，当前开发版为 0.11.0；S4c–f 代表范围和后续 S4b 补验收见 STATUS 与各验收报告。源码、Python宿主、测试、构建安装脚本、接口文档和历史验收报告随Git保存；可安装开发包使用GitHub Release附件保存。仓库要求保持Private。

## 文件入口

| 路径 | 用途 |
|---|---|
| `src/` | 游戏内C#模组；Unity对象调用在Update主线程 |
| `src/Reused/` | 旧bridge复用模块，来源与原始哈希见`SOURCE-PROVENANCE.json` |
| `host/` | Python文件客户端、可选本地HTTP宿主与会话任务 |
| `tools/` | 构建/安装脚本与分阶段实机验收工具 |
| `tests/` | 无需游戏的宿主单元测试 |
| `config/settings.example.json` | 本机配置示例，复制后修改游戏和Unity路径 |
| `docs/API.zh-CN.md` | 接口总入口 |
| `docs/validation/0.10.0-summary.json` | 0.10.0 历史验收摘要 |
| `docs/validation/0.11.0-summary.json` | 0.11.0 最终DLL对应的分批验收摘要 |
| `STATUS.md` | 当前能力、已测范围、边界与下一阶段 |

`.local/`包含本机设置、备份和原始实机证据；`build/`及`dist/`是生成物。它们均不进入Git。存档、游戏程序集及外部框架也不随仓库分发。报告内的`.local/...`路径指开发机本地证据，克隆后不会自动出现；精简摘要不能替代完整实机回执。

## 配置与构建

需要Windows、Python 3.10或以上，以及与目标游戏匹配的Unity编辑器工具链。当前构建基线使用Unity 6000.3.7f1。Python宿主及单元测试使用标准库，不需要额外pip依赖。

```powershell
New-Item -ItemType Directory -Path .local -Force
Copy-Item config/settings.example.json .local/settings.json
# 编辑.local/settings.json中的GameDir和UnityData后再构建。
& .\tools\build.ps1
python -m unittest discover -s tests -v
# 正常退出游戏后，按需安装刚完成的构建。
& .\tools\install-local.ps1
```

构建脚本核对游戏程序集SHA256；不同版本先核对接口，不能仅替换哈希跳过版本适配。Unity工具和游戏引用程序集由本机提供，不能提交到此仓库。

实机脚本会改变测试存档。先查各脚本参数和对应报告，仅使用已核对的`APIbridge-test`命名档。S4b脚本包含本轮固定slot281及显式phase，不是可直接在任意存档重跑的一键测试。过夜先核对保险已选且可支付；未知结果查原request_id，不能整段重投。

## 开发包与版本

`v0.10.0`为本次源码快照，GitHub Release标记为Pre-release；附件为原实机验收的`APIbridge-0.10.0-dev.zip`及校验和。压缩包只有`APIbridge/APIbridge.dll`和`APIbridge/manifest.xml`，沿用已验收的DLL与manifest，没有因仓库整理重新构建。

当前作者署名仍是开发占位。本次上传为私有源码与开发包备份，后续工坊发布仍按工程要求确认署名。没有为已有代码自动指定新的开源许可证。

## 本机存储与当前私有备份

2026-11-15，用户授权迁移到 D 盘并上传 Git。工程物理目录为 `D:\CodexProjects\APIbridge`，通信物理目录为 `D:\CodexArtifacts\APIbridge\game-transport`；原 C 盘入口保留目录连接，历史脚本和证据路径继续可用。宿主客户端将通信路径解析到物理目录后执行临时文件和硬链接操作。迁移完整性、42项宿主测试及本机清单位置见[迁移记录](STORAGE-MIGRATION-20261115.zh-CN.md)。

当前源码快照使用 `codex/apibridge-s4c` 分支同步至既有 Private 仓库。0.11.0 开发包保留在本机 D 盘的 `dist/`，0.10.0 历史 Release 记录继续保留。
