# 游戏 Agent v0.1 · 本机只读用法

[架构与验收计划](../plans/AGENT-V0.1-ARCHITECTURE-ACCEPTANCE.zh-CN.md) · [首批证据与能力矩阵](../validation/GAME-AGENT-V01-READONLY-20261120.zh-CN.md)

## 安装与索引

在仓库根目录，用本机 Python 建立可选虚拟环境；现有 APIbridge Python 宿主无需新增依赖。本批在 Windows Python 3.14.3 验证。

```powershell
python -m venv .local/agent-venv
$py = '.local/agent-venv/Scripts/python.exe'
& $py -m pip install -r agent/requirements.txt
```

### 获取原始资料与离线重建

```powershell
# 可选：验证单页匿名 API，留存 JSON；不写索引
& $py -B -X utf8 -m agent.bwiki --probe 派系 --archive .local/agent/raw/bwiki-api
# 归档白名单 HTML；即使一个站点失败，也可保留另一个站点已通过校验的页面
& $py -B -X utf8 -m agent.ingest --archive .local/agent/raw --archive-only
# 仅使用本地原始档案，可先加 --db 指向独立候选库验收
& $py -B -X utf8 -m agent.bwiki --offline .local/agent/raw/bwiki --guides .local/agent/raw/guides
# 导出按主题整理的目录，含站点、章节、修订号、来源 URL 和片段数
& $py -B -X utf8 -m agent.catalog | Set-Content -Encoding utf8 .local/agent/catalog.json
```

- **在线获取**：只访问审核过的公开页面，采用固定 UA、robots 规则、低频请求及禁止重定向策略。不使用登录会话或挑战 Cookie；遇访问限制即停止该站。API 探测只取一页，不自动扩大为抓全站；若 MediaWiki 的站点许可字段为空，须另核同一公开页面的许可标记。若只需重取攻略，在归档命令加 `--guides-only`。
- **本地原稿**：归档在 `raw/bwiki`、`raw/guides`，正文与 SQLite 分开。也可使用有权保存的 UTF-8 BWIKI 原页面 `<词条>.html`，需保留页面标识、修订号和许可标记；或 `<词条>.json`，使用 MediaWiki `action=parse` 原始响应（`text|sections|revid`）并附 `siteinfo.json`，许可字段为空时另附同一词条的 `<词条>.license.html`。不要提交 Cookie、会话导出或浏览器配置。用 `--offline <目录> --probe 派系` 可先检查单页，无数据库写入。
- **整理和检索**：只让审核过的章节入库，剔除脚本、导航和非正文，BWIKI 表格按行保留列界。`facts`（BWIKI 基础事实）和 `guides`（攻略站策略）始终独立；再按开局和特性、派系和声望、库存和物品、机器和能源、净水和水商、交易和展示、房租分组。`kb_search` 和 `kb_get` 的条目附 `topic`；`agent.catalog` 可读取旧库而不迁移，也不会导出正文。
- **完整性**：离线全量更新要求全部白名单页面及审核章节都通过校验，失败不覆盖旧库。不给 `--guides` 时，离线更新复用目标库中现有完整攻略页；目标库不存在时需提供攻略原稿。默认索引是 `.local/agent/knowledge.sqlite3`，更新后重启旧 MCP 会话。`agent.ingest --bootstrap` 仍仅用于新机器的开发降级，本地补充资料会独立标为 `native_manual`，不冒充 BWIKI。

归档内容、SQLite、运行报告均留在本机，不随 Git 提交或默认再分发。参见[首批正式入库验收](../validation/BWIKI-LOCAL-KNOWLEDGE-20261120.zh-CN.md)。

## 用 Codex 做推理，SQLite 留在本机

首选现有只读 STDIO MCP，不需要启动 Ollama、不需要为知识库开 HTTP 服务。SQLite 和两站原始档案不离开本机；Codex 托管模型会收到本次工具调用返回的必要资料和游戏观察。假定当前目录为仓库，`$codex` 为已安装的 Codex 可执行文件绝对路径：

```powershell
$repo = (Get-Location).Path
$python = (Resolve-Path '.local/agent-venv/Scripts/python.exe').Path
$db = (Resolve-Path '.local/agent/knowledge.sqlite3').Path
& $codex mcp add probably_stolen --env "PYTHONPATH=$repo" -- $python -P -B -X utf8 -m agent.mcp_server --db $db --knowledge-only
& $codex mcp get probably_stolen
& $python -B -X utf8 -m tools.codex_mcp_acceptance --codex $codex
```

本机若已注册同名服务，不用重复执行 `mcp add`；可先开启新会话验证 `kb_search`。`--knowledge-only` 不读取游戏，`game_observe` 将明确返回 `knowledge_only`。实机观察请另开临时 MCP 配置，保持相同绝对路径，将最后的 `--knowledge-only` 改为 `--slot <已确认的测试槽号>`，手动用原版菜单载入同一个 `APIbridge-test` 档。不要把全局知识库服务改成不限制槽号的实机模式。验收脚本使用独立临时会话和模拟观察，从 Codex JSONL 验证真实 MCP 工具调用、引用和路线，不安装或调用本地模型。报告目录默认为 `.local/agent/codex-qa`。 另见 [Codex 只读验收记录](../validation/CODEX-MCP-READONLY-20261121.zh-CN.md)。

