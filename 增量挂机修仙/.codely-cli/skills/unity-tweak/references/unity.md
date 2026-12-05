# Unity / 团结引擎落地分册

SKILL.md 的 Unity 专章。只在 Unity 项目里读这一份；跨栈通用规则见 SKILL.md 与 `contract.md`。

- 详细写法（应用器 / 引导接线 / 批量工具 / 非画面映射 / 预设守则 / 验证协议 / 真实案例）：`architecture.md`
- 档案 SO 模板：`../assets/TuningProfile.cs.txt`
- 三档面板骨架（预设 / 应用 / 还原 / 接线 / EditorPrefs 档位记忆）：`../assets/TuningPanel.cs.txt`

## 五层在 Unity 里的载体

| 层 | Unity 载体 |
|---|---|
| 1 档案 | `ScriptableObject` + `.asset`（字段带 `[Range]` / `[Header]` / `[Tooltip]`，默认值 = 交付定档） |
| 2 面板 | `EditorWindow`（菜单打开），三档 UI + 预设 + 应用 + 出厂还原，档位记忆 `EditorPrefs` |
| 3 运行时应用器 | 引导类公共方法 `ApplyProfile(p)`（+ `ApplyLight(p)`），组件公共字段是唯一通道 |
| 4 批量工具 | Editor 静态 `ApplyProfileToXxx(p, persist)`：`persist=false` 只 Set，`true` 才 `SetDirty`+`SaveAssets`+`SaveScene` |
| 5 常量回退 | 引导处内联常量 = 交付定档：`profile != null ? profile.x : 常量` |

## 实施步骤

1. **参数盘点**：把本次动过的每个值列成字段清单（含定档默认值与范围，余量 ±30%）。
2. **建档案 SO**（模板 `TuningProfile.cs.txt`）：复制后改命名空间 + 替换参数区。
3. **运行时接线**：引导处 `profile != null ? profile.x : 常量`，并提供公共 `ApplyProfile()`。
   - 引导时序坑：启动后才创建的对象（如晚于相机段创建的天空穹）要在**创建处直接读档案**，
     不能只依赖启动时那一次 `ApplyProfile`。
   - 静态总开关（如 `public static bool useXxx = true`）与档案的 enabled 字段**相与**，两层开关互不吞并。
4. **建面板**（模板 `TuningPanel.cs.txt`）：三档分区、预设、批量应用、出厂还原、档案自动创建与场景接线
   （`OnEnable` 发现引导字段为空 → 赋值 + `MarkSceneDirty` + `SaveScene`；Play 中接线在 hint 里声明需退出后固化）。
5. **批量工具**：画面=材质批量（`FindObjectsOfType<Renderer>(true)` 遍历 sharedMaterials 去重）；
   玩法=场景内组件序列化值；性能=`QualitySettings` / 组件字段。
6. **验证四件套**（逐条实测，缺一不交付）：档案缺席回退 ✓ / Play 即时链 ✓ / 编辑持久化 ✓ / 出厂还原逐字段一致 ✓。

非画面优化同样套用：档案字段换领域参数，「批量应用」区换写入目标，其余不动。

## 高频坑（真实教训，勿重蹈）

- **改 .cs 默认值对存量序列化组件无效**（序列化值优先）→ 一切写序列化值/资产；代码只是回退分支。
- **运行时 `AddComponent` 的组件没有序列化状态**：档案值必须在创建处或 `ApplyProfile` 注入；编辑模式改它无意义。
- **场景内嵌材质 Play 改动退出即丢**：别承诺"Play 调完自动保存"，档案才是持久层；面板 HelpBox 如实声明。
- **想调只有 `Shader.Find` 默认值的参数**：给组件开公共字段、`OnRenderImage` 每帧写材质，默认 = 原定档（零变化原则）。
- **预设必须协调**：跨多组参数时关联字段一起赋值（天空带变了雾色必须跟着），且以定档为基底覆盖差异项。
- **Play 每帧拖动批量写 1000+ 对象要轻**（只 Set 不 `SaveAssets`）；Save 只发生在按钮/模式切换。
- **拖动帧/提交帧分离**：滑条每帧触发 change，若每帧 `AssetDatabase.SaveAssets`（落盘 IO）+ 整组重建
  （~100 GameObject/帧 → GC 尖峰）= "一卡一卡"根因。拆法：拖动中（`GUIUtility.hotControl != 0`）只跑
  `ApplyLight`——经「材质注册表 + 触碰器闭包」改现有材质实例，不重建、不落盘；松手/按钮
  （`hotControl == 0`，用 `prevHotControl` 检测松手沿）才完整 `Apply` + `SaveAssets`。
  代价：结构类参数（数量/开关/调色板）松手时生效，面板 HelpBox 写明。
- **闭包捕获 for 循环变量必须快照**：`for (int i...)` 的 i 被 lambda 捕获后，循环结束所有闭包读到终值
  （实测：注册表触碰器全读到 i=count，拖动帧全部招牌同色）。循环内 `int si = i;` 再捕获。
- **材质注册表里的死亡条目**：整组重建后旧材质成 Unity 伪 null（C# 引用还在）——触碰前 `mat != null` 判空、
  重建入口 `Clear`、每次轻应用前 `RemoveWhere(m => m == null)` 清理。
- **免重建轻量路径要自检探针**：引导尾部 `[selftest]`（临时改值 → `ApplyLight` → 断言①材质实例仍存活=没重建
  ②值已变化 → 还原），随无头冒烟跑——拖动契约随版本回归，不靠手拖验证。
- **接线进场景**：档案引用要写到引导对象的序列化字段（编辑模式保存场景固化），Play 中接线不持久。
- **写资源文件（可选核对）**：手写 `.cs.meta` / `.asset.meta` 要克隆项目里合法 meta 并只换 guid，
  `userData: ` / `assetBundleVariant: ` 行尾空格与 CRLF 都要保留，否则 Unity 报 `Parser Failure`、组件变 missing script。
- **`EditorUtility.CopySerialized(Defaults())` 会把 `m_Name` 覆盖成空** → 报
  `Main Object Name '' does not match filename 'XxxProfile'`；拷贝后必须 `profile.name = "XxxProfile";` 再 `SaveAssets`
  （「恢复出厂」与批量同步脚本都要处理）。
- **`EditorGUILayout.Slider(SerializedProperty, …)` 只接受 float 属性** → 数量/段数等 int 字段用
  `EditorGUILayout.IntSlider`，否则面板一打开就报 "Slider requires a float property"。
- **语义参数在实例生命周期边界才生效**（回收/重建）→ HelpBox 写明过渡时长；不要为「看起来即时」每帧重建全部实例
  （会闪跳 + GC 尖峰）。

## 语义层在 Unity 的三处落点

| 位置 | 写法 |
|---|---|
| 档案 SO | 语义字段 + `ResolveXxx()` 纯函数；内参字段单独成组，配 `bool expertOverride` |
| 运行时组件 | 实例上放快照字段（`b.g` / `b.spinSpeed`…），在生成/回收时写一次，每帧只读 |
| EditorWindow | 只读展示调 `ResolveXxx()`；内参用 `EditorGUI.DisabledScope(!expertOverride)` 灰化 + HelpBox |

## 验收补充（Unity）

- [ ] Play 拖动三类参数（组件 / 材质 / 设置）全部即时上屏
- [ ] 编辑模式批量应用后重启工程，值仍在
- [ ] 完整面板：`HelpBox` 写明当前模式生效规则
- [ ] 回归自检探针（轻量路径不重建、开关×预设矩阵）随冒烟每次跑