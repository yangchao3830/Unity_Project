# 本项目 MCP 接入状态（增量挂机修仙）

> 按 `Docs/templates/团结项目模板` 配置，2026-11-17 现场核对。完整原理与排错见 `Docs/团结项目接入DSH-MCP配置手册.md`。

## 1. 落地清单

| 项 | 位置 | 状态 |
| --- | --- | --- |
| OpenUPM 作用域 + MCP 包 | `Packages/manifest.json`（`com.coplaydev` / `com.coplaydev.unity-mcp: 10.3.0`） | ✅ 已写入，编辑器已解析 |
| 包已下载 | `Library/PackageCache/com.coplaydev.unity-mcp@10.3.0`、`Packages/packages-lock.json` | ✅ |
| Agent 行为约定 | `AGENTS.md`（项目根，模板原样） | ✅ |
| 接入说明 / 验收清单 | `Docs/templates/团结项目模板/` | ✅ |
| 完整手册 | `Docs/团结项目接入DSH-MCP配置手册.md` | ✅ |
| 编辑器侧（机器级 EditorPrefs） | `AutoStartOnLoad=1`、`HttpUrl=http://127.0.0.1:8080`、`SetupCompleted=1` | ✅ 沿用 AI_Test 已配好的机器级设置 |
| 编辑器 Auto-Setup / Start Bridge | 打开本项目后自动拉起（AutoStartOnLoad） | ✅ 实测无需手动点 |
| DSH 侧 MCP server | `%USERPROFILE%\Documents\deepseek-harness\default-workspace\coplaydev-unity-mcp\cordis.patch.yml` | ✅ `serverName: UnityMCP`、`streamable-http`、`http://127.0.0.1:8080/mcp` |

## 2. 实测结果（2026-11-17 13:40 左右）

| 检查 | 结果 |
| --- | --- |
| 团结编辑器 | `2022.3.62t18`（Tuanjie 1.11.1），项目 `增量挂机修仙` |
| MCP 服务进程 | `%LOCALAPPDATA%\UnityMCP`，PID 20172（`Library/MCPForUnity/RunState/mcp_http_8080.pid`） |
| 服务端版本 | `mcp-for-unity-server 3.4.11`，`initialize` 返回 200 |
| 编辑器注册 | 日志 `Plugin registered: 增量挂机修仙 (c7e6b0b1a77362d1)`，`mcpforunity://instances` 里 1 个实例 |
| 工具数 | 49 个（含 `batch_execute`、`manage_scene`、`manage_gameobject`、`read_console`…） |
| 真实调用 | `manage_scene(action=get_hierarchy)` 正常返回 SampleScene 的 `Main Camera` |
| 编译状态 | `compilation.is_compiling=false`，`read_console` 错误 0 条 |

## 3. 还需要做的一步（DSH 侧生效）

MCP 客户端插件在 **harness 启动时**连接服务器。本次配置期间 DSH 已启动、而 8080 尚未起来，所以当前会话没有 `mcp__UnityMCP__*` 工具。

1. 完全退出并重开 DeepSeek Harness（团结保持开着，桥是 `Running`）。
2. 新会话里确认工具列表出现 `mcp__UnityMCP__batch_execute`、`mcp__UnityMCP__manage_scene` 等。
3. 让 Agent 读一次层级，能返回即验收通过。

> 配置里 `failOnStartupError: false`：即使启动时团结没开，harness 也能正常启动，客户端会按退避策略重连（约 10 次），团结开起来后工具会自动补上。

## 4. 日常使用注意

- 端口只在 `窗口 > MCP for Unity` 面板改；改了要同步 DSH 侧 `url` 与本文档。
- 后台失焦时单批约 400ms，切前台后可到 20–80ms（见 `AGENTS.md` 第 2、4 节）。
- 服务日志：`%LOCALAPPDATA%\UnityMCP\Logs\unity_mcp_server.log` + `Library/MCPForUnity/Logs/`。
- 多项目并行：第二个项目的 `MCPForUnity.HttpUrl` 换端口（如 8081），DSH 侧再加一条对应 server 记录。

### 4.1 客户端断开时的兜底（2026-11-18 会话 4 实测有效）

DSH 侧 MCP 客户端只在 harness 启动时连服务器；如果那时桥没起来，本会话就没有 `mcp__UnityMCP__*` 工具（`list_mcp_resources` 报 `server is disconnected`），但 **Unity 侧服务本身是好的**。

兜底：项目根的 `Library/mcp.ps1` 用 pwsh 直接走 JSON-RPC 调 `http://127.0.0.1:8080/mcp`：

```powershell
Get-Content Library\mcp.ps1 -Raw | Invoke-Expression   # 需用 iex：执行策略不许 dot-source 未签名脚本
Invoke-UnityTool -Name read_console -Arguments @{ action='get'; types=@('error'); count=20 }
Invoke-UnityTool -Name execute_code -Arguments @{ action='execute'; code='return "hi";' }
Invoke-UnityTool -Name execute_menu_item -Arguments @{ menu_path='Tools/配置/导出全部表' }
```

两个坑（脚本里已处理，自己重写时注意）：

1. **请求体要按 UTF-8 字节发**：默认按 Latin-1 发，中文菜单名会变成 `Tools/??/?????` 报“no menu named”。
2. **响应要按 UTF-8 解码**（`RawContentStream`）：缺 charset 时 pwsh 按 Latin-1 解，中文日志全是乱码。
3. `execute_code` 的代码是**方法体**（不是类），没有隐式 `using`：`UIDocument` / `VisualElement` / `Q<T>` 都要写全名（`UnityEngine.UIElements.UQueryExtensions.Q<T>(root, "名字")`），且只支持 C# 6 语法（CodeDom）。