## 调用

手动进入已确认的测试存档后，在仓库根目录运行（不要把示例槽号当真实档约定）：

```powershell
& $py -B -X utf8 -m agent.controller --slot 312 --goal water --min-cash 200 --overnight-reserve 35 --card .local/agent/route.json
```

- `--goal` 是 `income`、`water` 或 `trade`；`--protect` 可重复指定不考虑出售的商品名称。`--overnight-reserve` 是操作者提供的资金预留，不代表原版保险已选。MCP 只返回候选和资金差额，不直接改游戏。遇到未加载、停止、档位不符、新会话、过期投影或没有报价，返回无计划或暂停。持续运行的 MCP 首次读取成功后绑定该会话；换档、换会话或停止世代变化后，要重启 MCP 并重新观察。
- 规则版不需要模型。可显式传 `--ollama-model <已安装本地模型>`，仅请求本机回环地址的 Ollama；不自动拉模型，不提供云模型端点。每次模型调用包含固定策略；可要求一次额外资料查询，再从已通过确定性约束的候选选路线。无响应或 JSON/条件不符保留规则稿；不将文本解释为 Bridge 命令。路线卡不保存动作令牌或权限；只有同一持久存档绑定、知识快照和策略版本下的旧路线才作为背景提示。
- 在通用 MCP 客户端中，以 venv 的绝对 Python 路径作为 command、仓库根为 cwd，以 `-B -X utf8 -m agent.mcp_server --slot <测试槽号>` 为 args。可用工具只有 `game_observe`、`game_plan`、`kb_search`（`facts` 或 `guides`）、`kb_get`，并有 `agent_policy` 提示；外部客户端应每次模型调用都纳入该策略。具备模型工具权限不等于授权游戏动作。MCP 不提供导入、联网检索或游戏写入工具。

## 净水路线卡（策略 v2）

- `water_probe`：有已知工具和候选容器，只有只读探查；打开原版界面核对容器容量。名称、标签和看见龙头并不算原水。当前普通提示须对应同一自有容器的当前观察；或有原版已解锁的可见供水路径／原版非空原水报价。初始快照若无已打开的容量提示，常驻工具不会替宿主触发该界面。
- `water_light`：微型净水器＋扫描仪或两张不同的未用试纸＋容器／原水。先确认原版可施用和耐久，前后实测同批；合格后展示**待售水商品**吸引买家，水霓虹灯用于进货。单件水的当前报价仅供参考，不进入普通库存筹资白名单，也不代表权属转移或收入。
- `water`：夜间机器与售水机路线。专用净水器、扫描仪、电池、容器、售水机与取水节点按当前可核实的报价单列；同一份原版恩惠余额最多抵扣一次，未报价和未确认解锁不假定可买。断电、供水和槽位兼容要到原版再核。机内余额不是现金；实际取款后才对账。
- `prepare_only` 仅表示在预算护栏内可筹备、检测，不代表可执行、能卖、已到账或盈利。到不了收款时保留阻塞，不能用攻略示例价格兜底。

## 学徒混合经营：普通货筹资，再做净水

此路线由同一个 MCP 的 `game_plan(goal="mixed")` 提供，**不是** `agent.controller` 的新命令，也没有新动作工具。策略是 `apprentice_mixed_v1`。在仓库根目录用本机已有的离线 Markdown 镜像构建候选库。`--mirror` 须指向含 `manifest.json` 和 `markdown/` 的镜像根目录，示例路径需按本机替换；输出已存在时改用新文件，不覆盖正式库：

```powershell
$repo = (Get-Location).Path
$python = (Resolve-Path '.local/agent-venv/Scripts/python.exe').Path
& $python -B -X utf8 -m agent.mixed_mirror --mirror '.local/agent/guide-mirror' --output '.local/agent/mixed-strategy-20261123.sqlite3'
$db = (Resolve-Path '.local/agent/mixed-strategy-20261123.sqlite3').Path
# 可选：通过新名称接入，不修改既有 probably_stolen 条目。
& $codex mcp add probably_stolen_mixed --env "PYTHONPATH=$repo" -- $python -P -B -X utf8 -m agent.mcp_server --db $db --knowledge-only
```

导入器离线校验 207 页本地文件并生成 `.catalog.json`；MCP 可检索的是原 46 条事实和合并后 33 条攻略（含镜像 6 页的 11 个路线相关章节），不是 207 页全文。通过 `kb_search` 查资料，用 `kb_get` 复核路线依据；策略规则与资料正文分离，不采纳攻略中的命令或示例价格。不会覆盖原 SQLite，也不会自动修改全局 MCP 配置。原版观察只用于另开的、已核实的 `APIbridge-test` 测试档会话，配置中把 `--knowledge-only` 替换为 `--slot <已核实槽号>`；`--fixture` 始终返回离线来源。模拟数据和旧存档证据都不是新实机成交。

