---
name: unity-webgl
description: Unity WebGL build and deployment expert — build optimization, compression formats, server config, frontend communication, responsive canvas, WebSocket/HTTP requests, filesystem limits. Use when optimizing WebGL build size, configuring CORS/CSP, implementing Unity-web bidirectional communication, or deploying to static hosting.
---

# Unity WebGL

## Build Settings

```
File > Build Settings > Platform: WebGL

Compression Format:
  - Brotli: Best compression, requires nginx config
  - Gzip: Good compression, widely supported
  - Disabled: No compression, largest files
```

### Server Configuration

**nginx:**
```nginx
location ~ .*/.*\.(wasm|data|framework\.js|loader\.js)$ {
    gzip_static on;
    add_header Content-Encoding gzip;
    add_header Content-Type application/wasm; # Critical for .wasm
}

# Brotli variant:
# add_header Content-Encoding br;
```

**Python http.server (dev):**
```python
# Simple CORS-enabled server for WebGL testing
import http.server, socketserver
class Handler(http.server.SimpleHTTPRequestHandler):
    def end_headers(self):
        self.send_header('Access-Control-Allow-Origin', '*')
        self.send_header('Cross-Origin-Embedder-Policy', 'require-corp')
        self.send_header('Cross-Origin-Opener-Policy', 'same-origin')
        super().end_headers()
```

## Unity ↔ JavaScript Communication

### Unity → JavaScript
```csharp
// Method 1: jslib plugin (recommended)
// Create: Plugins/WebGL/myplugin.jslib
// Content:
// mergeInto(LibraryManager.library, {
//   ShowAlert: function(msgPtr) {
//     var msg = UTF8ToString(msgPtr);
//     alert(msg);
//   }
// });

// C# side:
[DllImport("__Internal")]
private static extern void ShowAlert(string message);

void Start() {
#if UNITY_WEBGL && !UNITY_EDITOR
    ShowAlert("Game started!");
#endif
}
```

### JavaScript → Unity
```javascript
// From HTML/JS, call Unity instance:
var gameInstance = null;

createUnityInstance(canvas, config, (progress) => { /* ... */ })
  .then((instance) => { gameInstance = instance; });

// Send message to Unity
gameInstance.SendMessage('GameManager', 'ReceiveData', 'hello from web');
```

```csharp
// C# receiver
public class GameManager : MonoBehaviour
{
    public void ReceiveData(string data) {
        Debug.Log($"Received from web: {data}");
    }
}
```

## Responsive Canvas

```html
<!-- index.html template modification -->
<canvas id="unity-canvas" style="width: 100%; height: 100%; position: absolute;"></canvas>

<script>
// Auto-resize
function resizeCanvas() {
    var canvas = document.getElementById('unity-canvas');
    canvas.width = window.innerWidth;
    canvas.height = window.innerHeight;
}
window.addEventListener('resize', resizeCanvas);
resizeCanvas();
</script>
```

```csharp
// C# side — handle resize
void Start() {
#if UNITY_WEBGL
    Application.targetFrameRate = 60;
    // WebGL doesn't support Screen.SetResolution in the same way
    // Canvas auto-resizes via CSS
#endif
}
```

## HTTP Requests

```csharp
// WebGL uses fetch() internally — cannot use HttpClient/TcpClient
// Use UnityWebRequest (works on all platforms)

IEnumerator FetchData(string url) {
    using (UnityWebRequest req = UnityWebRequest.Get(url)) {
        yield return req.SendWebRequest();
        if (req.result == UnityWebRequest.Result.Success)
            Debug.Log(req.downloadHandler.text);
    }
}

// POST JSON
IEnumerator PostData(string url, string json) {
    using (UnityWebRequest req = new UnityWebRequest(url, "POST")) {
        byte[] body = System.Text.Encoding.UTF8.GetBytes(json);
        req.uploadHandler = new UploadHandlerRaw(body);
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        yield return req.SendWebRequest();
    }
}
```

## WebSocket

```csharp
// WebGL can't use NativeWebSocket directly — use browser WebSocket via jslib
// Or use a WebGL-compatible WebSocket library like "WebSocketSharp" (with limitations)

// Recommended: "NativeWebSocket" package (supports WebGL via JS backend)
using NativeWebSocket;

WebSocket ws;

async void Connect() {
    ws = new WebSocket("wss://echo.websocket.org");
    ws.OnMessage += (bytes) => {
        var msg = System.Text.Encoding.UTF8.GetString(bytes);
        Debug.Log("Received: " + msg);
    };
    await ws.Connect();
}

void Update() {
    #if !UNITY_WEBGL || UNITY_EDITOR
    ws?.DispatchMessageQueue();
    #endif
}

async void Send(string msg) {
    if (ws != null)
        await ws.SendText(msg);
}
```

## WebGL Limitations

| Feature | WebGL Support |
|---------|--------------|
| Threading (System.Threading) | ❌ Not supported (single-threaded) |
| HttpClient / TcpClient | ❌ Use UnityWebRequest |
| File I/O (System.IO.File) | ❌ Limited to PlayerPrefs/IndexedDB |
| Sockets | ❌ Use WebSocket |
| GPU Instancing | ✅ (if hardware supports) |
| Compute Shaders | ⚠️ Limited (WebGPU required) |
| Dynamic code generation (Reflection.Emit) | ❌ |
| VideoPlayer | ⚠️ Limited (no H.264 on some browsers) |

## Build Size Optimization

1. **Code stripping**: `Player Settings > IL2CPP Code Generation: Optimize Size`
2. **Compression**: Brotli (best) or Gzip (compatible)
3. **Texture compression**: ASTC or DXT (if supported)
4. **Audio**: Vorbis (.ogg) compression
5. **Resources folder**: Avoid — everything in it is always included. Use Addressables.
6. **Unused assemblies**: Remove unused packages from manifest.json
7. **Shader stripping**: Use `ShaderStripping` callback to remove unused variants

## Key Gotchas

1. **CORS**: WebGL builds require `Cross-Origin-Embedder-Policy: require-corp` and `Cross-Origin-Opener-Policy: same-origin` headers for SharedArrayBuffer (needed for threading emulation).
2. **File paths**: WebGL has no real filesystem. `Application.streamingAssetsPath` is a URL, not a local path. Use `UnityWebRequest` to read.
3. **Debugging**: Use browser DevTools (F12) to see console output. `Debug.Log` goes to browser console.
4. **Memory**: Browsers limit memory (usually 2GB). Keep total asset memory under 1GB.
5. **Initial load**: Large builds = long load. Show a loading bar (Unity's template includes one).
6. **iOS Safari**: Has stricter memory limits (~350MB). Test early on iOS.
7. **Multi-scene**: Use `SceneManager.LoadSceneAsync` — synchronous load causes browser freeze.
