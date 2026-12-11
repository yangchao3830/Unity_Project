# TapTap 小游戏发布流程 v1.0

> 最后更新：2026-12-11（网页上传流程已实测跑通一次）

## 1. 固定配置（不要改）

| 项 | 值 |
|---|---|
| 开发者后台（包体管理页） | https://developer.taptap.cn/v3/528403/app/1102257/store/packages/mini-app |
| `developer_id` | 528403 |
| `app_id` | 1102257 |
| 游戏 | 超蝶 / 增量挂机修仙 |
| 发布形态 | **Tap 小游戏**（不是 H5，不是 APK/PC） |
| 包体目录 | `D:\WorkProjects\Build\增量挂机修仙\` |
| 包体文件 | `game.zip`（分包版为 `game_wasm_split.zip`） |
| 上传人 | YCXD |
| 最低基础库版本 | 2.4.0 |
| 是否分包 | 当前包不支持 WASM 分包 |

### 版本记录

| 版本号 | 包体 ID | 上传时间 | 大小 | 状态 |
|---|---|---|---|---|
| 0.0.1 | 756603 | 2026-12-08 20:57 | 4.20 MB | 测试通过 |
| 0.1.0 | 786365 | 2026-12-11 12:41 | 4.20 MB | 测试通过 |

## 2. 先分清形态，别接错文档

| 形态 | 说明 | 产物 | CLI 上传命令 |
|---|---|---|---|
| **Tap 小游戏** | WebGL 跑在 TapTap 客户端内，本项目用这个 | `game.zip` | `upload-mini-app-package` + `submit-mini-app-package` |
| H5 游戏 | H5 部署在 TapTap 平台域名下运行 | `xxx.zip`（一级一个文件夹 + `index.html`） | `upload-h5-package` |
| APK / PC | 原生包体 | `.apk` / `.zip` | `upload-apk` / `upload-pc-package` |

本项目是第一种。后台地址里带 `mini-app` 说明当前就在小游戏包体管理页。

## 3. 构建（团结端）

- 引擎：团结引擎 1.11.1，已装 `Packages/com.taptap.minigame`。
- 路径 A：`File → Build Settings` → 切到 **MiniGame** → Sub Platforms 里激活 **TapTap** → Build。
- 路径 B：菜单栏 `TapTap 小游戏 → 构建` → 填配置 → 生成 TapTap 小游戏。
- 产物落在构建目录：`game.zip`、`game_wasm_split.zip`，两个都可以直接上传。
- **坑**：`com.taptap.minigame` 不能和微信小游戏 SDK、MiniHost SDK 同时装在工程里，需要手动卸载另一个，建议 TapTap 渠道单开分支。
- 团结引擎内置的「自动上传至宿主平台」只对 MiniHost（UOS 小游戏宿主）生效，**不会传到 TapTap**，别勾错。

## 4. 网页上传流程（实测 2026-12-11）

前置：浏览器已登录 TapTap 开发者账号（`超蝶`），包体已构建完毕。

1. 打开包体管理页（见第 1 节 URL）。
2. 点右上角绿色 **「+ 上传包体」**（列表右上角还有一个「+ 上传小游戏包」，两者等价）。
3. 弹出系统文件选择框，默认会停在 `D:\WorkProjects\Build\增量挂机修仙`。
   - 在「文件名」框输入 `game.zip`，回车或点「打开」。
   - 若目录不对，粘贴完整路径 `D:\WorkProjects\Build\增量挂机修仙\game.zip`。
4. 弹窗显示上传进度（约 83% 时页面已在解析）。等进度条变成包体卡片：
   - 显示 `TapTap 小游戏`、包体 ID、大小、最低库版本、是否支持分包。
   - 右下角「包体解析中」消失即解析完成。
5. **核对版本号**（关键，见第 5 节）：
   - 页面会自动填入包体元数据里的版本号，本次读到的是 `0.1.0`。
   - 需要别的版本号，此时在「版本号」输入框直接改，提交后无法再改。
6. 点右下角绿色 **「提交包体」**。
7. 列表刷新，「共 N 个包体」加 1，新版本出现在第一行，状态「测试通过」。

> 本次实测结果：`0.1.0 / 786365 / 2026-12-11 12:41`。

## 5. 版本号规则与坑

- **版本号来自包体元数据，不是自动 +1**。本次包体自身是 `0.1.0`，页面就填 `0.1.0`，即使线上是 `0.0.1`。
- 想指定 `0.0.2` 这类补丁号：要么提交前手动改输入框，要么改工程里的版本号重新构建。
- **提交不可逆**：提交后版本号不能修改，只能删掉该包体重新上传。
- **上传前先确认包是刚构建的**。构建目录里的 `game.zip` 可能是旧包（本次才发现 12/8 构建、12/10 还在改代码的情况）。
- 版本号必须高于线上/已有开发版本，否则可能被拒或覆盖语义混乱。

## 6. CLI 自动化（已安装，推荐日常发版）

本机已安装 `@taptap/cli 2026.12.10`（2026-12-11 安装，`upload-mini-app-package --dry-run` 已验证通过）。

```bash
# 安装（已做过，换机器才需要）
npm i -g @taptap/cli --registry=https://registry.npmjs.org/

