# 开局配置与库存整理 API

适用于 APIbridge 0.17.7（开局配置自 0.17.6 提供） / *Probably Stolen* 100-REV13。通过现有本机文件协议、`host.client.Bridge` 或受信任的本机 HTTP `/call` 调用；不新增网络监听，不向模型暴露任意游戏方法。通用回执见 [API 总表](../API.zh-CN.md)。

## 选择开局并新建测试档

1. 在原版主菜单、没有新游戏或读档面板及确认弹窗时调用 `saves.new_options {}`。返回 `options_token`，以及 `scenarios`、`perks`、`difficulties`。显示文字随游戏语言，参数应使用返回的 ID。只推荐 `available:true` 的开局。`first_run_perks_locked:true` 时原版锁定特性列表，不绕过；此时只能传 `perk_ids:[]`。
2. 决定所选开局、特性和难度后，由调用方获得确认，再调用 `saves.new_test`。配置模式必须同时提交如下六个字段；`confirm:true` 表示调用方已确认，也同意按测试流程跳过开场。仅开启 APIbridge 开发能力时可创建；名称以 `APIbridge-test` 开头，最长 48 字符。

```json
{
  "name": "APIbridge-test-water-route",
  "options_token": "替换为当次选项目录中的令牌",
  "scenario_id": "water_merchant",
  "perk_ids": ["saving", "working_pipes"],
  "difficulty_id": "normal",
  "confirm": true
}
```

- 预算按 `point_cost` 求和；可用槽数 = `base_perk_slots` 加所选项 `slot_delta` 之和。重复 ID 与相互排斥项（无论哪一方声明）直接拒绝。以原版目录和规则为准，不从攻略推导可用性。
- 只有最近一次主菜单目录令牌有效。游戏会话、菜单或停止世代变化后重新读取。建档通过原版开局、特性、难度控件完成，启用跳过开场，不启用无尽模式；不修改已有存档。只传 `{"name":"APIbridge-test-…"}` 的原有默认流程仍可用。
- 配置建档的成功回执返回 `selection`（实际 `scenario_id`、`perk_ids`、`difficulty_id`、`skip_intro`、`endless_mode`）。未核对一致不报成功。读档后可用 `state.query {"resource":"run","capture":"light"}` 核对 `start_scenario_id`、`starting_perk_ids`、`difficulty_id`、`skip_intro`。这些是当前载入档的数据，不当作其他存档的配置。

## 调用原版整理指定库存区

0.17.7 移除了旧的逐件搬位算法。`storage.organize.apply` 调用原版整理菜单使用的 `InventorySortHelper.Sort`，一次整理**所选的一张库存格子页**。不模拟拖拽，不按品类跨仓搬运。

1. 调用 `storage.layout {}`，从返回的 `organization_area` 找目标 `container_id`。候选区包括主仓 `main_warehouse`、后方库存 `rear_storage`、普通 `storage_bay`、扩建 `storage_bay_large`、化学 `storage_bay_chem` 和枪械 `storage_bay_gun`。标签只表示识别到了这类库存，能否整理以原版判断为准。每个储藏区库存页有独立 ID，`organization_tab_index` 从 0 起。用 `owner_item_ids`、`storage.open` 和原版分页控件打开目标页；接口不自动开窗、切页或移走遮挡。
2. 调用 `storage.organize.preview {"container_id":"<当前布局中的容器 ID>","mode":"big_start"}`。预览只检查可操作性，不预测落点，也不移动任何物品。
3. 当 `plan_status:"ready"` 且用户或宿主策略批准后，调用 `storage.organize.apply {"plan_token":"<当次预览返回的令牌>","confirm":true}`。只使用最近一次有效预览；确认时重新完整观察、检查窗口和原版准入，并校验库存内容、布局和自动旋转设置。令牌不能重用。

| `mode` | 对应原版排序 |
|---|---|
| `big_start`（默认） | 大件优先，从起始端排 |
| `small_start` | 小件优先，从起始端排 |
| `big_end` | 大件优先，从末端排 |
| `small_end` | 小件优先，从末端排 |

| 预览的 `plan_status` | 含义 |
|---|---|
| `ready` | 当前允许请求原版整理，不保证能重新排出可用布局。 |
| `open_or_expose_storage_area` | 打开目标库存页或移开遮挡后再预览。 |
| `incomplete_inventory_observation` | 当前没有完整布局，不执行。 |
| `native_sort_menu_unavailable` | 原版不允许显示该整理菜单，例如空仓或没有可整理的物品。 |
| `native_sort_disabled` | 原版允许显示菜单，但当前不允许执行整理，例如有待整理物品不能完整取出。 |

原版决定实际落点，尊重固定物品和当前自动旋转设置。REV13 的整理不合并、拆分或跨区移动物品。结果 `verified:true` 表示原版返回成功、物品实例与数量留在同一区，且固定物品未移动；`layout_changed:false` 表示这次布局未变，不等于没有调用原版。如果原版没有排出可用布局并返回 `false`，且布局未变，则回执拒绝。用 `storage.layout` 查看整理后的实际落点。若超时或 `outcome_unknown`，先查原 `request_id` 和当前布局，不自动重试。接口不新增撤销操作；原版菜单仍管理自己的撤销快照。
