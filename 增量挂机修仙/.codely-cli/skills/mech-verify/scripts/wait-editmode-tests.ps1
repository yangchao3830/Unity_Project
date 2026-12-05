#Requires -Version 5.1
<#
.SYNOPSIS
    等待 EditMode 全量测试跑完，并把结果压成一行 JSON 输出。

.DESCRIPTION
    供 mech-worker 在「机械验证」阶段调用：主模型启动测试后，子代理只负责
    轮询 Logs/EditModeTestSummary.json、读日志、定位失败，不接触 Unity 工具。

    退出码：
      0 = 跑完且 failed = 0
      1 = 跑完但有失败（firstFailure 给出第一条失败）
      2 = summary 文件不存在（测试从未启动）
      3 = 超时仍未 finished

.PARAMETER SummaryPath
    测试汇总文件路径；省略时自动从脚本目录向上找含 Assets 的项目根。

.PARAMETER TimeoutSeconds
    最长等待秒数，默认 300。

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .codely-cli/skills/mech-verify/scripts/wait-editmode-tests.ps1
#>
param(
    [string]$SummaryPath = "",
    [int]$TimeoutSeconds = 300
)

try { [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false) } catch { }

function Resolve-SummaryPath {
    param([string]$Path)

    if (-not [string]::IsNullOrWhiteSpace($Path)) { return $Path }

    $dir = $PSScriptRoot
    while ($dir) {
        if (Test-Path -LiteralPath (Join-Path $dir "Assets")) {
            return (Join-Path $dir "Logs\EditModeTestSummary.json")
        }
        $parent = Split-Path -Parent $dir
        if ([string]::IsNullOrEmpty($parent) -or $parent -eq $dir) { break }
        $dir = $parent
    }

    return (Join-Path (Get-Location) "Logs\EditModeTestSummary.json")
}

$SummaryPath = Resolve-SummaryPath -Path $SummaryPath

if (-not (Test-Path -LiteralPath $SummaryPath)) {
    [ordered]@{
        status      = "missing"
        summaryPath = $SummaryPath
        hint        = "测试尚未启动：先由主模型调用 Game.Tools.TestRunner.EditModeTestRunner.RunAllCore()"
    } | ConvertTo-Json -Compress
    exit 2
}

$deadline = (Get-Date).AddSeconds([Math]::Max(1, $TimeoutSeconds))
$last = $null

while ((Get-Date) -lt $deadline) {
    try {
        $raw = Get-Content -Raw -Encoding UTF8 -LiteralPath $SummaryPath
        if (-not [string]::IsNullOrWhiteSpace($raw)) {
            $last = $raw | ConvertFrom-Json
            if ($last.status -eq "finished") {
                [ordered]@{
                    status       = "finished"
                    passed       = [int]$last.passed
                    failed       = [int]$last.failed
                    skipped      = [int]$last.skipped
                    firstFailure = [string]$last.firstFailure
                } | ConvertTo-Json -Compress

                if ([int]$last.failed -eq 0) { exit 0 } else { exit 1 }
            }
        }
    } catch {
        # JSON 正在被写入（半截文件）→ 下一轮再读
    }

    Start-Sleep -Seconds 2
}

[ordered]@{
    status       = "timeout"
    summaryPath  = $SummaryPath
    lastStatus   = if ($null -ne $last) { [string]$last.status } else { "unreadable" }
    firstFailure = if ($null -ne $last) { [string]$last.firstFailure } else { "" }
} | ConvertTo-Json -Compress
exit 3
