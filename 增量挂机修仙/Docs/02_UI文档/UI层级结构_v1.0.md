# UI 层级结构 v1.0（在哪看、怎么看）

> 回答两个问题：**UI Builder 是干什么的**、**UI 的层级配置在哪里看**。

---

## 一、三个工具，三件事，别混用

| 工具 | 用途 | 适合谁 | 打开方式 |
|---|---|---|---|
| **UI Builder** | **编辑**：可视化的增删节点、拖排布局、改样式、存回 UXML/USS | 美术、策划、做版式的人 | 双击 `.uxml`，或 `Tools > UI > 在 UI Builder 打开` |
| **UI Toolkit Debugger** | **查看运行时真实层级**：每个元素的实际位置、尺寸、生效的 USS 规则、内联样式 | 程序、排查显示问题 | `Window > UI Toolkit > Debugger`，Play 模式下选 Game View 的 Panel |
| **UXML 文本** | **看结构**：缩进就是层级，命名就是代码里的键 | 所有人（最快） | 任何文本编辑器 |

**结论：想"看层级"用 Debugger 或直接看 UXML；UI Builder 是用来改的，不是用来看的。**

---

## 二、UI Builder 到底能干什么

四个面板：

| 面板 | 作用 |
|---|---|
| **Hierarchy**（左上） | 视觉树：父子关系、节点名字、拖拽调整层级 |
| **Canvas/Viewport**（中间） | 画布预览：所见即所得，可拖拽移动、缩放 |
| **Inspector**（右） | 选中节点的属性与样式（尺寸、颜色、字体、间距…），改完存回 USS |
| **Library**（左下） | 可拖入的控件库（Button/Label/ScrollView…） |

它**不能**做的事：运行时数据预览（列表只显示模板那一行）、交互逻辑、绑定。所以它适合调版式，不适合验收功能。

如果 UI Builder 打不开或空白，不影响开发——直接改 UXML/USS 文本一样能改，效果用 Play 验证。

---

## 三、层级在哪看（推荐顺序）

### 方式 1：看 UXML 文本（最快，随时可看）

`Assets/_Project/UI/Screens/MainScreen.uxml`，缩进就是层级，`name="..."` 就是代码里 `root.Q<Button>("nav-cave")` 用的键。

### 方式 2：UI Toolkit Debugger（看运行时真实结果）

1. 进 Play 模式
2. `Window > UI Toolkit > Debugger`
3. 左上角选 **Game View** 对应的 Panel
4. 左侧列表就是完整视觉树，点任意节点，右侧能看到：
   - 实际布局（x/y/宽/高）
   - 匹配到的 USS 规则（哪条 class 生效、被谁覆盖）
   - 计算后的样式值

排查「为什么这个按钮变窄了」「为什么面板没铺满」这类问题，全靠它。

### 方式 3：UI Builder 的 Hierarchy

只在你已经能正常打开 UI Builder 时用；空白时不用纠结，换方式 1/2。

### 方式 4：代码里打印

需要时我可以随时输出一份「运行时视觉树 + 每个节点的尺寸」给你，比截图更精确。

---

## 四、静态层级：主界面 `MainScreen.uxml`

```
VisualElement                          ← UXML 根
└─ app-root                .app-root       最外层（背景 + 内容）
   ├─ app-bg               .app-bg         背景图（绝对定位铺满，scale-and-crop，picking-mode=Ignore）
   ├─ app-scrim            .app-scrim      压暗层（rgba 黑 0.42，保证数值可读，picking-mode=Ignore）
   └─ screen               .screen         内容容器（透明背景 + 内边距）
      ├─ top-bar           .top-bar        顶部信息条
      │  ├─ realm-button    ① 境界名（点击 → 图鉴）
      │  ├─ progress-wrap                    修为进度区
      │  │  ├─ progress-track
      │  │  │  └─ progress-fill              金色填充条（宽度按百分比设）
      │  │  └─ progress-text                 12.4万 / 18万
      │  ├─ breakthrough-button ② 满值时浮现的「突破」小按钮
      │  ├─ stone-button    ③ 灵石（仅展示，坊市入口暂时隐藏）
      │  └─ settings-button ④ 设置
      ├─ center-area        .center-area    中央区（横向三栏）
      │  ├─ side-left        ⑤ 左侧栏
      │  │  ├─ nav-quest                     任务
      │  │  └─ nav-encounter                 奇遇
      │  ├─ center-core      ⑥ 打坐区
      │  │  ├─ ambient-label                 「✦ 灵 气 汇 聚 ✦」
      │  │  ├─ cultivation-caption           「修为」
      │  │  ├─ cultivation-label             大数字
      │  │  ├─ per-sec-label                 +390/秒
      │  │  ├─ power-label                   战力 108万（= 战斗结算 DPS）
      │  │  ├─ tap-button                    打坐大按钮
      │  │  ├─ tap-gain-label                +128 修为
      │  │  ├─ combo-label                   连击 x12 · 暴击！
      │  │  └─ auto-button    ⑨ 打坐中 390/秒 · 自动（可切换手动）
      │  └─ side-right       ⑦ 右侧栏
      │     ├─ nav-secret                    秘境
      │     └─ nav-tower                     镇妖塔
      ├─ bottom-bar         ⑧ 底部 5 入口（功法 / 丹药 / 洞府 / 法宝 / 飞升）
      │  ├─ nav-skill / nav-pill / nav-cave
      │  └─ nav-artifact / nav-ascension（带红点角标；nav-shop 已移除）
      └─ overlay-container  .overlay-container   所有二级面板/弹窗/战斗都塞这里
```

