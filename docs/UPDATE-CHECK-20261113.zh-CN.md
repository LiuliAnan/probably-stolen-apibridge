# 2026-11-13 恢复前更新检查

本机仍为 VERSION 100-REV13、Steam build 26525552；Assembly-CSharp SHA256 为 `725CB999D019DFF1FF31BED353C7F9BB8D81A7605A15DE1F80F5A3A6CF7B1D05`，与 11 月 9 日暂停基线一致。未检测到需要针对新本机程序集修复的接口变化。没有切换 Steam 或 Git 分支。

官方 Steam 公告接口返回的最近热修复为 100-Rev13（北京时间 11 月 9 日），11 月 13 日的新公告为未来免费更新计划，不是已安装新构建。UpToDateCheck 返回 success=false，远端 public 精确构建号仍未知，不能声称已核实远端最新构建。

官方文档 main 已核对为 `3541332ad755a07e423077659863268256ccd233`，提交说明为 beta branch 100-rev14 doc update。四份中文原文固定提交下载为候选，逐文件比较此前工程 `ae161038c6cfed6725f66cfbc5d6b05406975068`：README、Guide、APIChanges 有变化，CodeOfConduct 哈希一致。共享框架 current.json 未切换；此报告仅复核 APIbridge 命中范围，未宣称全部框架映射已更新。

## APIbridge 命中项

- REV14 改用点分 GameVersions；旧 `0.46D` 条目仍允许加载。本机 REV13 的既有清单保持当前已验证目标，未凭文档宣称 REV14 已验收。
- 2026-12-10 起控制台执行库调用将列入被拒绝的 reflection-external。当前 `DeveloperAccess.Console` 使用 QuantumConsoleProcessor.InvokeCommand，属于明确迁移项；REV13 当前扫描未检测此预告规则。不能将当前通过写成未来兼容通过，后续应移除字符串执行通道并使用逐项受支持入口或真实 F8 交互，不能包装或反射绕过限制。
- 当前 SaveAccess 的七处 SaveFiles 调用已被本机扫描标为 12 月 10 日起 files。文件能力未在当前清单声明，属于未来迁移项；应优先核查届时官方槽位接口及必要能力，不能将未来警告隐藏。
- files/network 工坊强制开发者验证要求已在新文档撤回。当前工程只在本地测试，没有工坊发布。
- 新增结局、自定义 F9 面板、版本/声音/窗口接口不影响当前 S4 生产入口；不向 REV13 引入其不存在的成员。

## 本轮运行核对

安装 DLL SHA256 `B7E6B8737EA8B6763D9C3A846408E2B06B4F4A47A7590A1362D613C744863004`，清单 `A324DA7B9DB3B6B328DA9C9F65CD0B4730B9E615ACEE13F756B770F15BC5102F`；游戏启动成功，0.11.0 初始化成功；本轮重新执行原版 mod-scan，838 方法、declared/detected none、上述七处未来 files 警告。未重新构建或替换安装 DLL。

283 号暂停档加载前哈希与暂停记录相同；加载后 112 物品、92 容器完整结构一致并精确重新绑定，日期第 2 天、现金 29884，重新建立本会话账本。原 209/210 哈希不变。

用户于 11 月 13 日允许测试 2×：本次设全局 2×，对话、队列、到离店各 1×，即时文字关闭，actual_time_scale=2。未重跑初始化或第一晚。

证据：`.local/update-20261113/` 保存官方响应、候选四文档、固定提交差异、文件哈希和本轮扫描；业务恢复证据在 `.local/s4cf-20261109/runtime/resumed-20261113-day2.json`。
