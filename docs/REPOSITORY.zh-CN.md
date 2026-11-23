# 仓库与开发环境

当前源码 **0.17.7** 的验收目标是 *Probably Stolen* **100-REV13**。本仓库不分发游戏程序集；从源码构建需要 Windows、本机游戏，以及 Unity **6000.3.7f1** 的编辑器工具链。宿主和文档检查只需要 Python **3.10+** 标准库，不需要 Unity 或游戏；Agent 的完整测试另需可选依赖，见[安装与索引](api/GAME-AGENT-V01.zh-CN.md#安装与索引)。

## 目录职责

| 路径 | 内容 |
|---|---|
| [`src/`](../src/) | 游戏内 C# 模组；复用模块及来源说明见 [`src/Reused/`](../src/Reused/) |
| [`host/`](../host/) | 文件客户端、可选本机 HTTP、任务 SQLite 日志与显式重绑 |
| [`agent/`](../agent/) | 离线知识库、只读 MCP、路线规则与独立人工审批 CLI |
| [`tests/`](../tests/) | Python 离线测试和 C# harness 源码 |
| [`tools/`](../tools/) | 构建、安装、文档检查、离线回归和本机实机验收 |
| [`docs/`](README.md) | API、架构、计划、验收和历史档案 |
| [`config/settings.example.json`](../config/settings.example.json) | 本机构建配置模板，不能当作已装游戏的自动探测结果 |

`.local/`、`build/` 和 `dist/` 均不入 Git。历史验收报告中的 `.local/` 或盘符路径引用当时开发机证据，不会随仓库克隆。已有目录迁移的背景见[历史记录](archive/STORAGE-MIGRATION-20261115.zh-CN.md)，不是新机器的安装前置。

## 从源码构建

从仓库根目录在 PowerShell 中执行。首次配置不要覆盖已有的 `.local/settings.json`：

```powershell
New-Item -ItemType Directory -Path .local -Force
if (-not (Test-Path -LiteralPath .local/settings.json)) {
    Copy-Item -LiteralPath config/settings.example.json -Destination .local/settings.json
}
# 编辑 GameDir 和 UnityData 为本机实际路径，不要改哈希以跳过版本检查。
& ./tools/build.ps1
```

`GameDir` 指向含 `Probably Stolen.exe` 的目录；`UnityData` 指向编辑器 `Editor/Data`。模板哈希对应已验收 REV13 的 `Probably Stolen_Data/Managed/Assembly-CSharp.dll`。若实际文件不匹配，先确认游戏版本和待验证的原版入口。构建输出 `dist/APIbridge/`、`build/APIbridge.dll` 和 `build/build-record.json`。打包时清单统一为 UTF-8（无 BOM）和 CRLF，避免 Git 换行设置改变已验收的清单哈希。安装脚本会核对该构建记录，备份旧模组，并要求游戏已退出：

```powershell
& ./tools/install-local.ps1
```

两个脚本都可传 `-Settings <文件>`。仅安装确认过的候选构建；`build.ps1 -VerifyUiDiscovery` 会额外跑旧扫描，仅供 P2 同帧对照，不是发布模式。

## 日常验收

```powershell
# 这两项不需要游戏；GitHub Actions 在 Windows / Python 3.10 上运行相同检查。
python -B -X utf8 -m unittest discover -s tests -v
python -B -X utf8 tools/check_docs.py

# 需要前述本机配置与程序集，但无需启动游戏。
& ./tools/test-managed.ps1
# 只挑一组时，例如：
& ./tools/test-managed.ps1 -Harness ObservationComparison
```

标准库环境会跳过需要可选依赖的用例；安装 Agent 依赖后，再在同一个虚拟环境运行整套 Python 测试及 `python -B -X utf8 -m tools.agent_acceptance`。

旧 `tools/test-*.ps1` 名称仍可执行，统一转到同一个 runner，不必另外跑一遍。`*_acceptance.py` 多数是面向特定测试档的实机脚本，不属于离线测试；某些会保存或改变游戏状态。仅核对脚本参数与报告后在命名测试副本中执行。过夜先核对保险已选且可支付，未知结果按原 `request_id` 核对，不能整段重投。水路复跑见[水龙头与排水口验收](validation/PLUMBING-VALIDATION-20261120.zh-CN.md)，性能基线见 [0.17.4 专项报告](PERFORMANCE-P2-VALIDATION-20261120.zh-CN.md)。

## 开发包和回滚

源码、宿主、示例与文档同步到既有 Private 仓库。0.17.7 以独立 Git 源码分支交付，没有新标签、GitHub Release 或开发包附件。已发布的私有 `v0.17.4` 预发布附件包含经过实机验证的 `APIbridge-0.17.4-dev.zip` 与 SHA-256 校验文件；ZIP 内只有 `APIbridge/APIbridge.dll` 和 `APIbridge/manifest.xml`。它不安装 Python 宿主，不包含游戏资源，也不是工坊发布或开源授权。

运行 `Get-FileHash -Algorithm SHA256 -LiteralPath <ZIP>` 与附件或[版本摘要](validation/0.17.4-summary.json)核对。回滚前关闭游戏，恢复备份的同版本 DLL 和 manifest，不回放旧任务或修改原存档。旧 `v0.10.0` 归档仍按自己的历史报告解释。