> 二级面板的 `.overlay-panel` 现在是 **半透明深色（rgba(10,12,18,0.965)）**，会隐约透出主界面背景；面板内的列表卡片仍是实色，文字可读性不受影响。

## 五、二级面板 `UpgradePanel.uxml`（洞府/功法/法宝共用）

```
panel-root               .overlay-panel   全屏覆盖层
├─ panel-header
│  ├─ panel-back         「←」返回
│  ├─ panel-title        标题（洞府 / 功法阁 / 本命法宝）
│  ├─ panel-stone        ◆灵石余额
│  └─ panel-close        关闭按钮
├─ panel-list            ScrollView（运行时塞 UpgradeRow）
└─ panel-primary         「一键升级可负担项」（仅洞府显示）
```

## 六、列表行 `UpgradeRow.uxml`（运行时按配置克隆 N 份）

```
row-root                 .upgrade-row     单张卡片
├─ row-title-line
│  ├─ row-name           功法/建筑名
│  └─ row-level          Lv.5
├─ row-desc              效果说明（如「修为产出 每级 +10%」）
└─ row-action-line
   ├─ row-cost           升级需 ◆524
   └─ row-button         升级按钮
```

## 七、弹窗 `DialogPanel.uxml`（渡劫确认 / 战斗结算 / 飞升确认共用）

```
dialog-root              .dialog-root     全屏半透明遮罩
└─ dialog-box            .dialog-box      居中卡片
   ├─ dialog-title       标题
   ├─ dialog-message     正文（多行）
   └─ dialog-buttons
      ├─ dialog-secondary 次要按钮（取消 / 关闭 / 再准备）
      └─ dialog-primary   主要按钮（渡劫 / 确定 / 去法宝）
```

## 八、Boss 战 `BattleScreen.uxml`

```
battle-root              .battle-root     全屏战斗态
├─ battle-boss-name      Boss 名
├─ battle-hp-track
│  └─ battle-hp-fill     血条（按播放进度填充）
├─ battle-hp-text        血量数值
├─ battle-info-row
│  ├─ battle-dps         你的 DPS
│  └─ battle-timer       剩余 / 限时
├─ battle-damage-layer   伤害飘字层（运行时动态添加 Label）
└─ battle-actions
   ├─ battle-boost       催动法宝
   └─ battle-exit        退出
```

## 九、飞升台 `AscensionPanel.uxml`

```
panel-root
├─ panel-header（panel-title / panel-close）
├─ ascension-summary     本轮成就与天赋点
├─ ascension-reward      飞升可获得天赋点
├─ panel-list            天赋列表（复用 UpgradeRow）
└─ ascension-confirm     确认飞升
```

## 十、占位面板 `PlaceholderPanel.uxml`

```
panel-root
├─ panel-header（panel-title / panel-close）
└─ panel-body
   └─ panel-message       「XX 系统开发中」说明
```

---

## 十一、运行时动态创建的部分（不在 UXML 里）

| 元素 | 创建位置 | 说明 |
|---|---|---|
| 升级卡片 | `UpgradePanel.AddRow` 克隆 `UpgradeRow.uxml` | 每个可升级项一张 |
| 伤害飘字 | `BattleScreenPanel.SpawnDamageFloat` | 战斗中每 0.35s 一个 Label |
| 面板实例 | `MainScreenController.CreateUpgradePanel / CreatePlaceholder / CreateDialog / CreateBattleScreen / CreateAscensionPanel` | 全部挂到 `overlay-container` 下 |

## 十二、元素名 ↔ 代码绑定对照

| UXML | 绑定类 | 说明 |
|---|---|---|
| MainScreen.uxml | `MainScreenController` | 查询名字后绑定点击与刷新 |
| UpgradePanel.uxml | `UpgradePanel` | 面板模板 |
| UpgradeRow.uxml | `UpgradePanel.AddRow` | 行模板 |
| DialogPanel.uxml | `DialogPanel` | 通用弹窗 |
| BattleScreen.uxml | `BattleScreenPanel` | 战斗演出 |
| AscensionPanel.uxml | `AscensionPanel` | 飞升台 |
| PlaceholderPanel.uxml | `SimplePanel` | 占位面板 |

**改名字的后果**：代码里 `Q<T>("旧名")` 会返回 null，表现为"点了没反应/数字不刷新"。所以改名前先在代码里搜一下这个名字（或等 E3 命名校验器做出来）。

## 十三、样式在哪改

统一在 `Assets/_Project/UI/Styles/DesignSystem.uss`，class 与视觉元素的对应关系见
[UI图片命名规范_v1.0.md](UI图片命名规范_v1.0.md) 第五节。
