# 团结项目 MCP 接入说明（精简版）

> 完整版见 `Docs/团结项目接入DSH-MCP配置手册.md`。本页只保留新项目接入必须做的部分。

## 链路

```
DPH/DSH Agent ──MCP(HTTP)──> http://127.0.0.1:8080/mcp
                              └─ Python MCP server（uvx 拉起）
                                   └──WebSocket /hub/plugin──> 团结编辑器 + unity-mcp 包
```

## 四步接入

1. **装包**：把 `manifest.snippet.json` 的两段并进 `Packages/manifest.json`（OpenUPM 作用域 + `com.coplaydev.unity-mcp`），版号写死。
2. **装环境**：Python 3.10+ 在 PATH；`uvx` 可执行（或在面板 Advanced 里指定路径）。首次置备需联网拉 `mcpforunityserver`。
3. **开编辑器**：`窗口 > MCP for Unity` → **Auto-Setup**（到 `Connected ✓`）→ **Start Bridge**（到 `Running`）→ 传输选 **HTTP（Local）**。
4. **连 DSH**：加一条 MCP server：

```json
{
  "mcpServers": {
    "UnityMCP": { "type": "http", "url": "http://127.0.0.1:8080/mcp" }
  }
}
```

工具会以 `mcp__UnityMCP__<工具名>` 出现。

## 端口速查

| 用途 | 值 |
| --- | --- |
| MCP JSON-RPC（DSH 填这个） | `http://127.0.0.1:8080/mcp` |
| HTTP 基址（面板里填） | `http://127.0.0.1:8080` |
| 编辑器 socket（内部） | `127.0.0.1:6400` |
| 服务状态 / 日志 | `Library/MCPForUnity/RunState/`、`Library/MCPForUnity/Logs/` |

> 别把 `6400` 当 MCP 地址；`25916` 是团结自带 Codely 桥，与此无关。

## 常见问题

| 现象 | 处理 |
| --- | --- |
| 面板 `Not Installed` | 查 Python/uv 是否在 PATH，点 Rebuild MCP Server |
| Bridge 起不来 | 8080 被占；关掉重复的团结实例，或换端口后同步改 DSH URL |
| DSH 连不上 | URL 少了 `/mcp`，或误填 `:6400` |
| 工具报错 | 面板开 Debug Logs，看 `Assets/UnityMCP/Log/mcp.log` |
| 每批约 400ms | 团结在后台被节流，切前台即恢复 |
| 改脚本后断连 | 域重载重连，等 3–5 秒 |
