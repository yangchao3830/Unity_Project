# 架构参考（优化即面板）

`SKILL.md` 的写法展开版。按需阅读对应小节。

## 目录

1. 运行时应用器（第 3 层）写法
2. 引导接线与常量回退（第 5 层）
3. 批量工具（第 4 层）写法
4. 非画面优化的映射
5. 预设设计守则
6. 验证协议
7. 语义参数化（结果量 → 代码推导）

---

## 1. 运行时应用器

引导类提供公共方法，面板与引导共用同一条生效链：

```csharp
// 引导类内 —— 档案优先 + 常量回退（创建处）
material.SetColor("_Tint", profile != null ? profile.tint : DEFAULT_TINT);

// 引导类内 —— 运行时即时应用（面板 Play 中拖动走这里）
public void ApplyProfile(<Name>Profile p)
{
    if (p == null) return;
    if (runtimeMaterial != null) runtimeMaterial.SetColor("_Tint", p.tint);   // 运行时创建的材质
    var comp = target != null ? target.GetComponent<TargetComponent>() : null;
    if (comp != null)
    {
        comp.enabled   = p.featureEnabled;
        comp.intensity = p.intensity;
    }
}
```

要点：

- 引导启动处调一次 `ApplyProfile`（运行时组件注入初值）；此后每次面板改动再调即增量更新。
- **引导时序坑**：若某些运行时对象在 `ApplyProfile` 调用之后才创建（晚于引导执行），
  创建处必须直接读档案（上面的三元式），不能只依赖启动时那一次调用。
- 组件公共字段 = 档案到组件的唯一通道；组件自身不读档案（保持无依赖、可独立测试）。

## 2. 引导接线与常量回退

- 引导对象加公共字段：`public <Name>Profile profile;`
- 面板 `OnEnable` 时若发现字段为空 → 赋值 + `MarkSceneDirty` + `SaveScene`（**编辑模式才持久**；
  Play 中接线要在面板 hint 里声明「退出后需重开面板固化」）。
- 常量回退不是「旧值」而是**交付定档值**：档案删除后行为 = 交付状态，而不是优化前状态。
- 静态总开关（如 `public static bool useFeature = true;`）保留硬回滚入口，
  档案的 enabled 字段与之相与（`comp.enabled = p.featureEnabled && useFeature`），两层开关互不吞并。

## 3. 批量工具

```csharp
// Editor 静态方法，面板与菜单共用
public static int ApplyProfileToTargets(<Name>Profile p, bool persist)
{
    if (p == null) return 0;
    foreach (var m in CollectTargets())          // 场景(含 inactive) + 资产，去重
    {
        m.SetFloat("_Param", p.param);
        m.SetColor("_Tint", p.tint);
        EditorUtility.SetDirty(m);
    }
    if (persist)   // Save 只发生在按钮，拖动链传 false
    {
        AssetDatabase.SaveAssets();
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.isDirty) EditorSceneManager.SaveScene(scene);
    }
    return count;
}
```

要点：

- `persist=false`（Play 即时）只 Set 不 Save；`persist=true`（编辑按钮）SetDirty + SaveAssets + SaveScene。
- 收集目标要含 inactive（`FindObjectsOfType<T>(true)`），并按引用去重，否则同一资产会被写多次。
- Play 中批量可达数千对象，保持纯内存写，单次尽量 < 50 ms。

## 4. 非画面优化的映射

| 优化类型 | 档案字段 | 批量应用目标 | 面板特有注意 |
|---|---|---|---|
| 画面 | 光照/雾/后处理/材质参数 | 材质 + 运行时组件 | 贴图生成参数需编辑模式重导入 |
| 玩法/手感 | 移速/跳跃力/冷却/掉率 | 玩法组件序列化值（场景内） | Play 中调数值会**污染当次对局**——面板声明「退出还原」 |
| 性能 | 视距/LOD 档/粒子密度/帧率上限 | `QualitySettings` / 组件字段 | 简单档给「性能/质量」两档预设而非滑条 |
| AI/平衡 | 权重/阈值表 | ScriptableObject 数据表 | 超专业档直接暴露原始表字段 |

玩法类最容易忽略的坑：参数影响的是**运行中的对局状态**（不是纯渲染），Play 即时改可能产生
非确定行为——面板必须在 hint 中写明「Play 内修改仅当次会话有效」。

## 5. 预设设计守则

