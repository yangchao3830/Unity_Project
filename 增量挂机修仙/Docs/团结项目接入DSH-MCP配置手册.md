# 团结（Tuanjie）项目接入 DSH/DPH 的 MCP 配置手册

> 目的：新建团结项目时，按本文配置一遍，就能让 DPH/DSH 里的 Agent 直接操作团结编辑器（读层级、批量改场景、跑菜单命令、截图、执行代码）。
> 结论来源：本项目（`AI_Test`）已于 **2026-11-17 实测打通**，文中配置项、端口、日志、工具清单均为现场核对，不是照抄文档。

---

## 0. 一句话版本

团结端只要三件事：**装包 → 装 Python/uv → 编辑器里 Auto-Setup + Start Bridge**；DSH 侧加一条 HTTP MCP server 指向 `http://127.0.0.1:8080/mcp`。

```
DPH/DSH Agent
   │  MCP (Streamable HTTP)
   ▼
http://127.0.0.1:8080/mcp        ← Python MCP server（uvx 拉起，uvicorn 监听）
   │  WebSocket  /hub/plugin
   ▼
团结编辑器 + com.coplaydev.unity-mcp 包   ← 每个项目注册为一个 plugin
```

| 侧 | 配什么 | 必须 |
| --- | --- | --- |
| 团结项目 | `Packages/manifest.json` 加 MCP for Unity 包 | ✅ |
| 本机 | Python 3.10+、uv（uvx） | ✅ |
| 团结编辑器 | `窗口 > MCP for Unity`：Auto-Setup / Start Bridge / HTTP 传输 | ✅ |
| DSH 侧 | 一条 MCP server 记录（HTTP，`.../mcp`） | ✅ |
| 项目内 | `AGENTS.md`、截图/日志目录约定 | 建议 |

---

## 1. 实测基线（本机、本项目）

| 项 | 值 |
| --- | --- |
| 团结编辑器 | `2022.3.62t18`（Tuanjie `1.11.1`） |
| MCP 包 | `com.coplaydev.unity-mcp@10.3.0`（OpenUPM） |
| 包最低编辑器要求 | `2021.3` |
| 传输方式 | HTTP（Local），默认开启（`MCPForUnity.UseHttpTransport` 缺省 `true`） |
| MCP 端点 | `http://127.0.0.1:8080/mcp` |
| 服务状态文件 | `Library/MCPForUnity/RunState/mcp_http_8080.pid`（当前 PID `3540`） |
| 服务日志 | `Library/MCPForUnity/Logs/server-launch-8080.log`、`server-manual.log` |
| 编辑器注册名 | `Plugin registered: AI_Test (<项目hash>)` |
| 注册工具数 | **36 个**，工具组 `animation / asset_gen / core / docs / probuilder / profiling / scripting_ext / testing / ui / vfx` |

日志里可作验证的两行（`server-launch-8080.log`）：

```
INFO:     Uvicorn running on http://127.0.0.1:8080 (Press CTRL+C to quit)
INFO:     127.0.0.1:57857 - "WebSocket /hub/plugin" [accepted]
```

> 别混：`cn.tuanjie.codely.bridge`（默认端口 **25916**）是团结自带的 AI TCP 桥，和本文的 MCP 桥是两套东西。

---

## 2. 团结端配置

### 2.1 包依赖

`Packages/manifest.json` 两段：OpenUPM 作用域 + 包：

```json
{
  "scopedRegistries": [
    {
      "name": "package.openupm.com",
      "url": "https://package.openupm.com",
      "scopes": ["com.coplaydev"]
    }
  ],
  "dependencies": {
    "com.coplaydev.unity-mcp": "10.3.0"
  }
}
```

- `scopes` 必须包含 `com.coplaydev`，否则团结的包管理器不会去 OpenUPM 查。
- 版号**写死**，团队统一；不同小版本的工具名/参数会漂。
- 依赖自动带 `com.unity.nuget.newtonsoft-json@3.0.2`、`com.unity.test-framework@1.1.31`。
- 团结自有源 `https://packages.tuanjie.cn` 与此并存，不冲突；`packages-lock.json` 里能看到 `source: registry` 即解析成功。

### 2.2 本机运行环境