# 登录（浏览器 device code 授权，有效期 5 分钟）
taptap-cli auth status
taptap-cli auth login --no-wait --json

# 上传小游戏包体
taptap-cli upload-mini-app-package "D:/WorkProjects/Build/增量挂机修仙/game.zip" \
  --dev-id 528403 --app-id 1102257 --dry-run
# 确认后把 --dry-run 换成 --yes

# 创建开发版本（不可逆，版本号必须确认）
taptap-cli package-management submit-mini-app-package \
  --dev-id 528403 --app-id 1102257 \
  --data '{"artifact_id":"<上传返回的 miniAppArtifactId>","task_id":"<上传返回的 taskId>","package_version":"0.1.1"}'

# 查列表 / 查还缺什么
taptap-cli package-management list-mini-app-packages --dev-id 528403 --app-id 1102257 --data '{"page":1,"page_size":10}'
taptap-cli app analyze-status --dev-id 528403 --app-id 1102257
```

要点：

- 写操作一律先 `--dry-run`，再 `--yes`，两次用同一个 `--idempotency-key`。
- CLI 只负责到「创建开发版本 / 绑定包体」；**提审、协议、资质、上线必须人工**。
- 不要把我方的 `Server Secret` 交给任何人或写进代码。

## 7. 常见问题

| 现象 | 原因 | 处理 |
|---|---|---|
| 提示「包体不支持 WASM 分包」 | 构建时没开分包 | 到 TapTap 构建工具里开启分包重新出包；不影响先上传 |
| 包体解析失败 | zip 结构不对 / 文件名含非法字符 | 用 TapTap 构建工具重新出包，别手动压 |
| 版本号不是预期的 | 页面读的是包体元数据 | 提交前手动改，或改工程版本号重新构建 |
| 上传后列表没变 | 只完成文件上传，还没创建开发版本 | 等解析完成再点「提交包体」 |
| 网页操作很慢 | 4.2 MB 包约十几秒 | 正常，等「包体解析中」消失 |

## 8. 提审前还要补齐的东西（与上传无关）

上传成功 ≠ 可上架。后台还有这些硬门槛：

- 隐私保护及权限设置（已配置）
- 网络域名（已配置 4 个合法域名：request / socket / upload / download / udp / tcp）
- **最低基础库版本（未配置）** ← 当前唯一明确缺项
- 游戏资质 / 版号 / ICP 备案（个人开发者只能试玩）
- 生成式 AI 接入声明、适龄分级、隐私检测
- 提交审核 → 审核通过 → 执行上线（三步分离）

## 9. 子代理 `taptap-publisher`

已封装为 Codely 子代理，日常发版直接派它干活，不用重新解释流程。

- 定义文件：`C:\Users\Administrator\.codely-cli\agents\taptap-publisher.toml`
- 查看：`codely agents list`（应显示 `taptap-publisher [enabled] (user)`）
- 模型：`codely-basic`，只跑 CLI，不需要视觉能力
- 工具：`run_shell_command` / `read_file` / `list_dir` / `glob_file_search` / `grep`

**它能做**：检查 CLI 与登录 → 核对 `game.zip`（超过 24 小时会先问）→ 查当前版本 → `--dry-run` 预演 → `--yes` 上传 → 轮询解析状态 → 创建开发版本（提交包体）→ 重新查列表复核。

**它不能做**（已写进硬规则）：

- 不提审、不上线、不同意协议、不碰资质
- 不改工程、不重新构建、不打印 token

**版本号规则**：任务里给了就直接用；没给就取最新版本 patch +1（如 0.1.0 → 0.1.1）并先向你确认。提交后不可改，只能删包重传。

**用法示例**：

```text
用 taptap-publisher 把 game.zip 传到 TapTap 并提交开发版本，版本号 0.1.1
```

也可以省略版本号，子代理会提议一个递增版本再等你确认。

注意：首次运行会要求你在浏览器完成一次授权（device code 5 分钟内有效），授权结果会保存在 `C:\Users\Administrator\.taptap-cli\taptap.json`，之后复用。