- 预设 = **跨字段协调组合**，不是单参数快照。关联字段一起赋值（主色变 → 辅助色/环境色跟着变）。
- 每个预设都要落在交付坐标系内（基于定档值附近微调），不做风格断裂的大跳变。
- 预设 A 应等于交付定档（用户可一键回「作者推荐」）。
- 预设按钮写档案后走同一 `OnValuesChanged` 生效链——不搞私有通道。

## 6. 验证协议

1. **档案缺席回退**：临时改名档案 → 进 Play → 逐项比对 = 代码常量；恢复。
2. **Play 即时链**：运行时脚本改档案字段 + 调 `ApplyProfile` → 读回组件字段断言相等。
3. **编辑持久化**：批量按钮 → 重启工程 → 读取资产/场景值断言不变。
4. **出厂还原**：改乱 → 恢复按钮 → 逐字段与定档比对（`CopySerialized` 保证）。
5. **面板 UI 本身**：三档切换 + `Repaint` 后控制台零异常。

---

## 7. 语义参数化（结果量 → 代码推导）

用于「专业档已经像半个引擎」的场合：把参数从**驱动量**换成**结果量**，其余由代码推。

### 7.1 数据流

```
档案（语义字段） ──ResolveXxx()──▶ 实例快照（生成/重建/回收时算一次） ──每帧读快照──▶ 画面
        └──────────────▶ 面板只读展示（调同一批 Resolve，不产生新状态）
```

### 7.2 推导与快照

示例：用「能见度（米）+ 雾浓度（0~1）」两个结果量，推线性雾的起止距离——
换成你自己的度量，关键是**只在档案类里推一次**：

```csharp
// 档案类：唯一推导入口（纯函数，不读盘不改状态）
public void ResolveFog(out float start, out float end)
{
    if (expertOverride) { start = rawFogStart; end = rawFogEnd; return; }
    float visibility = Mathf.Clamp(visibilityMeters, 5f, 500f);   // 语义：多远开始看不清
    float density    = Mathf.Clamp(fogAmount, 0f, 1f);            // 语义：雾有多浓
    end   = visibility;
    start = visibility * (1f - density);                          // 浓度 1 → 从相机起雾
}
```

实例侧**只在生命周期边界求值**，把结果写进快照字段：

```csharp
void OnSpawn() {
    profile.ResolveFog(out var fogStart, out var fogEnd);
    renderSettings.fogStartDistance = fogStart;   // 快照
    renderSettings.fogEndDistance   = fogEnd;
}
```

### 7.3 目标量反推（落点 / 距离 / 起止）

当用户给的是「最终落在哪」而不是「初始速度多大」时，用**与运行时一致的模型**求解，并扣掉已知偏置：

```
1. 用运行时同一套积分/解析解求时间 T（有二次项就二分/牛顿，别近似）
2. 目标距离 D 扣掉起点外偏与固定偏移
3. 由 D 和 T 反解需要的初速度分量
```

不要用「一阶补偿」凑：忽略阻力这类项会导致实测与设定差 20% 以上。

### 7.4 门控 + 只读展示

```csharp
Field("expertOverride", "手动接管（忽略上面的结果量）");
using (new EditorGUI.DisabledScope(!profile.expertOverride))
{
    Field("rawParamA");
    Field("rawParamB");
}

// 专业档也放：调同一个 Resolve，既透明又不是第二事实源
profile.ResolveFog(out var fogStart, out var fogEnd);
EditorGUILayout.LabelField(
    $"推导：雾起 {fogStart:F1} m · 雾止 {fogEnd:F1} m", EditorStyles.miniLabel);
```

### 7.5 交付文档：参数集合表

| 语义量 | 聚合的内参 | 公式/映射 | 消费者 |
|---|---|---|---|
| 结果量 A（单位） | 驱动量 1 / 2 | 一行公式或映射区间 | 谁用它（应用器/组件） |
| 结果量 B（单位） | 驱动量 3 / 4 | 同上 | 同上 |

### 7.6 解耦自检

```csharp
float a0 = MeasureA(), b0 = MeasureB();
profile.paramA = 目标值; Apply(profile);
yield return WaitLifecycleBoundary();      // 等回收/重建，别用固定帧数
Debug.Log($"[decouple] A {a0:F2}→{MeasureA():F2}（应变）  B {b0:F2}→{MeasureB():F2}（应不变）");
```

容差要写死（建议 ≤10%），越界即失败；「只改一项、量其它项」是唯一可信的解耦证明。

### 7.7 判定

- 专业档里还有「要调另一个参数才看得出效果」的项 → 仍是内参层，没做完；
- 只有 1~2 个数可直接感知（如曝光、音量）时，不必建推导层。
