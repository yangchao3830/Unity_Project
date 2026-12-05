# 团结项目模板包（DSH / DPH MCP 接入）

给新建团结（Tuanjie）项目用的一套最小接入资料：让 DSH/DPH 里的 Agent 能直接操作团结编辑器。

## 文件说明

| 文件 | 用途 | 放哪 |
| --- | --- | --- |
| `AGENTS.md` | Agent 行为约定（截图、速度、焦点、工具边界、验收） | 新项目**根目录** |
| `MCP接入说明.md` | 四步接入 + 端口速查 + 常见问题 | 给接入的人看，放哪都行 |
| `manifest.snippet.json` | 包依赖片段，粘进 `Packages/manifest.json` | 参考用 |
| `验收清单.md` | 勾选式验收，配完照着跑 | 给接入的人看 |

## 三步用起来

1. **并入依赖**：把 `manifest.snippet.json` 的 `scopedRegistries`（含 `com.coplaydev`）和 `com.coplaydev.unity-mcp` 依赖并进新项目的 `Packages/manifest.json`。
2. **开桥**：打开团结项目 → `窗口 > MCP for Unity` → **Auto-Setup**（`Connected ✓`）→ **Start Bridge**（`Running`）。
3. **接 DSH**：加一条 MCP server（HTTP，`http://127.0.0.1:8080/mcp`），然后把 `AGENTS.md` 拷到项目根，按 `验收清单.md` 勾一遍。

## 维护

- 升级 `com.coplaydev.unity-mcp` 时，同步改 `manifest.snippet.json` 的版号，以及 `AGENTS.md` 第 0 节里提到的端口/端点。
- 端口只在编辑器面板里改，改完同步 DSH 侧 URL 与本文档。
- 完整背景与排错见项目内 `Docs/团结项目接入DSH-MCP配置手册.md`。
