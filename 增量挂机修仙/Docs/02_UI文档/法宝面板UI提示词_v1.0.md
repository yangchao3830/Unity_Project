# 法宝面板 UI 提示词 v1.0

> 用途：法宝模块 T9（法宝 UI）的实施规格 + 可直接投喂 AI 的生图提示词。
> 上游：[法宝玩法设计 v1.0](../03_模块说明/法宝玩法设计_v1.0.md) §4/§7/§8；[法宝实现任务拆分 v1.0](../04_开发排期/法宝实现任务拆分_v1.0.md) T9。
> 技术底座：UI Toolkit（UXML + USS + C# 面板），**不新增底图**，品级底座走 USS 纯色圆角金边；28 张法宝图标已落盘。

---

## 1. 一句话目标

把现在的「本命法宝 = 秘境掉落清单」改造成**可操作的养成面板**：3 个上阵位 + 库存网格 + 单件详情 + 融合吸附，全部塞进 700px 高的底部抽屉，不滚动就能看见「我现在上阵了什么」。

## 2. 画布与几何

| 项 | 值 | 说明 |
|----|----|------|
| 设计分辨率 | 1080 × 1920 竖屏 | 与主界面一致 |
| 面板形态 | 底部抽屉（`panel-bottom-sheet`） | 贴底、上圆角 36px、高 **700px** |
| 左右内边距 | 24px | 与功法阁/坊市一致 |
| 标题区 | 约 96px | 返回 / 石匾标题「本命法宝」/ 关闭 |
| 资源条 | 约 44px | 灵石 ◆N（右对齐徽章，与其他面板一致） |
| 装备位固定区 | 约 190px | **不随滚动**，三槽横排 |
| 库存网格区 | 剩余约 320px | 独立 ScrollView，自适应多列（1080 宽实际约 8 列 × 110px） |
| 详情浮层 | 抽屉内绝对定位 | top 150 / bottom 90 / 左右 24，覆盖背包区但保留标题 |

> 关键约束：抽屉只有 700px，历史教训是「底部按钮默认占位会把列表挤掉约 242px」。本面板**不使用** `panel-primary/panel-secondary`，全部操作放在详情浮层里。

## 3. 信息架构

```
┌─────────────────────────────────────────────┐
│ ←   〔本命法宝〕                       关闭   │
│                          ◆ 灵石 128          │
├─────────────────────────────────────────────┤
│ 上阵 2/3 · 主属性加成已生效                  │  ← 固定区提示行
│ ┌─────┐   ┌─────┐   ┌─────┐                │
│ │ ①   │   │ ②   │   │ ③   │                │  ← 3 装备位
│ │图标 │   │图标 │   │ 空  │                │
│ │聚灵珠│   │青莲剑│   │放入法宝│              │
│ │修为自动│ │战力  │   │      │                │
│ └─────┘   └─────┘   └─────┘                │
├─────────────────────────────────────────────┤
│ 法宝库存 · 12 件                             │
│ ┌──┐┌──┐┌──┐┌──┐┌──┐┌──┐                  │  ← 6 列网格，独立滚动
│ │  ││  ││  ││  ││  ││  │                  │
│ └──┘└──┘└──┘└──┘└──┘└──┘                  │
│ ┌──┐┌──┐                                     │
│ └──┘└──┘                                     │
└─────────────────────────────────────────────┘
```

### 3.1 三装备位（固定区）

- 每槽 170px 宽，居中：104×104 图标框 + 名称 + 主属性/「放入法宝」。
- 空槽：深色内凹底 + 灰色「空」字。
- 已装备：**品级色描边**（白/蓝/紫/金）+ 图标 + 名称 + 主属性短名。
- 上阵件右上角小角标「阵」。
- 点击已装备的槽 = 直接打开该件详情（不是卸下，避免误触）。

### 3.2 库存网格

- 只展示**已获得的实例**（`meta.artifactInstances`，按 uid），未获得不占格。
- 格 110×110：纯色深底 `rgba(24,30,48,.92)` + 2px 品级描边 + 14px 圆角。
- 图标 72×72 `scale-to-fit`。
- 左下角标：词条数（`词 2`，0 条时不显示）。
- 右上角标：「阵」（已上阵）。
- 点击 = 打开详情浮层。
- 库存为空：整块居中提示「尚未获得法宝 · 秘境 / 坊市 / 任务可得」。

### 3.3 详情浮层

层级：挂在 `overlay-panel` 内（挂最外层 wrapper 会盖住标题、按钮沉到底栏后面）。

内容自上而下：

1. 头部：104 图标（品级描边）+ `名称 · 品级` + 副标题 `主属性 · 上阵/库中 · 词条 n/槽`。
2. 主属性行：`主属性：修为·自动 +25%`（暴击类显示 `+0.7`）。
3. 词条列表（逐条一行）：
   - `· 修为·点击  +8%`，档位名右侧小标签。
   - 档位配色：普通 = 白 `rgb(230,230,230)`；优秀 = 绿 `rgb(120,220,140)`；完美 = 金 `rgb(255,200,70)`。
   - 空槽位显示 `· 空词条槽（可融合吸附）`，灰色。
