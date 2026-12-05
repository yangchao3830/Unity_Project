---
name: unity-debugging
description: Unity debugging and logging expert — Debug log, assertions, Profiler markers, conditional logging, stack traces, editor debug tools, remote debugging, crash analysis. Use when implementing tiered logging systems, profiling markers, breakpoint debugging, crash log collection, or production error handling.
---

# Unity Debugging & Logging

## Debug.Log (Built-in)

```csharp
// Basic
Debug.Log("Simple message");
Debug.LogWarning("Something suspicious");
Debug.LogError("Something wrong");

// With context (click to highlight object in Inspector)
Debug.Log("Player died", gameObject);

// With rich text
Debug.Log("<color=red><b>CRITICAL:</b></color> Health reached 0");

// Format string
Debug.LogFormat("Score: {0}, Level: {1}", score, level);
```

## Conditional Logging (Release vs Debug)

```csharp
// Only in Editor or Development Build
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    Debug.Log("Debug info (not in release)");
#endif

// Or use [Conditional] attribute (stripped at compile time)
[System.Diagnostics.Conditional("UNITY_EDITOR")]
static void LogDebug(string msg) => Debug.Log(msg);

[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
static void LogDev(string msg) => Debug.Log($"[DEV] {msg}");

// Usage (zero overhead in release build — method not even called)
LogDebug("This won't exist in release");
LogDev("This only exists in dev build");
```

## Custom Logger (Tiered)

```csharp
public enum LogCategory { System, Combat, UI, Network, AI, Audio }
public enum LogLevel { Debug, Info, Warning, Error, None }

public static class GameLogger
{
    public static LogLevel MinLevel = LogLevel.Info;
    public static Dictionary<LogCategory, LogLevel> CategoryLevels = new()
    {
        { LogCategory.Combat, LogLevel.Debug },
        { LogCategory.Network, LogLevel.Warning },
    };

    static string Color(LogCategory cat) => cat switch
    {
        LogCategory.Combat => "#ff6b6b",
        LogCategory.Network => "#4ecdc4",
        LogCategory.AI => "#95e1d3",
        _ => "#ffffff"
    };

    public static void Log(LogCategory cat, string msg, LogLevel level = LogLevel.Info)
    {
        // Check if this category+level should be logged
        var catLevel = CategoryLevels.GetValueOrDefault(cat, MinLevel);
        if (level < catLevel) return;

        string prefix = $"<color={Color(cat)}>[{cat}]</color>";
        string text = $"{prefix} {msg}";

        switch (level)
        {
            case LogLevel.Debug: UnityEngine.Debug.Log(text); break;
            case LogLevel.Info: UnityEngine.Debug.Log(text); break;
            case LogLevel.Warning: UnityEngine.Debug.LogWarning(text); break;
            case LogLevel.Error: UnityEngine.Debug.LogError(text); break;
        }
    }

    // Convenience methods
    public static void Combat(string msg) => Log(LogCategory.Combat, msg);
    public static void Network(string msg) => Log(LogCategory.Network, msg, LogLevel.Warning);
}
```

## Assertions

```csharp
using UnityEngine.Assertions;

// Assert — throws if condition is false (only in Editor/Dev Build)
Assert.IsNotNull(player, "Player is null!");
Assert.IsTrue(health > 0, "Health should be positive");
Assert.AreEqual(expected, actual, "Values don't match");
Assert.IsNotNull(target, () => $"Target is null at position {transform.position}");

// Custom assertion with message
Assert.IsTrue(inventory.Count > 0, "Inventory should have items");
```

**Note:** Assertions are stripped from Release builds (like [Conditional]). Don't use for game logic — use them for catching developer errors.

## Profiler Markers

```csharp
using Unity.Profiling;

// Custom profiler marker
static readonly ProfilerMarker s_updateMarker = new ProfilerMarker("EnemyAI.Update");
static readonly ProfilerMarker s_pathfindMarker = new ProfilerMarker("EnemyAI.Pathfind");

void Update()
{
    s_updateMarker.Begin();
    // ... AI logic ...
    s_pathfindMarker.Begin();
    FindPath();
    s_pathfindMarker.End();
    s_updateMarker.End();
}

// With context (per-object)
using var marker = new ProfilerMarker.Scope($"EnemyAI.{name}");
```

