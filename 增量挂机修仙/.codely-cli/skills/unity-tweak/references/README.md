# references 索引

本目录按「通用层 → 模块层」组织。**SKILL.md 必须先读**；下面的分册按当前任务按需取用，不必全读。

## 通用层（与引擎无关）

| 文件 | 内容 | 什么时候读 |
|---|---|---|
| [`contract.md`](contract.md) | 档案字段写法、Apply / `ResolveXxx()` 规范、反模式清单、回归自检与验收证据 | 动手写档案、应用器、自检之前 |
| [`porting.md`](porting.md) | Unity C# / Web TypeScript / Python CLI 三套最小可运行骨架 | 需要一份能直接抄的落地骨架时 |

## 模块层（按引擎 / 领域分册）

| 文件 | 覆盖范围 | 什么时候读 |
|---|---|---|
| [`unity.md`](unity.md) | Unity / 团结引擎：五层各自的载体、实施步骤、高频坑（序列化、接线、拖动帧、meta 手写）、Unity 验收补充 | 目标工程是 Unity / 团结引擎 |
| [`architecture.md`](architecture.md) | 写法展开：运行时应用器、引导接线与常量回退、批量工具、非画面优化映射、预设守则、验证协议、**语义参数化**（结果量 → 代码推导） | 需要具体实现写法或推导层细节 |
| [`particles.md`](particles.md) | 粒子：需求定位、层角色与空间/时间结构、参数化四规则、材质原则、引擎事实、通用坑表、验证协议 | 需求涉及粒子、拖尾、火花、烟、燃烧、爆炸、主题配色 |

## 模板（`../assets/`）

| 模板 | 用途 |
|---|---|
| [`../assets/TuningProfile.cs.txt`](../assets/TuningProfile.cs.txt) | 参数档案 ScriptableObject（含语义区 / 内参区 / `ResolveXxx()` 示例） |
| [`../assets/TuningPanel.cs.txt`](../assets/TuningPanel.cs.txt) | 三档 EditorWindow 面板（预设 / 应用 / 出厂还原 / 拖动帧分离 / 档位记忆） |
| [`../assets/particles/LayerTuning.cs.txt`](../assets/particles/LayerTuning.cs.txt) | 单层粒子参数类（跨效果通用） |

## 新增模块的约定

1. **一个模块一个 md**，直接放在本目录（如 `shaders.md`、`audio.md`、`web.md`），不建子目录、不再单独成技能。
2. 模块文档只管「这个领域怎么拆、怎么调、怎么验」；档案 / 面板 / Apply / 回滚一律指向 `../SKILL.md`，不复述通用铁律。
3. 模块文档开头写明适用范围、与通用层的关系、用到的模板路径。
4. **只写可迁移的方法与约束**：具体项目名、资产包名、一次性实测数值、业务耦合代码一律不写进技能。
5. **登记索引**：本文件的「模块层」表格 + `../SKILL.md` 末尾「参考」表格；README 的目录树同步更新。
