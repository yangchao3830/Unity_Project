---
name: unity-mobile
description: Unity mobile development expert — touch input, accelerometer/gyroscope, screen adaptation, mobile performance optimization, iOS/Android build config, plugin integration, in-app purchases. Use when optimizing mobile rendering, handling multi-touch, adapting notch screens, or building mobile UI interactions.
---

# Unity Mobile Development

## Touch Input

```csharp
void Update() {
    // Single touch
    if (Input.touchCount > 0) {
        Touch touch = Input.GetTouch(0);

        switch (touch.phase) {
            case TouchPhase.Began:
                Debug.Log($"Touch started at {touch.position}");
                break;
            case TouchPhase.Moved:
                Debug.Log($"Dragging: delta={touch.deltaPosition}");
                break;
            case TouchPhase.Ended:
                Debug.Log("Touch ended");
                break;
        }
    }

    // Multi-touch
    for (int i = 0; i < Input.touchCount; i++) {
        Touch t = Input.GetTouch(i);
        Debug.Log($"Finger {t.fingerId}: pos={t.position}");
    }

    // Pinch zoom
    if (Input.touchCount == 2) {
        Touch t0 = Input.GetTouch(0);
        Touch t1 = Input.GetTouch(1);
        float prevDist = ((t0.position - t0.deltaPosition) - (t1.position - t1.deltaPosition)).magnitude;
        float currDist = (t0.position - t1.position).magnitude;
        float zoom = (prevDist - currDist) * 0.01f;
        Camera.main.orthographicSize = Mathf.Clamp(Camera.main.orthographicSize + zoom, 3f, 10f);
    }
}
```

## Device Sensors

```csharp
// Accelerometer (tilt)
Vector3 accel = Input.acceleration;
// accel.x = left/right tilt, accel.y = up/down, accel.z = face up/down

// Gyroscope
if (Input.gyro.enabled) {
    Input.gyro.enabled = true;
    Quaternion attitude = Input.gyro.attitude; // Device orientation
    transform.rotation = Quaternion.Euler(0, 0, -attitude.z * 180f); // 2D rotation
}

// Compass
Input.compass.enabled = true;
float heading = Input.compass.magneticHeading; // 0-360 degrees
```

## Screen Adaptation

```csharp
// Canvas Scaler settings for UI:
//   Scale Mode: Scale With Screen Size
//   Reference Resolution: 1080x1920 (portrait) or 1920x1080 (landscape)
//   Screen Match Mode: Match Width Or Height
//   Match: 0.5 (balanced) or 1.0 (height-based for portrait)

// Safe Area (notch / punch-hole / rounded corners)
public class SafeArea : MonoBehaviour
{
    void ApplySafeArea() {
        Rect safeArea = Screen.safeArea;
        RectTransform rt = GetComponent<RectTransform>();
        Vector2 anchorMin = safeArea.position;
        Vector2 anchorMax = safeArea.position + safeArea.size;
        anchorMin.x /= Screen.width;
        anchorMin.y /= Screen.height;
        anchorMax.x /= Screen.width;
        anchorMax.y /= Screen.height;
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
    }
}

// Device aspect ratio detection
float aspect = (float)Screen.width / Screen.height;
bool isTablet = aspect < 1.4f;
bool isPhone = aspect >= 1.4f && aspect < 2.1f;
```

## Mobile Performance Optimization

### Rendering
1. **Texture size**: Max 2048x2048. Use ASTC compression (6x6 block for quality, 4x4 for speed).
2. **Draw calls**: <100 per frame. Use Sprite Atlas and batching.
3. **Polygon count**: <50k visible triangles per frame.
4. **Shader**: Use URP Simple Lit or Unlit. Avoid Standard shader.
5. **Overdraw**: Minimize transparent UI/particles. Check in Overdraw draw mode.
6. **Post-processing**: Minimal on mobile. Use FXAA, not MSAA, if needed.
7. **Dynamic resolution**: Scale render resolution during heavy scenes.

### Memory
1. **Texture memory**: <200MB total for low-end (2GB RAM).
2. **Audio**: Use .ogg for BGM (Streaming load type). .wav for SFX (DecompressOnLoad).
3. **Garbage collection**: Avoid per-frame allocations. Use object pooling.
4. **Asset loading**: Use Addressables for async loading. Never `Resources.Load` large assets at runtime.

### Code
```csharp
// Application.targetFrameRate
Application.targetFrameRate = 60; // Or 30 for battery saving
QualitySettings.vSyncCount = 0;

// Dynamic resolution scaling
void AdjustResolution() {
    float scale = IsHeavyScene() ? 0.75f : 1f;
    ScalableBufferManager.ResizeBuffers(scale, scale);
}

// Quality settings per platform
QualitySettings.SetQualityLevel(QualitySettings.GetQualityLevel(), true);
```

## Build Configuration

### Android
```
Player Settings > Android:
  - Minimum API Level: 24 (Android 7.0) for wide compatibility
  - Scripting Backend: IL2CPP (required for App Bundle)
  - ARM64 (required for Google Play since 2019)
  - Texture Compression: ASTC
  - Install Location: Prefer External
  - Google Play: Use App Bundle (.aab), not APK
```

### iOS
```
Player Settings > iOS:
  - Minimum iOS Version: 14.0
  - Scripting Backend: IL2CPP
  - Architecture: ARM64
  - Camera Usage Description: (required if using camera)
  - Target Device: iPhone/iPad or Universal
```

## Key Gotchas

1. **Touch imulation in Editor**: `Input.GetMouseButton(0)` simulates single touch in Editor.
2. **Input.acceleration**: Normalized to -1~1. Raw values vary by device. Always calibrate.
3. **Screen.safeArea**: Returns pixels, not normalized. Divide by Screen dimensions.
4. **Android back button**: `if (Input.GetKeyDown(KeyCode.Escape))` — handle to prevent app exit.
5. **iOS App Tracking Transparency**: Required for IDFA since iOS 14.5. Add `NSUserTrackingUsageDescription`.
6. **Memory warning**: Listen to `Application.lowMemory` event to release unused assets.
7. **Screen orientation**: Lock in Player Settings, not just script. `Screen.orientation = ScreenOrientation.LandscapeLeft;`
8. **Hot reload**: Disabled in IL2CPP builds. Editor behavior ≠ device behavior for static initialization.
