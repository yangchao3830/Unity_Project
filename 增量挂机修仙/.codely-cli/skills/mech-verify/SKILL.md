---
name: mech-verify
description: 机械验证派发——C# 改完后由 unity-worker 触发「导表 → 编译 → EditMode 全量测试」，mech-worker 轮询 summary 并汇报 failed / firstFailure（两者均 codely-basic，0.12x），主模型只负责判断与修复。当用户说「跑一下测试 / 验证一下 / 回归一下 / 看看挂了没有」，或主模型刚改完 C# 需要落地验证时使用。
---
# 机械验证派发（mech-verify）

把「改完代码后的机械验证」从主模型剥离出去，降低 token 成本；主模型只保留**触发**和**判断/修复**两件事。

## 0. 先记住一条硬约束

**`mech-worker` 没有 Unity 工具**（`allowed_tools` 只有 `read_file / glob / search_file_content / replace / write_file / run_shell_command / activate_skill`）。Unity 侧由专门的 **`unity-worker`** 执行（`~/.codely-cli/agents/unity-worker.toml`，模型 codely-basic，默认只读 + 受控写）。

因此：

- **Unity 侧**（导表、编译、启动测试、Play 冒烟）派 **`unity-worker`**，脚本由主模型给出；
- **`mech-worker` 侧**只做 `run_shell_command` 能做的事：轮询 summary 文件、读日志、grep 定位失败、把结果压成一行 JSON；
- 主模型只保留**判断与修复**。

不要在 `mech-worker` 上开 Unity 权限（会把「便宜且安全」的边界破坏掉），也不要用 Python Bridge 兜底（本机 `py -3.11` 未安装，bootstrap 会联网装环境，得不偿失）。

## 1. 分工

| 步骤 | 执行者 | 工具 |
|---|---|---|
| 导表（改了 `ConfigSource/Export/*.csv` 才需要） | **unity-worker** | `exec_editor_script` 调 `ConfigTableExporter.ExportAll()` |
| 编译（写了 `.cs` 才需要） | **unity-worker** | `unity_editor.refresh`（Console 0 error 才算过） |
| 启动 EditMode 全量测试 | **unity-worker** | `exec_editor_script` 调 `EditModeTestRunner.RunAllCore()` |
| 轮询结果、读日志、定位失败 | **mech-worker** | `run_shell_command` + `read_file` + `search_file_content` |
| 判断失败原因、修复、重跑 | 主模型 | 全量工具 |

## 2. 标准流程

### 2.1 派发 unity-worker 触发（脚本由主模型给出）

```text
你是 Unity 执行子代理。项目根：D:\WorkProjects\Unity_Project\增量挂机修仙

按顺序执行（只做这两件，不要改源码）：
1) 调用 exec_editor_script，script 为：
   Game.Tools.ConfigPipeline.ConfigTableExporter.ExportAll();
   return "export done";
2) 调用 exec_editor_script，script 为：
   return Game.Tools.TestRunner.EditModeTestRunner.RunAllCore();

回报：两次调用的 result 与 errors；不要自己轮询测试结果。
```

> 只在改了配置表时才需要第 1 步；只改了 `.cs` 时跳过。若 `unity-worker` 暂不可用，主模型可直接执行同样两条脚本作为兜底。

### 2.2 派发 mech-worker（复制这段作为 prompt）

```text
你是机械任务执行者。项目根：D:\WorkProjects\Unity_Project\增量挂机修仙

任务：等待 EditMode 全量测试跑完并汇报结果。

执行：
  powershell -NoProfile -ExecutionPolicy Bypass -File ".codely-cli\skills\mech-verify\scripts\wait-editmode-tests.ps1" -TimeoutSeconds 300

要求：
1. 只运行上面这一条命令，不要修改任何文件、不要碰 Unity 工具。
2. 把命令输出（一行 JSON）原样贴回来。
3. 如果输出里 failed > 0：用 search_file_content 在 Assets/_Project/Scripts/Framework/Tests 下定位 firstFailure 里的测试名，
   给出「测试文件:行号」和失败断言原文；不要尝试修复。
4. 如果退出码是 2（missing）：说明测试没启动，直接回报「测试未启动」。
5. 如果退出码是 3（timeout）：回报超时时的 lastStatus，不要重试。

输出格式（严格三行）：
RESULT: <那一行 JSON>
LOCATION: <失败定位，或 none>
VERDICT: <pass / fail / not-started / timeout>
```

### 2.3 主模型验收

- `VERDICT: pass` → 结束，**不要**再自己读 summary 或测试输出；
- `VERDICT: fail` → 读 `LOCATION` 那一行，改代码，回到 2.1 重跑；
- `VERDICT: not-started` → 检查 2.1 是否真的启动了测试；
- `VERDICT: timeout` → 看 `lastStatus`，确认是否卡在编译/弹窗，必要时 `unity_editor.get_state`。

## 3. 轮询脚本契约

`scripts/wait-editmode-tests.ps1`：

| 退出码 | 含义 | 输出 |
|---|---|---|
| 0 | 跑完且 failed = 0 | `{"status":"finished","passed":N,"failed":0,"skipped":N,"firstFailure":""}` |
| 1 | 跑完且有失败 | 同上，`failed > 0`，`firstFailure` 为第一条失败 |
| 2 | summary 文件不存在 | `{"status":"missing",...}` |
| 3 | 超时 | `{"status":"timeout","lastStatus":"running|unreadable",...}` |

- 默认每 2 秒轮询，默认 300 秒超时；
- 省略 `-SummaryPath` 时自动从脚本目录向上找含 `Assets` 的项目根；
- 读取用 UTF-8，输出用 `ConvertTo-Json -Compress`，中文 `firstFailure` 不会乱码（脚本已设 `[Console]::OutputEncoding`）。

## 4. 反模式（不要做）

- ❌ 主模型自己写 `for` 循环轮询 summary —— 这正是要派给 mech-worker 的部分；
- ❌ 主模型通读全量测试输出（当前 551 条）—— 只让 mech-worker 回报 `failed` 与 `firstFailure`；
- ❌ 派 mech-worker 做 Unity 写操作 —— 它没有 Unity 工具；Unity 操作派 unity-worker；
- ❌ 把 unity-worker 的写权限默认全开 —— 只保留 `exec_editor_script` / `exec_runtime_script` 两个写入口；
- ❌ 每次验证都重跑 `bootstrap_env` / 安装 Python —— 本流程不需要 Python。

## 5. 什么时候不需要本技能

- 只改了文档/配置注释、没动 `.cs` 和配置表 → 不需要跑测试；
- 只改了一个纯函数且已有对应单测 → 可以让主模型直接跑单个测试（`EditModeTestRunner` 目前是全量入口，单测过滤需另写）。
