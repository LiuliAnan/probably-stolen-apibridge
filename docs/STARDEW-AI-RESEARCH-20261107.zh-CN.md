# 星露谷 AI 项目的观察与移动方式

日期：2026-11-07（Asia/Shanghai）。用户要求按 GitHub 热度查找参考项目，重点研究类似视觉的输入和移动。本轮为公开仓库与源码研究，未安装、编译或运行这些项目，未修改 APIbridge 运行源码和安装。

## 选择与版本

用 GitHub API 搜索 stardew AI、stardew LLM、stardew MCP、StarDojo，并按 stars 排序；优先直接控制星露谷角色的项目，排除仅做对话或翻译的条目。这不是整个 GitHub 所有游戏框架的完整排行榜。

| 项目 | 本次查询 stars | 固定源码提交 |
|---|---|---|
| Zsh123456-BOOP/stardew-together | 196 | f5b36b432dde3f64750131d2a6d0cf0a679603ee |
| Hunter-Thompson/stardew-mcp | 175 | 8ece7d64ee6748f65c94e0f54579aa70d8fd0098 |
| StarDojo2025/stardojo | 74 | e251401cf1e84ba07cbfa08283a7aba52290e578 |

stars 会变化；本表采用本次 GitHub API 返回，并在 GitHub 仓库页面复核。元数据、树索引与定向源码快照保存在 .local/stardew-research-20261107/，不随运行包分发。

## 最贴近本项目的 Together

AgentToolRegistry.ReadMap 从游戏对象读取地图，返回字符网格 grid，并提供 x0/y0 原点、地图尺寸、中心、半径、图例。图例区分阻挡、水面、可耕空地和其他空地；对象细节由独立 cells、建筑、人物、出口等字段补充。cells 只返回前 36 个详细条目，附 cells_truncated；可缩小查询区域，或用 map.scan 分页读取对象。字符图与坐标对象表配套，而不是只有一幅图。

map.read 的半径可选 1..20、默认 8；模型可以围绕关注的位置补读。该实现以游戏状态表达空间关系，README 明确说明不依赖逐帧截图识别。ObservationContract、DecisionContext 与 OnDemandContext 还会压缩观察、保存补读入口、区分当前状态和历史回执；裁剪内容不能推断为不存在。

移动工具 player.move 接收目标格子坐标，player.travel 接收目的地点，action.status 查询动作结果。PlayerRouteController 基于原版 PathFindController 推进玩家移动，检查碰撞和动态阻挡，包含局部绕行及地图变化后释放旧路线的处理。模型不需要为路径上的每一格再次决策。此结论限于所读代码路径，不代表所有技能都已实际完成游戏验收。

## 更小的 stardew-mcp

GameStateSerializer 从游戏状态生成 JSON：玩家坐标/朝向、背包、地图、周边对象及地形。周边格子扫描半径为 10，重点输出非普通空地、物体、地形和障碍；不能不考虑查询范围就把列表缺项当作整张地图无物。

move_to 接收目标 x/y，Pathfinder 计算 A* 路径，CommandExecutor 的游戏循环沿路径调用 SMAPI 输入 Press，推进方向移动。命令立即返回 started；后续从 player/status 核对当前坐标、寻路状态和路径进度。阻滞时可重新计算路径，也有 stop。该路径展示了“模型选择终点—算法找路—游戏输入执行—状态核验”的分工。

## StarDojo 的另一种配置

观察文档定义结构化状态、相对坐标的周围格子、对象属性、背包和菜单；也可通过 image_obs 开启截图输入。动作文档提供 move(x,y)、use(direction)、interact(direction) 等；navigate(name) 标明默认禁用。不能概括为所有星露谷项目都必须用视觉模型，或所有导航工具都默认可用。

## 对 APIbridge 的设计建议，尚未实现

这些源码表明字符格图与结构化坐标可以作为模型的空间输入，但不能据此声称任何模型都能百分之百正确计算旋转、镜像和空间装填。APIbridge 尚未接入模型做这方面实测。

建议复用 Together 的表达方式：每个容器返回带原点/坐标方向的 XY 图，并附实例编号、占格坐标、形状、姿态、状态版本和可见范围。给人看的彩色图可由同一份数据生成，AI 主要读取精确数据。

精确放置的设计例子可包含 item_id、target_container_id、x、y、orientation、flipped；这些只是拟议参数，不是现有 API。模型选择物品与目的位置，模组调用原版放置校验并执行，返回实际落位和拒绝原因。星露谷角色移动的 A* 不是本游戏库存搬运所必需的算法；库存适配重点是形状、碰撞、数量、容器准入和姿态。

对于复杂整理，可增加只读合法落位查询，让程序计算可放的坐标/姿态候选，模型按经营目的选择；查询候选不授予执行成功保证，执行前仍重验状态。可先做“小图+逐件坐标”，再加合法落位候选；隐藏鉴定规则继续保持独立。

## 主要源码定位

- Together：mod/Together/AgentToolRegistry.cs（地图表达及工具契约）、PlayerRouteController.cs、RoutePlanning.cs、ObservationContract.cs、DecisionContext.cs、OnDemandContext.cs，以及 README.md。
- stardew-mcp：mod/StardewMCP/GameStateSerializer.cs、Pathfinder.cs、CommandExecutor.cs；mcp-server/main.go（工具与模型操作说明）。
- StarDojo：docs/docs_src/observation_space.md、action_space.md；env/stardew_env.py（观察生成）。

后续若提取代码需另行核对许可及适用版本；本轮没有将任何外部项目代码接入 APIbridge。下一步仍是本项目的布局查询和精确摆放适配，当前 0.1.0 能力声明不变。
