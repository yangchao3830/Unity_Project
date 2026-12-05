# 字体字符集说明

> 由 `Tools > UI > 导出字体字符集` 自动生成，共 **757 个字符**。
> UI 文案或配置表改动后重跑该菜单即可更新。

## 用法（TMP Font Asset Creator / Font Asset 生成）

1. 打开 `Window > TextMeshPro > Font Asset Creator`（或 TextCore 的 Font Asset 生成器）
2. Source Font File 选 `Assets/_Project/Fonts/Body/思源黑体-Regular.otf`
3. Character Set 选 **Characters from File**，文件选 `ConfigSource/GameCharacters.txt`
4. Atlas Resolution 建议：1024×1024 起步（当前字符量够用）；Sampling Point Size 40~72
5. Render Mode 选 **SDFAA**，Padding 4~6
6. Generate → Save 到 `Assets/_Project/Fonts/Body/思源黑体-Regular SDF.asset`（覆盖或另存）
7. 生成后把 Text Settings 的默认字体指过去（或者告诉我，我来接）

## 注意

- 必须用 **Static** 模式生成：动态模式会把 8MB 的 .otf 打进包，且 WebGL 上首帧会卡。
- 静态生成后源字体引用可以置空，包体只剩图集（1024² Alpha8 ≈ 1MB）。

## 字体缺失的字形

无。思源黑体-Regular 覆盖了当前字符集的全部字形。
