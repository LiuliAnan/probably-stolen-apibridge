# S5b 首批：宿主任务持久记录与显式恢复

后续0.13.0显式分叉、语言警告取消及最新287检查点见[新报告](S5B-EXPLICIT-FORK-20261116.zh-CN.md)。本报告按当批版本保留历史，不代表0.13全量重跑。

日期：2026-11-16（Asia/Shanghai）。本批完成外部 Python 宿主任务的写盘、崩溃恢复与原回执核对；不代表 S5b 全部完成。

## 结果与范围

`host.journal.TaskJournal` 使用 Python 标准库 SQLite、FULL 同步提交和操作系统文件锁。`Task` 可选接入 journal；`python -m host.server` 默认开启。计划、局身份、投影、步骤、阶段、原 request_id、回执及取消状态均持久化。派发意图必须先提交，再交给已有 Bridge 文件通信；写盘失败停止后续派发。

宿主重启只恢复记录，未结束任务保持 paused / needs_review，不启动后台执行。显式 resume 先核对当前游戏 session/run/slot/identity_scope、停止状态、普通投影及原 guard；有 pending 时只读原 request_id。成功回执仍走原步骤 verify，invoked / accepted 不绕过后态。完成和取消历史继续可查。

新增 `GET /tasks` 与 `reconcile` 动作。reconcile 可在游戏离线时读原回执，不启动任务；校验外层和内层 request_id、session、operation、args。缺失、未知、异常状态及冲突回执阻止恢复。明确 rejected 留拒绝记录，要求取消后重新规划；取消保留未确认请求，不证明其没有副作用。显式取消可让调用者提交新计划，不会替调用者重投旧步骤。

同一 journal 只允许一个宿主所有者，进程退出或被终止后由内核释放。未知数据库版本、未知记录字段和损坏内容拒绝恢复并保留原文件。不要在宿主运行时只复制数据库主文件充当完整备份；先正常关闭宿主或使用 SQLite 备份工具。

## 官方路径选择

沿用官方 MOD-09 文件助手完成 DLL 侧通信，不改游戏存储或 DLL。MOD-07 ModData 适合局内数据，但修改内存不等于落盘，且无法在外部宿主发布请求之前记录尚未进入游戏的意图。因此本批将宿主执行记录保存在游戏目录之外；未来游戏内知识/账本持久化仍按 ModData、正常保存切点和稳定实例身份设计。参考框架 C02 / C03 / C05 和 D04；不把宿主数据库当作游戏存档事务。

本机仍 VERSION 100-REV13 / build26525552，APIbridge0.11.0。程序集、已安装 DLL / manifest、ZIP 均未改变；没有重新构建、安装或扫描。官方候选检查仍复用11月13日缓存；任务入口时 Steam 上次失败未满24小时，本轮不重复联网，远端精确分支 build 仍未知。

## 验收

最终 **69 项宿主测试通过**，日志 `.local/s5b-host-recovery-20261116/unit-tests-final.log`。本批新增19项，包括：

- 五个真正终止 Python 子进程的切点：发布前、发布后、游戏模拟效果后且未交回宿主、回执提交后、步骤提交后。每个切点重新打开 journal，均未自动重投；尚无回执的 pending 保持待核对。
- 意图先提交的独立数据库读取证明；提交失败禁止发布；游戏回执已生成但宿主提交失败时仍按原 id 核对。
- 同局显式恢复、完成历史、拒绝后禁止原步骤续跑、未知/冲突回执、F11/F10停止代次、Dev Mode/guard变化、换局/换投影拒绝。
- 离线核对与取消、取消记录核对期间不复活、终态取消不损坏记录、重复所有者拒绝、未知版本/字段及损坏记录原文保留。
- HTTP 列表、宿主重启后恢复和不重复派发；原 Host / Origin 拒绝保持。修复 Windows 上提前拒绝 POST 时未读小请求体可能造成连接重置的问题。

实机证据位于物理 `D:\CodexArtifacts\APIbridge\s5b-host-recovery-20261116`，工程入口 `.local/s5b-host-recovery-20261116`：

