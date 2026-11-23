# BWIKI · 本地原稿归档、分类与检索验收

2026-11-20（北京时间）。本批只改本机知识库，未修改游戏 DLL、存档或 MCP 的只读边界。[重建与查询用法](../api/GAME-AGENT-V01.zh-CN.md) · [前一批只读证据](GAME-AGENT-V01-READONLY-20261120.zh-CN.md)

| 范围 | 结果 |
|---|---|
| 公开访问 | 初次 robots 请求返回 HTTP 567（TencentEdgeOne），未继续请求同站内容。后续独立正常请求可读 robots，站点匿名 API 可用；未跟随重定向、未使用浏览器会话或挑战 Cookie。这不保证后续在线可用。 |
| API 单篇 | 「派系」匿名 API 返回修订 `9484`，四个审核章节齐全。站点 API 的许可字段为空，由同页公开 HTML 页脚验证 CC BY-NC-SA 4.0。归档 API JSON 后离线重放，片段数、修订号和原稿哈希一致。 |
| 原始档案 | 白名单内 13 个 BWIKI 页面、4 篇中文攻略的原 HTML 已落本机；另有「派系」单篇 API 响应、站点信息和许可证据。不是全站镜像。 |
| 离线重建 | 不访问网络；13 个事实页生成 46 个片段、4 篇攻略生成 23 个片段，审核章节全部有正文。正式 SQLite 只含两个外部来源，不再使用开发期的 13 条本地种子；旧索引已备份。 |
| 整理与追溯 | 7 个主题；事实与攻略独立检索。索引保留来源、章节、修订号（BWIKI）、原稿与正文哈希；BWIKI 表格保留列界。主题目录不含正文。 |
| 回归 | 123 个 Python 测试通过。实归档候选库通过真实 stdio MCP 检索：可回答问题 Top 5 命中 15/15，2 个无资料问题空返回；4 种快照共 12/12 次规则路线空跑。发布索引的语料指纹与候选库一致。 |

本机证据集中在 `.local/agent/`：`bwiki-api-probe-report.json`、`raw-archive-report.json`、`offline-publish-report.json`、`full-sources-acceptance-report.json` 和 `catalog.json`。不把网络可用性、样本问题覆盖率或规则空跑视为真实大模型与可写经营验收。
