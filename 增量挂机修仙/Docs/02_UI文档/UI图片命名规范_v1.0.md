# UI 图片命名规范 v1.0

> 当前界面全部用纯色 + 圆角占位（见 `DesignSystem.uss`）。
> 后续生成统一风格 UI 图后，按本文命名直接替换，**不需要改 UXML/USS 结构**。
> 源表：`ConfigSource/UI_Naming.xlsx`（待建）；校验工具：E3（待做）。

## 一、目录结构

```
Assets/_Project/Art/UI/
├── Backgrounds/   主背景、Boss 背景、飞升天门
├── Panels/        面板底板、卡片底、弹窗底
├── Buttons/       按钮九宫格（按状态分）
├── Icons/         功能图标（必须进图集）
├── Decor/         装饰元素（云纹、光效、分割线）
└── Temp/          占位草图（可随时删，不进包）
```

## 二、命名格式

```
ui_{模块}_{组件}_{状态}[_{变体}][_{尺寸}]
```

- 全小写，下划线分隔，禁止中文、空格、大写字母
- `模块` 取主界面区块或面板：`main` / `cave` / `skill` / `artifact` / `pill` / `shop` / `ascension` / `tower` / `battle` / `common`
- `组件` 取元素类型：`bg` / `panel` / `card` / `btn` / `icon` / `frame` / `bar` / `decor`
- `状态` 取：`normal` / `pressed` / `disabled` / `selected` / `locked`（静态图可省略）
- `变体` 可选：`primary` / `secondary` / `gold` / `jade`
- `尺寸` 仅九宫格或整图需要：`{宽}x{高}`

### 示例

| 用途 | 文件名 |
|---|---|
| 主界面竖屏背景 | `ui_main_bg_portrait_1080x1920.png` |
| 洞府面板底板（九宫格） | `ui_cave_panel_9s.png` |
| 通用金色主按钮（三态） | `ui_common_btn_primary_normal.png` / `_pressed` / `_disabled` |
| 底部「洞府」入口图标 | `ui_main_icon_cave_normal.png` |
| 修为进度条底 / 填充 | `ui_main_bar_progress_bg_9s.png` / `ui_main_bar_progress_fill_9s.png` |
| Boss 战背景 | `ui_battle_bg_1440x2560.png` |
| 飞升天门装饰 | `ui_ascension_decor_gate.png` |

## 三、九宫格（必须遵守）

- 所有可拉伸的底板 / 按钮 / 进度条，导出时必须标注九宫格边距，文件名带 `_9s`。
- 建议切片边距：面板 48px，按钮 32px，进度条 16px。
- 导入设置：Sprite 模式、Mesh Type = Full Rect、Wrap = Clamp、禁用 Mipmap（UI 不用 mipmap）。

## 四、占位图替换流程

1. 把生成的图按上述名字放进对应目录（`Temp/` 里的草图不要直接进 `Buttons/` 等正式目录）。
2. 在 `DesignSystem.uss` 里把对应 class 的 `background-color` 换成 `background-image: url("...")`，保留 `border-radius` 作为兜底。
3. 图集：`Icons/` 下的图标统一打进一个 Sprite Atlas（`Assets/_Project/Art/UI/Icons/UI_Icons.spriteatlas`），包体与 DrawCall 都更省。
4. 替换后可跑 `Tools/配置/校验资源命名`（E3，待实现）批量检查是否有漏改/命名错误。

## 五、与 USS class 的对应关系（当前占位）

| USS class | 将来使用的图 |
|---|---|
| `.screen` | `ui_main_bg_portrait_1080x1920` |
| `.overlay-panel` | `ui_common_panel_9s` |
| `.upgrade-row` | `ui_common_card_9s` |
| `.meditate-button` | `ui_main_btn_meditate_normal/_pressed` |
| `.primary-button` | `ui_common_btn_primary_normal/_pressed` |
| `.grid-button` | `ui_main_btn_grid_normal/_pressed` |
| `.side-button` | `ui_main_btn_side_normal/_pressed` |
| `.progress-track` / `.progress-fill` | `ui_main_bar_progress_bg_9s` / `_fill_9s` |
| `.dialog-box` | `ui_common_panel_dialog_9s` |
| `.battle-root` | `ui_battle_bg_1440x2560` |

## 六、状态图规则

- 按钮至少出 `normal` / `pressed` / `disabled` 三态；`selected` 与 `locked` 视功能补。
- 缺态时 USS 用 `:active` / `:disabled` 伪类兜底（当前占位已经这么写），不会白屏。

## 七、待确认

1. 尺寸基准：当前按 1080×1920 设计，若后续出 1440×2560 高清图，按 1.333 倍等比放大字号与边距即可（PanelSettings 会自动缩放）。
2. 图标风格统一（线条 / 填充 / 厚涂）需要先定一套，否则后面每张图都要返工。
