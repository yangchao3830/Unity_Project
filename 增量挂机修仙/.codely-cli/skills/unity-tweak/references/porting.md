# 各技术栈落地骨架

目标一致：**档案（事实源）→ Apply（幂等）→ 面板（三档）→ 常量回退 → 自检**。
下面只给最小可运行骨架，细节按项目惯例调整。

## Unity C#

```csharp
// 1) 档案：Assets/<Game>/Resources/<Name>Profile.asset
[CreateAssetMenu(fileName = "XProfile", menuName = "Game/X Profile")]
public class XProfile : ScriptableObject
{
    [Header("总开关")]
    public bool enabled = true;                 // 预设不得改它（除非是明确的"关闭"入口）
    [Header("形态")]
    [Range(0f, 1f)] public float amount = 0.5f; // 默认值 = 交付定档
}

// 2) 应用器：档案优先 / 常量回退 / 幂等
public static class X
{
    static XProfile _active;
    static XProfile Default => ScriptableObject.CreateInstance<XProfile>();
    public static XProfile Active => _active ??= Resources.Load<XProfile>("XProfile") ?? Default;

    public static void Bootstrap() { /* 建运行时资源、绑材质 */ Apply(Active); }
    public static void ApplyLight(XProfile p) { /* 只改现有实例的数值/属性 */ }
    public static void Apply(XProfile p) { ApplyLight(p); /* 结构性重建 */ }
    public static void SetVariant(bool on) { /* 主题/昼夜等外部状态 → Apply */ }
}

// 3) 面板：三档 + 预设 + 还原 + 拖动/提交分离
// 关键点：
//   - GUIUtility.hotControl != 0 → 只 ApplyLight；松手才 Apply + AssetDatabase.SaveAssets()
//   - 预设：先 CopySerialized(默认实例, 档案) 再覆盖差异项，然后重建 SerializedObject
//   - 预设按钮回调里强制 p.enabled = true
```

Unity 专用模板与更多坑：见 `unity.md`（落地分册）、`architecture.md`（写法展开）与 `../assets/` 下的档案/面板模板。

## Web / TypeScript

```ts
// 1) 档案：config/tuning.json（+ 代码内 DEFAULT 常量）
export const DEFAULTS = { enabled: true, amount: 0.5, speed: 0.35 } as const;
export type Tuning = typeof DEFAULTS;

// 2) 应用器：幂等，只写运行时对象（uniform / transform / DOM 变量）
export function apply(t: Tuning) {
  uniforms.amount.value = t.amount;
  uniforms.speed.value = t.speed;
  document.documentElement.style.setProperty('--tint', t.tint);
}

// 3) 面板：开发期 lil-gui / dat.GUI，三档用文件夹分组
//    - 拖动即 apply；松手（onFinishChange）才 localStorage.setItem
//    - 预设按钮：{ ...DEFAULTS, ...patch } 后再 apply
//    - URL 覆盖：?amount=0.8（上线可远程调，且可回滚为默认）

// 4) 自检（浏览器控制台/CI）
// assert(apply({...DEFAULTS}) 后 uniform 值 === DEFAULTS.*)
```

## Python / CLI

```python
# 1) 档案：dataclass + TOML/YAML
@dataclass
class Tuning:
    enabled: bool = True
    amount: float = 0.5      # 交付定档
    speed: float = 0.35

# 2) 应用器：纯函数，幂等
def apply(t: Tuning, rt) -> None:
    rt.amount = t.amount
    rt.speed = t.speed

# 3) 面板：argparse 覆盖 + 运行时 REPL 命令
#    --amount 0.8  /  :set amount 0.8  /  :preset aggressive  /  :reset
#    生效值启动时打印一行（事实源 + 最终值），便于回溯

# 4) 自检：pytest 断言默认值 apply 后 == 交付定档
```

## 跨栈通用规则

- 预设结构：`preset = {...DEFAULTS, ...delta}`，永远从定档出发。
- 任何「关闭」入口与「风格/档位」入口物理分开。
- 运行时生成的资源（纹理/网格/音频缓冲）要显式防回收，并在 apply 时校验绑定。
- 面板写档案后，立刻让内存视图与磁盘一致（重建序列化对象 / 重读配置）。
- 自检覆盖：开关×预设矩阵、幂等、常量回退、拖动路径存活。