4. 说明行（灰小字）：
   - 上阵件：`上阵生效中 · 卸下后属性立即失效`
   - 未上阵：`未上阵不生效 · 可作融合素材或分解`
   - 融合规则摘要：`词条转移到主法宝，同属性不叠加，素材被消耗，手续费 ◇1`
5. 按钮行（横向，等宽）：
   - 未上阵 + 有空槽：`上阵`（自动进第一个空槽）
   - 未上阵 + 三槽满：三个替换按钮 `替换① 聚灵珠` / `替换② …` / `替换③ …`
   - 已上阵：`卸下`
   - 始终：`融合`（进入选材）、`分解 ◇N`、`关闭`

### 3.4 融合选材模式（同一个浮层内切换）

- 标题改为 `选择素材 · 主：聚灵珠`。
- 列出所有**非上阵、非自身**的实例，每行：
  `[小图标] 名称 · 品级    词条 2/2   预计转移 1 条`
- 「预计转移」= 素材词条中 statId 不与主法宝重复的条数（0 条时行置灰，按钮禁用）。
- 点一行 → 二次确认弹窗：
  - 标题 `确认融合？`
  - 正文：`主法宝：聚灵珠（珍品）\n素材：流云钱袋（凡品）\n可转移词条：1 条\n\n素材将被消耗，融合不消耗货币。`
  - 按钮：`确认融合` / `取消`
- 成功后：回详情并刷新，浮层里直接显示新增词条；槽满由系统拒绝时弹「融合失败：词条槽已满」。

### 3.5 获得弹窗

复用现有 `ShowDialog`（奇遇同款）：

```
秘境通关
获得法宝：紫电青霜剑（珍品 · 战力）
主属性 战力 +25%
词条：修为·点击 +8%（优秀） / 灵石·自动 +3%（普通）
```

## 4. 视觉规范

### 4.1 品级色（沿用功法品质色，不新造）

| 品级 | 文字/描边 | 用途 |
|------|-----------|------|
| 凡品(1) | `rgb(230,230,230)` | 描边、名称 |
| 上品(2) | `rgb(110,170,255)` | |
| 珍品(3) | `rgb(190,120,255)` | |
| 仙品(4) | `rgb(255,200,70)` | |

### 4.2 词条档位色

| 档位 | 颜色 | 标签 |
|------|------|------|
| 普通(1) | `rgb(230,230,230)` | 普通 |
| 优秀(2) | `rgb(120,220,140)` | 优秀 |
| 完美(3) | `rgb(255,200,70)` | 完美 |

### 4.3 字号（700px 抽屉口径）

| 元素 | 字号 |
|------|------|
| 装备位名称 | 22px bold |
| 装备位主属性 | 18px |
| 库存标题 | 22px |
| 详情标题 | 26px bold |
| 详情正文 | 20px |
| 按钮 | 20px（高 52px） |

### 4.4 底图策略

- **零新增素材**：装备位框、库存格、详情浮层全部 USS 纯色 + 圆角 + 品级描边。
- 面板背景沿用 `.panel-bg-artifact` 的既有插画（改为底部抽屉时隐藏插画，用纯色 `rgb(16,20,32)`）。
- 图标只复用 `Assets/_Project/Art/UI/Icons/ui_artifact_{id}.png`。

## 5. 交互状态表

| 场景 | 触发 | 结果 |
|------|------|------|
| 打开面板 | 底栏「法宝」 | 抽屉上滑；固定区 + 库存网格；无详情 |
| 点击库存格 | 任意实例 | 详情浮层打开（不重建整表） |
| 上阵（有空槽） | 详情「上阵」 | 装入第一个空槽，`RebuildStats`，数值立即变化 |
| 上阵（三槽满） | 详情「替换①/②/③」 | 目标槽换件，旧件回库存（不销毁） |
| 卸下 | 详情「卸下」 | 槽位置空，属性立即失效 |
| 融合 | 详情「融合」→ 选素材 → 确认 | 词条转移、素材消耗、不扣货币 |
| 分解 | 详情「分解 ◆N」 | 实例整体消耗，按品级得灵石；上阵件按钮禁用 |
| 飞升 | — | 获取法宝整体重置：装备位回空，库存实例/词条、图鉴收录、秘境垫刀清空 |

## 6. 可直接投喂 AI 的生图提示词

> 说明：本面板最终由 USS 实现，生图只用于「效果图 / 排版参考」。尺寸写 9:16 竖屏。

### 6.1 中文提示词（整屏效果图）

