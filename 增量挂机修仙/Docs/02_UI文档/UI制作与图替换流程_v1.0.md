# UI 制作与美术图替换流程 v1.0

> 回答三个问题：
> 1. 现在是不是全靠代码生成 UI？
> 2. 能不能用 UI Builder 可视化编辑？
> 3. 占位图以后怎么换？

---

## 一、当前架构：结构在 UXML，数据在代码

| 层 | 载体 | 谁在改 |
|---|---|---|
| 布局 / 层级 | `.uxml`（MainScreen、UpgradePanel、UpgradeRow、DialogPanel、BattleScreen、AscensionPanel…） | **UI Builder 或手改 UXML** |
| 样式 / 配色 / 字号 | `DesignSystem.uss`（单一设计系统文件） | **USS**，改一处全局生效 |
| 列表数据 / 绑定 | C#（`UpgradePanel`、`MainScreenController`） | 只做「克隆模板 + 填文字」，不写布局 |

**所以不是"全靠代码"**：所有能看见的排版都在 UXML/USS 里。代码只负责：
- 按配置克隆行模板并填文本
- 数值刷新（每 0.1 秒）
- 面板开合、按钮事件

之前有一个例外：**升级卡片整行是用 C# `AddToClassList` 拼的**，导致这行在 UI Builder 里看不到。这轮已改成独立模板 `Components/UpgradeRow.uxml`，代码只 `Instantiate` + 赋值，布局全部可预览。

---

## 二、怎么可视化编辑

### 打开方式（两种等价）

1. 菜单 `Tools > UI > 在 UI Builder 打开 > …`（已加好，8 个入口）
2. 在 Project 窗口双击对应的 `.uxml`

### 文件对应关系

| 界面 | 文件 |
|---|---|
| 主界面 | `UI/Screens/MainScreen.uxml` |
| Boss 战 | `UI/Screens/BattleScreen.uxml` |
| 洞府/功法/法宝（共用） | `UI/Panels/UpgradePanel.uxml` + `UI/Components/UpgradeRow.uxml` |
| 飞升台 | `UI/Panels/AscensionPanel.uxml` |
| 占位面板 | `UI/Panels/PlaceholderPanel.uxml` |
| 弹窗 | `UI/Components/DialogPanel.uxml` |
| 全部样式 | `UI/Styles/DesignSystem.uss` |

### 预览的边界（重要）

- **能预览**：布局、间距、对齐、颜色、字号、圆角、按钮三态（UI Builder 里可切 :hover/:active/:disabled 预览）。
- **不能预览**：运行时才有的数据（修为数字、灵石、列表条目数量）。列表在 UI Builder 里只显示模板本身的一行示例（`UpgradeRow.uxml` 里写了「聚灵阵 Lv.12」这类占位文本）。

### 已知的坑（已处理，但要知道）

1. **UXML 里 `<Style src>` 必须用 `project://database/` 绝对路径** —— 写成 `Assets/...` 会被当成相对 UXML 所在目录解析（变成 `Screens/Assets/...`），UI Builder 能容错、运行时直接不生效，表现就是「进 Play 后界面全是裸控件 + 棋盘格透明背景」。
   现在 7 个 UXML 全部改成：
   ```xml
   <Style src="project://database/Assets/_Project/UI/Styles/DesignSystem.uss" />
   ```
   代码里还留了一道兜底（`MainScreenController.designSystem`），但**正常情况靠 UXML 就够了**。

2. **绝对定位拉伸在团结引擎上不稳** —— `position:absolute` + `top/bottom:0` 高度会塌。已用代码 `StretchFullScreen()` 强制钉满，不要在 UXML 里依赖 stretch。

3. **场景与构建列表**：主场景是 `Assets/_Project/Scenes/MainScene.scene`（GameRoot 在这里），已加入 Build Settings；`Assets/Scenes/SampleScene.scene` 是模板场景，没有 GameRoot，不要用它进 Play。

---

## 二之二、字体（当前：动态，后续转静态）

### 现状

| 项 | 值 |
|---|---|
| UI 字体 | `Assets/_Project/Fonts/Body/思源黑体-Regular SDF Game.asset` |
| 模式 | **Dynamic**（多图集开，2048²，56pt 采样，已预烘 318 字） |
| 接线 | `UITK Text Settings.m_DefaultFontAsset` + 场景 `MainScreenController.uiFont` + `UIFonts.Apply()` 运行时逐元素设置 |

> 为什么要代码那层：运行时默认主题会给文本元素指定 NotInter-Regular，优先级高于继承，光配 Text Settings 中文会缺字。