| 场景 | 实际结果与证据 |
|---|---|
| 283载入与初始基线 | 全字段1×后载入第44天；完整310件/134容器签名唯一重绑、24机器普通文本/电量与上批一致；`initial-day44.json` |
| 真实回执后终止宿主 | 只读冰箱 `machines.inspect` 已在游戏生成回执，宿主尚未接收时终止 Python；重启正式 HTTP 宿主读取同一 journal，恢复 needs_review、原 task_id 和 request_id；`live-host/journal-after-kill.json` |
| HTTP核对及恢复 | `reconcile` 只读取原 `814bb02237a34e66b041d7ebc0ec701b`，显式 resume 后核验首步并进入第2步等待；仅一条业务回执；取消保留历史；`live-host/verification.json` |
| 真退出→冷启动 | 游戏新 session 下旧任务 resume 返回 `session_save_or_projection_changed`，未启动 worker；`game-restart-refused.json` |
| 收尾 | 第44天/现金24114/310件/134容器/24机器/5断连料斗；完整库存、财务、机器文本/电量/槽成员数量一致，售卖空闲；柜台无散鼠/粪；`final-day44.json` / `final-cleanliness.json` |
| 保护与退出 | 209/210/283三个存档字节均与入口一致；全部1×、InstantText=false，正常退出后游戏进程0；`final-fingerprints.json` / `final-speed.json` / `final-quit.json` |

实机工具首次预检错误地在游戏内调用只支持主菜单的 `saves.list`，在创建任务前停止；改为校验同 session 的主菜单列表与载入回执。随后 HTTP 工具函数名与标准库模块同名，在宿主已终止、游戏回执已生成的切点报错；修正后用 `--recover-only` 从原 journal 继续，未重发机器查询。保留原始文件。`--recover-only` 仅支持该工具已记录的 pending 切点，不是任意脚本断点恢复。

## 使用

宿主默认库为实际通信目录同级的 `<通信目录名>-host`；本机为 `D:\CodexArtifacts\APIbridge\game-transport-host\tasks.sqlite3`。本轮实机使用独立证据库，没有往默认库放入任务。

```powershell
D:\ANACONDA\python.exe -m host.server
# 或为独立宿主指定自己的记录目录：
D:\ANACONDA\python.exe -m host.server --task-store D:\CodexArtifacts\APIbridge\my-host
```

```python
from host.client import Bridge
from host.journal import TaskJournal
from host.tasks import Task

b = Bridge()
with TaskJournal(r'D:\CodexArtifacts\APIbridge\my-script') as journal:
    task = Task(b, [{'kind': 'wait', 'until': [
        {'path': 'state.trade.readiness.can_arrange', 'eq': True}]}], journal=journal)
    task.tick()
```

正式宿主通过 TaskManager 自动读取历史；脚本创建 Task 时不传 journal 仍为内存任务。可用 `TaskManager(b, journal_dir=...)` 读取脚本的记录，通过 snapshots / control 显式核对与恢复；不能为恢复重新创建 Task。

实机回归工具为 `python -m tools.host_recovery_acceptance --help`。它要求已载入命名测试档、当前实例和同 session 的主菜单/载入回执，输出目录必须新建；只查询机器，不代替付款、交易或生产恢复验收。

## 未完成与下一步

S5b仍余游戏内鉴定历史和经营账本保存、稳定实例身份重绑，以及真实交易/消耗/生产的恢复场景。游戏完全重启后，本批保留计划与历史并拒绝复用旧投影编号；尚不能在新投影自动继续旧计划。宿主数据库与游戏存档也不构成原子事务，不能由一条旧成功回执推定回滚存档中的效果仍存在。

S4a-06仍需没有 POWER_HIJACK 豁免的独立测试条件；08待真实新 DLL 改动。S6d / S6e其余 / S7、REV14和12月10日迁移继续待办。本批没有推进夜晚、付款、升级或处理其他 Git 分支，没有提交/推送或工坊上传。