**In Profiler:** Custom markers appear as named blocks in the CPU Usage chart, color-coded and expandable.

## Stack Trace

```csharp
// Get current stack trace
string trace = System.Environment.StackTrace;
Debug.Log(trace);

// Or via UnityEngine
Debug.Log("With stack trace", this); // Console shows clickable stack

// Configure stack trace verbosity:
// Edit > Project Settings > Player > Stack Trace
//   None / ScriptOnly / Full
```

## Editor Debugging Tools

```csharp
#if UNITY_EDITOR
// Draw debug visuals in Scene view
void OnDrawGizmos()
{
    Gizmos.color = Color.red;
    Gizmos.DrawWireSphere(transform.position, 5f);

    Gizmos.color = Color.blue;
    Gizmos.DrawLine(transform.position, transform.position + transform.forward * 10f);

    // Label
    UnityEditor.Handles.Label(transform.position + Vector3.up, $"HP: {health}");
}

// Debug-only update
void OnDrawGizmosSelected()
{
    // Only when this object is selected in Inspector
    Gizmos.color = Color.green;
    Gizmos.DrawWireCube(transform.position, Vector3.one * 2f);
}
#endif
```

## Crash & Error Reporting

```csharp
// Catch unhandled exceptions
void OnEnable() {
    Application.logMessageReceived += HandleLog;
    AppDomain.CurrentDomain.UnhandledException += HandleException;
}

void OnDisable() {
    Application.logMessageReceived -= HandleLog;
    AppDomain.CurrentDomain.UnhandledException -= HandleException;
}

void HandleLog(string logString, string stackTrace, LogType type)
{
    if (type == LogType.Error || type == LogType.Exception)
    {
        // Send to crash reporting service
        CrashReporter.Report(logString, stackTrace);

        // Or save to file
        File.AppendAllText(
            Application.persistentDataPath + "/error_log.txt",
            $"[{DateTime.Now}] {type}: {logString}\n{stackTrace}\n\n"
        );
    }
}

void HandleException(object sender, UnhandledExceptionEventArgs e)
{
    var ex = (System.Exception)e.ExceptionObject;
    Debug.LogError($"FATAL: {ex.Message}\n{ex.StackTrace}");
}
```

## Remote Debugging (Android)

```bash
# Connect Android device for debugging
adb forward tcp:34999 localabstract:Unity-<company name>
# Or use Unity's built-in: "Edit > Project Settings > Player > Debug"
#   Enable "Android Logcat" and "Development Build"

# Monitor logs
adb logcat -s Unity ActivityManager PackageManager
```

## Key Gotchas

1. **Debug.Log is expensive**: In release builds, even with `#if UNITY_EDITOR` guards, the string interpolation runs BEFORE the check. Use `[Conditional]` to prevent this.
   ```csharp
   // BAD: string is allocated even in release
   #if UNITY_EDITOR
   Debug.Log($"Position: {transform.position}");
   #endif

   // GOOD: [Conditional] prevents string allocation
   [Conditional("UNITY_EDITOR")]
   static void LogPos(Vector3 pos) => Debug.Log($"Position: {pos}");
   ```

2. **Console clear**: `Debug.ClearLog()` — only works in Editor. No way to clear Android Logcat from Unity.

3. **Profiler.BeginSample vs ProfilerMarker**: `ProfilerMarker` is the newer, allocation-free API. `BeginSample`/`EndSample` allocates strings each call.

4. **Gizmos**: Only visible in Scene view, not Game view. Use `Debug.DrawLine` for Game view visibility (requires Gizmos toggle on).

5. **Assert vs Debug.LogError**: Assert throws immediately (fail-fast). LogError continues execution. Use Assert for "should never happen" conditions, LogError for recoverable errors.

6. **Stack trace in release**: Set to `None` for release builds (saves memory and prevents string allocation).

7. **Logcat filter**: `adb logcat -s Unity` filters to Unity-only logs. Use `adb logcat *:E` for errors only.