MCP 服务实际是 Python 进程，由 `uvx` 拉起：

| 依赖 | 要求 | 备注 |
| --- | --- | --- |
| Python | 3.10+ 且在 PATH | 缺失时面板提示 "Install Python 3.10+" |
| uv / uvx | 在 PATH，或 `%USERPROFILE%\.local\bin\uv.exe` | 也可在面板 Advanced Settings 指定 uvx 路径 |
| git | 可选 | 仅 git URL 安装方式需要 |

首次 Auto-Setup 会用 uvx 从 PyPI 拉 `mcpforunityserver`，**需联网一次**，之后走本地缓存。

等价的启动命令（面板 "HTTP Server Command" 折页会显示同样内容）：

```bash
uvx mcpforunityserver --transport http --http-url http://127.0.0.1:8080 --project-scoped-tools
```

### 2.3 编辑器内四步

菜单 `窗口 > MCP for Unity`（英文 `Window > MCP for Unity`），快捷键 `Ctrl+Shift+M`：

1. **Server Status** → 点 **Auto-Setup**：检查 Python/uv、拉起服务、确认连通；显示 `Connected ✓` 即可。
   - 显示 `Not Installed`：点 **Rebuild MCP Server**，或 **Verify again**。
2. **Unity Bridge** → 显示 `Stopped` 就点 **Start Bridge**，直到 `Running`。
3. **传输方式** → **HTTP（Local）**，基址 `http://127.0.0.1:8080`；客户端要填的端点是 **`http://127.0.0.1:8080/mcp`**。
   > 包内 README 那句 "MCP 6500" 是旧值，10.3.0 默认 8080，以面板显示为准。
4. **MCP Client Configuration** → 列表里没有 DSH，点 **Manual Setup** 复制 JSON，贴到 DSH 侧（见第 4 节）。

可选项：**Script Validation** 选 `Standard` 即可（`Strict` 需 Roslyn）。

### 2.4 项目内约定（建议一起复制）

| 文件/目录 | 作用 |
| --- | --- |
| `AGENTS.md`（项目根） | 给 Agent 的行为约定：非必要不截图、合并 `batch_execute`、不改 `Assets/` 脚本、一任务一会话、焦点策略 |
| `Library/MCPForUnity/Captures/` | 截图落盘位置（`Library/` 已被忽略，不进仓库） |
| `Assets/UnityMCP/Log/` | 工具调用日志（面板 Advanced 里开 "Log every MCP tool execution"） |
| `.gitignore` | 确认忽略 `Library/`、`Temp/`、`Logs/`、`obj/`、`Assets/UnityMCP/Log/` |

---

## 3. 端口与 EditorPrefs 对照

这些是本机 EditorPrefs（换机器要重配），不是项目文件：

| 用途 | 默认值 | 键 |
| --- | --- | --- |
| 编辑器 ↔ 服务 socket | `6400`（占用会自动顺延） | `MCPForUnity.UnitySocketPort` |
| MCP HTTP 基址（Local） | `http://127.0.0.1:8080` | `MCPForUnity.HttpUrl` |
| MCP HTTP 基址（Remote） | 空 | `MCPForUnity.HttpRemoteUrl` |
| 是否 HTTP 传输 | `true` | `MCPForUnity.UseHttpTransport` |
| 传输作用域 | `local` | `MCPForUnity.HttpTransportScope` |
| 打开编辑器自动起桥 | 建议 `true` | `MCPForUnity.AutoStartOnLoad` |
| `batch_execute` 单批上限 | 包默认 | `MCPForUnity.BatchExecute.MaxCommands` |
| 调试日志 | `false` | `MCPForUnity.DebugLogs` |
| uvx 路径覆盖 | 空 | `MCPForUnity.UvxPath` |

端点固定规则：基址 + `/mcp`；另有 `/register-tools`（自定义工具注册，一般不用）。

---

## 4. DSH 侧配置

DSH 的连接方是 `dsh-mcp-client`（MCP 客户端桥），一条 server 一条记录，工具以 `mcp__<server名>__<工具名>` 暴露。

**首选：Streamable HTTP**

