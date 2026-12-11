# 项目约定（DSH / DPH Agent）

## 0. 连接前提（新项目先核对）
- MCP 端点：`http://127.0.0.1:8080/mcp`（以 `窗口 > MCP for Unity` 面板显示为准）
- 包：`com.coplaydev.unity-mcp`（团队统一版本，见 `manifest.snippet.json`）
- 编辑器侧：`窗口 > MCP for Unity` → **Auto-Setup** → **Start Bridge** → 状态 `Running`
- 连不上时先看 `Library/MCPForUnity/RunState/`、`Library/MCPForUnity/Logs/`，不要反复重试

## 1. 截图策略（默认）
- **非必要不截图**。只有用户明确要求，或视觉效果无法用数据/日志确认时才截图。
- 截图保存到 `Library/MCPForUnity/Captures`，**不写入 `Assets/`**。
- 截图仅用于参考时，展示/读取后立即删除源文件（聊天附件仍可回看）。
- 需要保留某张图时，由用户明确说明。

## 2. 速度优先
- 多条场景操作合并为**一次** `batch_execute` 调用。
- 不做多余的读状态、重复校验、来回截图。
- 不修改 `Assets/` 内的脚本/资源（会触发域重载，3–5 秒）。
- 团结在前台时单批约 20–80ms；失焦时约 400ms（引擎后台节流，无参数可调）。

## 3. 上下文与输出
- **一个任务一个会话**：任务完成后新开会话，避免长对话累积导致每轮输入变大、响应变慢。
- **工具返回精简**：分页读取、`include_image:false`、不重复读层级/资源；成功时只看必要字段，失败时才取详细输出。

## 4. 焦点策略
- **单批操作**：不切焦点，直接在后台执行（每批约 400ms）。
- **同一轮需要 ≥2 批操作**：执行前把团结切到前台一次，并保持到本轮结束。
  - 切换方式：`(New-Object -ComObject WScript.Shell).AppActivate((Get-Process Tuanjie).Id)`
  - 首次切换约 300ms，之后每批 20–80ms，多批时明显更快。
- 只在必要时切焦点，避免频繁打断用户；操作完成后是否归还焦点，按当轮任务决定。

## 5. 场景与资源操作
- 临时对象、测试对象用后即删，并保存场景。
- 临时文件只写 `Library/`，不污染 `Assets/`。
- 批量删除/创建前先确认当前层级，避免误删。

## 6. 工具使用边界（先问再做）
以下动作即使工具支持，也要先跟用户确认：
- 删除/覆盖 `Assets/` 下的资源、预制体、场景
- 新增或修改 C# 脚本（会触发域重载，打断当前操作流）
- 改 `ProjectSettings/`、`Packages/manifest.json`、构建设置
- 进入/退出 Play 模式、执行构建/打包、切换平台
- `batch_execute` 中夹带删除命令时，先把将要删除的对象列给用户看

## 7. 新项目接入验收（配好后跑一遍）
- DSH 侧能看到 `mcp__<server名>__*` 工具（如 `batch_execute`、`manage_scene`）
- 让 Agent 读一次层级 / 跑一次 `batch_execute`，有正常返回
- `Library/MCPForUnity/RunState/mcp_http_8080.pid` 存在，日志有 `WebSocket /hub/plugin [accepted]`

## 8. 代码注释
- 中文注释，只在关键处写：类/关键方法的意图、非显然的约束、踩过的坑。
- 只写「为什么」，不写「做什么」的复述；显而易见的代码不注释。
- 改行为同步改相关注释；不删除与本轮改动无关的注释。

## 9. 版本控制分工
- Agent 负责本地 `git add` + `git commit`，标题用中文并带类型前缀（功能 / 修复 / 重构 / 文档 / 配置）。
- 只提交本次改动相关文件；不 `git push`、不改 remote —— 推送由用户在 GitHub Desktop 完成。

## 10. 闲置生成图片归档（不直接删除）
- 项目中 AI 生成、但界面上已不再需要的图片（UI 底图 / 参考图 / 效果图等），判定为闲置后**不直接删除**，统一移到桌面 `AI生成参考图片` 文件夹归档，方便日后回退或复用。
  - 目标路径：`%USERPROFILE%\Desktop\AI生成参考图片\`
  - 移动时把同名 `.meta` 一起移走，避免遗留孤儿 meta。
  - 移动后必须清理仍指向它的引用（USS/UXML 的 `project://database`、C# 的 `AssetDatabase.LoadAssetAtPath` 等），再刷新编辑器，确认 Console 0 error / 0 warning。
- 判定「闲置」的前提：该资源不在构建依赖闭包内（构建场景 + `Resources` + `StreamingAssets`），且全项目无字符串加载、USS/UXML 引用。破坏性操作前先把清单列给用户确认。

## 11. UI 下拉框 / 滚动条统一规范（项目记忆）
- 本项目通用下拉框 = `Assets/_Project/UI/Styles/DesignSystem.uss` 中的**古金圆条**（深色轨道 + 金色滑块，隐藏默认上下箭头）。所有 UI 生成滚动列表 / 下拉框必须使用这套样式，禁止保留 UI Toolkit 默认的白色 / 灰色滚动条。
- 已接入的选择器：`#panel-list`（各面板主列表）、`.quest-detail-list`（任务分组子集）、`.market-inv-scroll`（背包）、`.artifact-fuse-list`（法宝融合）。
- 新建列表：UXML 或 C# 里给 `ScrollView` 挂 `.gold-scroll` 类即可复用通用样式；已在上述选择器内的列表不要重复挂。生成 UI 前先按本条核对，不要另造一套白条样式。

## 12. TapTap 小游戏发布（项目记忆）

**配置（固定，不要猜）**

- 包体管理页：`https://developer.taptap.cn/v3/528403/app/1102257/store/packages/mini-app`
- `developer_id = 528403`，`app_id = 1102257`，游戏「超蝶 / 增量挂机修仙」
- 形态：**Tap 小游戏**（不是 H5、不是 APK），上传 `game.zip`
- 包体目录：`D:\WorkProjects\Build\增量挂机修仙\`（`game.zip` / `game_wasm_split.zip`）

**发版时必须注意**

- 页面自动填的版本号来自**包体元数据**，不是自动 +1；要指定版本需在提交前改输入框。
- 「提交包体」后版本号不可改，只能删除重传。
- 上传前先确认 `game.zip` 是**刚构建**的，构建目录里可能留着几天前的旧包。
- 团结引擎的「自动上传至宿主平台」只对 MiniHost 生效，不会传到 TapTap。

**完整流程与 CLI 备选**：见 `Docs/10_TapTap小游戏发布流程_v1.0.md`。

**子代理**：日常发版直接派 `taptap-publisher`（`~/.codely-cli/agents/taptap-publisher.toml`），它用 `taptap-cli` 完成「上传 → 解析 → 创建开发版本（提交包体）」，不提审、不上线。版本号：任务里给了直接用，没给就 patch +1 并先确认。本机已装 `@taptap/cli`，首次运行需浏览器授权一次。