### 可用工具（菜单）

| 菜单 | 作用 |
|---|---|
| `Tools > UI > 导出字体字符集（GameCharacters.txt）` | 扫描 UXML/CSV/JSON，输出 `ConfigSource/GameCharacters.txt` |
| `Tools > UI > 烘焙静态中文字体（按项目字符集）` | 按字符集烘 Static 字体并接管置空源字体（**上线前用这个**） |
| `Tools > UI > 修复 UXML 样式引用` | 重写 UXML 的 USS 引用为 UI Builder 规范格式 |

### 上线前要做的三件事

1. 跑一次导出字符集（确保新增文案都进去了）
2. 跑一次烘焙静态字体（Static + 源字体置空）
3. 删除动态字体资产，包体可从「otf 8.4MB + 图集 4MB」降到「图集 1~4MB」



---

## 三、美术图替换流程

主界面背景图已经落地（`Art/UI/Backgrounds/ui_main_bg_portrait_1080x1920.png`，1080×1920 竖版洞府打坐图），其余控件仍是纯色 + 圆角。换图时**不需要改 UXML 结构**，只改 USS：

```css
/* 现在已经接入的写法（背景图 + 压暗层，见 DesignSystem.uss 的 .app-bg / .app-scrim） */
.app-bg {
    background-image: url("project://database/Assets/_Project/Art/UI/Backgrounds/ui_main_bg_portrait_1080x1920.png?fileID=2800000&guid=f136d13ea4852ca4d871f95eb2ceb9c7&type=3");
    -unity-background-scale-mode: scale-and-crop;
}

/* 普通按钮换图 */
.meditate-button {
    background-image: url("project://database/Assets/_Project/Art/UI/Buttons/ui_main_btn_meditate_normal.png");
    background-size: 100% 100%;
    border-radius: 110px;  /* 保留，作为图片缺失时的兜底 */
}
```

> **图片引用一定要带 `fileID` + `guid` + `type=3`**（和 UXML 的 `<Style src>` 同理），只写路径在运行时可能丢引用。
> 要拿正确的 fileID/guid：用 `AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out guid, out localId)`；Texture2D 主资产一般是 `fileID=2800000`。
> 背景图导入类型是 Default（不是 Sprite），USS 的 `background-image` 直接吃 Texture2D；如果要九宫格拉伸再改成 Sprite（type=8）。

步骤：
1. 按 [UI图片命名规范_v1.0.md](UI图片命名规范_v1.0.md) 命名，放进 `Art/UI/{Backgrounds,Panels,Buttons,Icons,Decor}`
2. 在 `DesignSystem.uss` 对应 class 里把 `background-color` 换成 `background-image`
3. 图标统一打进 `Art/UI/Icons/UI_Icons.spriteatlas`
4. 跑一次 Play 看效果（图替换不涉及代码）

**为什么替换方便**：
- 一个 class 对应一个视觉元素，改一行生效全局
- 命名规范里已经有「USS class ↔ 图片文件名」对照表
- 九宫格切片要求写在规范里（`_9s` 后缀，面板 48px / 按钮 32px / 进度条 16px）

---

## 四、推荐协作方式

| 角色 | 做什么 | 不该做什么 |
|---|---|---|
| 美术 / 策划 | 改 `DesignSystem.uss` 的颜色字号、调 `UpgradeRow.uxml` 的行高间距 | 改 C# |
| 程序 | 加面板、加绑定、加交互逻辑 | 在代码里写字号/颜色（一律走 class） |
| 联调 | 用 `Tools > UI > 在 UI Builder 打开` 逐个看 | 直接在 Play 里靠肉眼调像素 |

三条纪律：
1. **样式只写进 USS，不写进 C#**（除了运行时必须的 `StretchFullScreen`）。
2. **布局只写进 UXML，不写进 C#**（代码只 Instantiate + 填数据）。
3. **新增可见元素 → 先建 UXML 片段 → 再写绑定**。

---

## 五、后续可做的增强（按需）

| 项 | 价值 |
|---|---|
| UI 预览场景（Play 模式的假数据模式） | 不连真存档就能看到满级界面 |
| UXML 命名校验器（E3） | 防止代码里 `Q<Button>("nav-cave")` 因改名而失效 |
| USS 设计令牌变量化 | 把颜色/字号提成 USS 变量，换主题只改一处 |
| 图集与九宫格自动导入规则 | 美术拖图进来就自动设好 Sprite 参数 |
