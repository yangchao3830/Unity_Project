using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Game.Tools.TestRunner
{
    /// <summary>
    /// EditMode 全量测试的自动化入口：
    ///
    /// - 菜单「Tools/测试/运行 EditMode 全量」或调用 RunAllCore() 启动；
    /// - 汇总结果写 Logs/EditModeTestSummary.json（passed/failed/skipped + 第一条失败信息）；
    /// - 回调类每次域重载后由 [InitializeOnLoadMethod] 重新注册 —— EditMode 测试执行中会
    ///   重载域，注册必须自动恢复，否则 RunFinished 静默丢失；
    /// - 想知道跑没跑完，读 SummaryPath 的 status 字段（running / finished）即可，
    ///   CLI/MCP/外部脚本都不需要打开 Test Runner 窗口。
    /// </summary>
    public static class EditModeTestRunner
    {
        /// <summary>汇总输出路径（项目根 Logs/，不打进包）。用正斜杠保证跨平台可读。</summary>
        public const string SummaryPath = "Logs/EditModeTestSummary.json";

        [MenuItem("Tools/测试/运行 EditMode 全量")]
        public static void RunAll() => RunAllCore();

        /// <summary>
        /// 启动 EditMode 全量测试（异步，立刻返回）。
        /// 返回摘要文件当前内容；跑完没有失败时文件里 status=finished 且 failed=0。
        /// </summary>
        public static string RunAllCore()
        {
            WriteSummary("{\"status\":\"running\",\"startedAt\":\"" + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\"}");
            Debug.Log("[Tests] EditMode 全量测试启动，结果见 " + SummaryPath);

            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            api.RegisterCallbacks(new ResultWriter());
            api.Execute(new ExecutionSettings(new Filter { testMode = TestMode.EditMode }));
            return ReadSummary();
        }

        [InitializeOnLoadMethod]
        static void AutoRegisterCallbacks()
        {
            // 域重载会丢掉全部托管回调注册，每次加载都补注册一次
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            api.RegisterCallbacks(new ResultWriter());
        }

        static void WriteSummary(string json)
        {
            Directory.CreateDirectory("Logs");
            File.WriteAllText(SummaryPath, json, new UTF8Encoding(false));
        }

        /// <summary>读汇总文件；不存在时返回明确提示（区分「没跑」和「跑挂了」）。</summary>
        public static string ReadSummary()
        {
            string path = SummaryPath;
            if (!File.Exists(path)) return "{\"status\":\"missing\"}";
            return File.ReadAllText(path);
        }

        /// <summary>测试结果落盘（只记顶层统计 + 第一条失败，够定位问题又不用翻几百行）。</summary>
        class ResultWriter : ICallbacks
        {
            public void RunStarted(ITestAdaptor testsToRun) { }

            public void RunFinished(ITestResultAdaptor result)
            {
                string firstFailure = FindFirstFailure(result);
                string json =
                    "{\"status\":\"finished\"," +
                    "\"passed\":" + result.PassCount + "," +
                    "\"failed\":" + result.FailCount + "," +
                    "\"skipped\":" + result.SkipCount + "," +
                    "\"finishedAt\":\"" + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\"," +
                    "\"firstFailure\":" + Quote(firstFailure) + "}";
                WriteSummary(json);

                if (result.FailCount > 0)
                    Debug.LogError($"[Tests] EditMode 有 {result.FailCount} 条失败\n首条失败：{firstFailure}");
                else
                    Debug.Log($"[Tests] EditMode 全绿：通过 {result.PassCount}，跳过 {result.SkipCount}");
            }

            public void TestStarted(ITestAdaptor test) { }

            public void TestFinished(ITestResultAdaptor result) { }

            static string FindFirstFailure(ITestResultAdaptor result)
            {
                if (result == null) return string.Empty;

                bool isLeaf = result.Test == null || !result.Test.IsSuite;
                if (isLeaf && result.TestStatus == TestStatus.Failed)
                    return result.FullName + (string.IsNullOrEmpty(result.Message)
                        ? string.Empty
                        : " — " + result.Message.Replace("\r", string.Empty).Replace("\n", " "));

                if (!result.HasChildren) return string.Empty;
                foreach (ITestResultAdaptor child in result.Children)
                {
                    string hit = FindFirstFailure(child);
                    if (hit.Length > 0) return hit;
                }
                return string.Empty;
            }

            static string Quote(string value)
            {
                if (string.IsNullOrEmpty(value)) return "\"\"";
                var sb = new StringBuilder("\"");
                foreach (char c in value)
                {
                    switch (c)
                    {
                        case '\\': sb.Append(@"\\"); break;
                        case '"': sb.Append("\\\""); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': break;
                        default: sb.Append(c); break;
                    }
                }
                return sb.Append('"').ToString();
            }
        }
    }
}