| 字段 | 值 |
| --- | --- |
| 名称 | `UnityMCP`（建议固定，工具前缀就靠它） |
| 传输 | `http` / `streamable http` |
| URL | `http://127.0.0.1:8080/mcp` |
| Headers | 无（本机回环） |

```json
{
  "mcpServers": {
    "UnityMCP": {
      "type": "http",
      "url": "http://127.0.0.1:8080/mcp"
    }
  }
}
```

**备选：stdio**（不开 HTTP 服务时）

```json
{
  "mcpServers": {
    "UnityMCP": {
      "type": "stdio",
      "command": "C:\\Users\\<你>\\.local\\bin\\uvx.exe",
      "args": ["mcpforunityserver", "--transport", "stdio"]
    }
  }
}
```

> DSH 对 stdio 的 `command` 要求**绝对路径**，不能只写 `uvx`。

**ACP 方式**（脚本跑自动化）：`session/new` 的 `mcpServers` 里加 `{ "name": "UnityMCP", "type": "http", "url": "http://127.0.0.1:8080/mcp" }`。

---

## 5. 新项目复用清单

**改文件（2 处）**

- [ ] `Packages/manifest.json`：`scopedRegistries` 加 `com.coplaydev` scope，`dependencies` 加 `"com.coplaydev.unity-mcp": "10.3.0"`
- [ ] 复制本项目 `AGENTS.md` 到新项目根（按新项目需要微调）

**环境（1 次，机器级）**

- [ ] `python --version` ≥ 3.10
- [ ] `uvx --version` 可执行（否则装 uv 或在面板指定路径）

**编辑器（3 下）**

- [ ] `窗口 > MCP for Unity` → **Auto-Setup** → Connected
- [ ] **Start Bridge** → Running
- [ ] **MCP Client Configuration** → **Manual Setup** → 复制 JSON

**DSH（1 条）**

- [ ] 加 server：`UnityMCP` / HTTP / `http://127.0.0.1:8080/mcp`

**验收（任选其一）**

- [ ] DSH 里出现 `mcp__UnityMCP__*` 工具（`batch_execute`、`manage_scene` 等）
- [ ] 让 Agent 读一次层级 / 跑一次 `batch_execute`，有返回
- [ ] 看 `Library/MCPForUnity/RunState/mcp_http_8080.pid` 存在，且日志有 `WebSocket /hub/plugin [accepted]`

> 多项目并行：每个项目会以项目名注册成不同 plugin，但共用同一个 8080 服务；要隔离就给第二个项目的 `MCPForUnity.HttpUrl` 换端口（如 8081），DSH 侧再加一条对应 URL 的 server。

---

## 6. 排错顺序

| 现象 | 先查 |
| --- | --- |
| 面板 `Not Installed` | Python/uv 是否在 PATH；Rebuild MCP Server / Verify again |
| Bridge 起不来 | 8080 是否被占（`mcp_http_8080.pid` 里的进程是否还活着）；是否开了多个团结实例 |
| DSH 连不上 | URL 是否带 `/mcp`；是否误填 `:6400`（那是编辑器 socket） |
| 工具出现但调用报错 | 开 Debug Logs，看 `Assets/UnityMCP/Log/mcp.log` 与 `Library/MCPForUnity/Logs/` |
| 调用慢（~400ms/批） | 团结在后台被引擎节流，切前台即恢复（前台 20–80ms/批） |
| 改 `Assets/` 脚本后断开 | 域重载触发重连，等 3–5 秒，别连点 |
| 装包失败 | `scopes` 写错 / 访问不到 `package.openupm.com` |

---

## 7. URL 速查

| 用途 | URL |
| --- | --- |
| MCP JSON-RPC（DSH 填这个） | `http://127.0.0.1:8080/mcp` |
| HTTP 基址（面板里填） | `http://127.0.0.1:8080` |
| Unity 插件接入（内部） | `ws://127.0.0.1:8080/hub/plugin` |
| 编辑器 socket（内部，勿当 MCP URL） | `127.0.0.1:6400` |
| 团结自带 Codely 桥（无关） | `127.0.0.1:25916` |

---

维护：升级 MCP 包时更新第 1 节版本号与工具数；端口只在面板改，改完同步 DSH 侧 URL。