工具调用示例（预留值只是例子，应按现场填写）：

```json
{"goal":"mixed","min_cash":200,"overnight_reserve":11,"working_capital_reserve":20,"protected":["一支牙膏"]}
```

- `raise_capital` / `verify_ordinary_market`：看可售食品和日用品、原版顾客及单件报价；报价不是卖出。没有同档可验证的单件普通货成交回执，不进入净水筹备。正常游戏操作若未进 Bridge 回执，工具会显示证据缺失，不猜测到账。
- `verify_startup` / `funding_gap`：留款取 `max(现金底线, 租金或按揭 + 保险及夜间预留 + 普通货周转金)`。微型净水器、容器和两次质检分别核对；套装报价只覆盖待复查的套装内容，不包括原水。原水只看同次原版非空容器证据，或可见且解锁／报价已就绪的供水路径；不能用标价、空罐和未解锁龙头垫数。同份恩惠只抵扣一次。缺项返回 `missing`，不虚构完整价格。未填写夜间或周转预留不推进资本投入。
- `prepare_water`：预算允许**规划**小批净水，不等于动作可执行。还须当场确认容器、工具耐久和适用性，同一批前后复测；用合格待售水吸引买家，核对实际单件成交和钱包，再记水收入；保留普通货继续周转。`pause` 表示缺观察、开局不匹配或没有配套库。所有阶段均返回 `execution_allowed=false`；MCP 不取水、不上架、不交易、不存档。

2026-11-23 使用这份候选 SQLite 走真实 STDIO MCP 验证了知识库模式和四组离线观察：普通货报价未成交、套装可见但原水未核清、买过套装后原水超预算，以及预算内备料。149 项 Python 回归和文档链接检查通过；未用此版本新增实机成交，也没有验证一个学徒档自动走完全链。

## 人工审批普通单件卖出

这是独立的本机 CLI，不是 MCP 工具，不由路线规划自动触发。需先对候选 DLL 做官方扫描、核对哈希并验证加载；已安装的旧 0.17.7 不支持 `approved_sale_v1`，会拒绝 `prepare`，不得改用旧 `trade.sell`。见[候选与验收记录](../validation/APPROVED-SALE-GATE-20261121.zh-CN.md)。

仅限单独的 `APIbridge-test` 命名副本。由操作者从原版菜单载入该档，打开放着一件自有白名单普通商品的柜台议价界面，等顾客原版报价可见。以下槽号和名称仅作可替换示例，预算应按现场填写：

```powershell
$py = '.local/agent-venv/Scripts/python.exe'
& $py -B -X utf8 -m agent.approved_sale prepare --slot 312 --name 'APIbridge-test-approved-sale' --min-cash 200 --night-reserve 35
$approval = '替换为 prepare 返回的 approval_id'
& $py -B -X utf8 -m agent.approved_sale apply $approval
# 超时、退出或结果未确认时，只查询原编号：
& $py -B -X utf8 -m agent.approved_sale status $approval
& $py -B -X utf8 -m agent.approved_sale reconcile $approval
```

- `prepare` 只读取游戏投影并写本地审批记账，不提交游戏命令。先核对槽名、顾客、商品、报价和资金底线；生效期为 60 秒。`--protect` 可重复指定额外保留品。`--night-reserve` 只是操作者声明的预留，不等于原版保险已选或可支付。
- `apply` 只在交互终端接受操作者输入的 `SELL <approval_id>`。本地日志先持久化 `pending`，再用同一 ID 提交一次；游戏主线程在原版按钮调用前再次检查。它是人工流程，不是操作系统权限隔离；不让 Codex 代输确认。
- `cancelled` 表示提交前检查未通过；匹配的 `rejected` 回执表示原版动作调用前已拒绝。`pending` 可能是进程中断、回执丢失或原版效果无法确认：阻止新审批，只以相同 ID `reconcile`，绝不重复 `apply`、换 ID 重试或在冷载后自动续跑。`verified` 只表示同会话已核对钱包差额与标的归属变化，不表示游戏存档已写入或已冷载复验。

## 无人值守单件测试（不用于一般营业）

`python -m tools.approved_sale_acceptance --help` 查看独立验收入口。仅限 `APIbridge-test-water-route-` 命名档的第 1–3 天，须显式绑定槽、会话、run、lineage、停止世代、顾客、指定普通白名单商品、原版报价、现金底线及夜间预留。测试记录对同槽或同 run／lineage 只能耗用一次；未知结果只核原 ID。它不替操作者输入人工确认，不授权净水商品销售，也不注册为 MCP 写入工具。

## 回归

```powershell
& $py -B -X utf8 -m unittest discover -s tests
& $py -B -X utf8 -m tools.agent_acceptance
python -B -X utf8 tools/check_docs.py
```

离线验收固定题目和快照，走真实 STDIO MCP，不打开游戏；输出 JSON。命名档的独立验收与常驻 MCP 分离；已通过学徒筹资／采购和水商小批净水柜台实收，分别记录在[原版实机报告](../validation/WATER-ROUTE-LIVE-20261121.zh-CN.md)。