```
手机竖屏修仙挂机游戏 UI 设计稿，9:16，1080x1920。
画面下方是占屏幕约 36% 的深色圆角底部抽屉面板，深蓝黑底 rgb(16,20,32)，
顶部金色描边，中式古典仙侠风格，克制的金色装饰线，不做渐变炫光。
抽屉标题居中「本命法宝」，左侧返回箭头，右侧关闭按钮。
标题下方右侧一枚小型灵石图标配数字「◆128」，表示灵石余额。
抽屉上半部横向三个装备位，每个为 104x104 方形图标框：
第一个放青色玉葫芦图标，白色描边；第二个放一柄青蓝色长剑图标，青色描边；
第三个为空槽，深色内凹，中央灰色「空」字。每个槽下方两行小字：法宝名与主属性。
三槽下方是一条细分隔线与小标题「法宝库存 · 12 件」。
下半部为 6 列图标网格，每格 110x110 深色圆角方块，带 2px 品级描边，
描边颜色分别为白、蓝、紫、金，格内是 72x72 的透明底法宝小图标（葫芦、剑、罗盘、铃铛、貔貅、钱袋、宝鼎等）。
网格可滚动，最底部被抽屉边缘裁切。
整体配色：深蓝黑底 + 米白文字 + 金/蓝/紫点缀，干净、留白充足、可读性优先。
不要人物立绘，不要 3D 透视，不要霓虹，不要多余装饰花纹。
```

### 6.2 English prompt（同义，供英文模型）

```
Mobile portrait UI mockup for a Chinese xianxia idle cultivation game, 9:16, 1080x1920.
A dark bottom sheet panel occupying about 36% of the screen height, dark navy background
rgb(16,20,32), thin gold top border, rounded top corners, restrained classical Chinese
decoration, no glow, no neon, no 3D perspective, no character art.
Centered title "本命法宝" with a back arrow at left and a close button at right.
A small blue crystal icon with the number 128 at the top right.
Upper half: three horizontal equipment slots, each 104x104 rounded square frame —
first a jade gourd icon with white border, second a cyan sword icon with blue border,
third an empty inset slot with a grey "空" character.
Below each slot two small lines: artifact name and main stat.
A thin divider and a small heading "法宝库存 · 12 件".
Lower half: a 6-column grid of 110x110 dark rounded tiles with 2px rarity borders
in white, blue, purple and gold, each containing a 72x72 transparent-background icon
(gourd, sword, compass, bell, pixiu, coin pouch, cauldron). Scrollable, bottom row clipped.
Palette: dark navy, warm off-white text, gold/blue/purple accents. Clean, elegant,
high readability, generous spacing.
```

### 6.3 单品图标提示词模板（仅在需要补图时用）

```
透明底游戏道具图标，{法宝名}，{主属性意象}，{品级色调}，中式仙侠风格，
正面 3/4 视角，中心构图，边缘留 8% 安全区，无背景无文字无投影，
清晰的描边与高光，适合 256x256 缩放显示。
```

示例（仙品金）：`透明底游戏道具图标，星辰罗盘，星图与金色刻度，仙品金色调，中式仙侠风格，正面 3/4 视角，中心构图，边缘留 8% 安全区，无背景无文字无投影。`

## 7. 落地映射（实现用，不给设计看）

| UI 元素 | 类名 / API | 文件 |
|---------|-----------|------|
| 抽屉形态 | `.panel-bg-artifact` 并入 `panel-bottom-sheet` 选择器组 | DesignSystem.uss |
| 装备位 | `.artifact-slot` / `.artifact-slot-frame` / `.artifact-slot-empty` | DesignSystem.uss |
| 库存格 | `.artifact-bag-grid` / `.artifact-bag-cell` / `.artifact-quality-border-{1..4}` | DesignSystem.uss |
| 图标 | `.artifact-icon` + `.artifact-icon-{artifactId}`（28 条 background-image） | DesignSystem.uss |
| 词条档位 | `.artifact-affix-1/2/3` | DesignSystem.uss |
| 详情浮层 | `.artifact-detail` / `.artifact-detail-*` | ArtifactPanel.cs |
| 面板 | `ArtifactPanel : UIPanel`（`Refresh` 轻量、浮层签名防重建） | ArtifactPanel.cs |
| 装备位 API | `GameSession.TryEquipArtifact(uid, slot)` / `TryUnequipArtifact(slot)` | GameSession.cs |
| 融合 / 分解 | `GameSession.TryFuseArtifact(main, material)` / `TryDecomposeArtifact(uid)`（已存在） | GameSession.cs |
| 二次确认 | `ArtifactPanel.DialogRequested` → `MainScreenController.ShowDialog` | MainScreenController.cs |
| 滚动锁 | `PanelListFitter.Update(_list)` | PanelListFitter.cs |

> 注意：`TryDecomposeArtifact` 已拒绝上阵件；融合素材在 UI 层额外排除上阵件，避免「素材被消耗顺带清空装备位」的隐性副作用。
