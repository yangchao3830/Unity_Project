---
name: unity-asset-bundles
description: Unity AssetBundles and Resources management expert — AssetBundle building, loading, dependency management, variants, encryption, Resources folder best practices, memory analysis. Use when optimizing asset loading strategies, reducing build size, or implementing hot updates for large projects.
---

# Unity AssetBundles & Resources

## AssetBundle vs Addressables vs Resources

| System | When to Use | Deprecated? |
|--------|-------------|-------------|
| Resources | Small, always-needed assets | ⚠️ Legacy, use Addressables |
| AssetBundles | DLC, hot updates | ⚠️ Use Addressables instead |
| Addressables | Modern approach (wraps AB) | ✅ Recommended |

## Resources Folder

```csharp
// Load from Resources/
// Note: ALL files in Resources/ are ALWAYS included in build (can't strip)
// Use sparingly!

GameObject prefab = Resources.Load<GameObject>("Prefabs/Enemy");
Sprite icon = Resources.Load<Sprite>("Icons/Sword");
TextAsset text = Resources.Load<TextAsset>("Data/Levels");

// Async loading (avoids frame hitch)
ResourceRequest req = Resources.LoadAsync<GameObject>("Prefabs/Enemy");
yield return req;
GameObject prefab = req.asset as GameObject;

// Unload
Resources.UnloadAsset(asset); // Unload specific asset
Resources.UnloadUnusedAssets(); // Unload all unreferenced (GC-like)
```

**Resources folder rules:**
1. Everything in `Resources/` is always in the build, even if unused.
2. Multiple `Resources/` folders are merged at build.
3. Loading is synchronous (frame hitch for large assets).
4. Use only for: small config files, default materials, essential UI.
5. NEVER put large textures/audio in Resources — use Addressables.

## AssetBundle Build

```csharp
using UnityEditor;
using UnityEngine;

public static class AssetBundleBuilder
{
    [MenuItem("Tools/Build AssetBundles")]
    static void BuildAllAssetBundles()
    {
        string outputPath = "Assets/AssetBundles";

        if (!AssetDatabase.IsValidFolder("Assets/AssetBundles"))
            AssetDatabase.CreateFolder("Assets", "AssetBundles");

        BuildPipeline.BuildAssetBundles(
            outputPath,
            BuildAssetBundleOptions.ChunkBasedCompression, // LZ4
            BuildTarget.StandaloneWindows64
        );

        Debug.Log("AssetBundles built successfully");
    }
}
```

**Build options:**
- `None` — Uncompressed (fastest load, largest size)
- `ChunkBasedCompression` — LZ4 (recommended: fast load, good compression)
- `DisableWriteTypeTree` — Smaller bundle, but no forward compatibility
- `DisableLoadAssetByFileName` / `DisableLoadAssetByFileNameWithExtension` — Strip name lookups

## AssetBundle Labels

Assign labels in Inspector → "Asset Bundle" at bottom:
```
assets/characters     → bundle: "characters"
assets/characters/hero.prefab → bundle: "characters/hero"
assets/textures/ui     → bundle: "textures_ui"
```

## Loading AssetBundles

```csharp
public class AssetBundleLoader : MonoBehaviour
{
    // Load entire bundle
    IEnumerator LoadBundle(string bundleName)
    {
        string path = Path.Combine(Application.streamingAssetsPath, bundleName);
        AssetBundleCreateRequest req = AssetBundle.LoadFromFileAsync(path);
        yield return req;

        AssetBundle bundle = req.assetBundle;
        if (bundle == null)
        {
            Debug.LogError($"Failed to load: {bundleName}");
            yield break;
        }

        // Load specific asset
        AssetBundleRequest assetReq = bundle.LoadAssetAsync<GameObject>("Hero");
        yield return assetReq;

        GameObject prefab = assetReq.asset as GameObject;
        Instantiate(prefab);

        // Don't unload yet — asset still in use
        // bundle.Unload(false); // Unload bundle, keep loaded assets
        // bundle.Unload(true);  // Unload everything (destroys instances!)
    }

    // Load with dependencies
    IEnumerator LoadWithDependencies(string bundleName)
    {
        // Load manifest first (for dependency info)
        AssetBundle manifestBundle = AssetBundle.LoadFromFile(
            Path.Combine(Application.streamingAssetsPath, "AssetBundles"));
        AssetBundleManifest manifest = manifestBundle.LoadAsset<AssetBundleManifest>("AssetBundleManifest");

        // Get dependencies
        string[] deps = manifest.GetAllDependencies(bundleName);
        foreach (string dep in deps)
        {
            // Load dependency bundles first
            var depReq = AssetBundle.LoadFromFileAsync(
                Path.Combine(Application.streamingAssetsPath, dep));
            yield return depReq;
        }

        // Now load the main bundle
        var mainReq = AssetBundle.LoadFromFileAsync(
            Path.Combine(Application.streamingAssetsPath, bundleName));
        yield return mainReq;

        AssetBundle bundle = mainReq.assetBundle;
        GameObject prefab = bundle.LoadAsset<GameObject>("Hero");
        Instantiate(prefab);
    }
}
```

## AssetBundle Variants

For platform/quality-specific assets:

```
# Same asset, different variants:
hero_hd.prefab  → bundle: "characters/hero" variant: "hd"
hero_sd.prefab  → bundle: "characters/hero" variant: "sd"

# Load by variant
AssetBundle bundle = AssetBundle.LoadFromFile(
    Path.Combine(path, "characters/hero.sd")); // or .hd
```

## Memory Management

```csharp
// Track loaded bundles
private Dictionary<string, AssetBundle> _loadedBundles = new();

// Unload when done
public void UnloadBundle(string name, bool unloadAllAssets)
{
    if (_loadedBundles.TryGetValue(name, out var bundle))
    {
        bundle.Unload(unloadAllAssets);
        // unloadAllAssets=false: keep loaded assets, free bundle header
        // unloadAllAssets=true: destroy ALL assets from this bundle
        _loadedBundles.Remove(name);
    }
}

// Force GC (loading screen, scene transition)
Resources.UnloadUnusedAssets();
System.GC.Collect();
```

## Build Size Analysis

```csharp
// Editor log shows AssetBundle sizes after build
// Or use BuildPipeline.BuildAssetBundles with BuildAssetBundleOptions.DryRunBuild

// Analyze in code
var bundles = AssetDatabase.GetAllAssetBundleNames();
foreach (var name in bundles)
{
    var assets = AssetDatabase.GetAssetPathsFromAssetBundle(name);
    long totalSize = 0;
    foreach (var asset in assets)
    {
        var importer = AssetImporter.GetAtPath(asset);
        // Check texture size, audio compression, etc.
    }
    Debug.Log($"{name}: {assets.Length} assets, ~{totalSize/1024}KB");
}
```

## Key Gotchas

1. **Always use Addressables** instead of raw AssetBundles. Addressables wraps AB with better API, dependency handling, and async loading.
2. **Unload(false) vs Unload(true)**: `false` keeps loaded assets alive (safe). `true` destroys everything from that bundle (dangerous if assets are still in use).
3. **Dependencies**: If bundle A depends on bundle B, you MUST load B before loading assets from A. Manifest provides dependency info.
4. **Variant hot-swap**: Change variant at runtime by unloading old bundle, loading new one. Good for HD/SD switching.
5. **Resources folder**: Everything in it is always in the build. Use `Resources.UnloadUnusedAssets()` carefully — it's like GC for assets, can cause frame hitches.
6. **Shader in bundles**: Shaders referenced by assets in bundles get duplicated. Use `ShaderVariantCollection` to collect shaders centrally.
7. **Bundle naming**: Use lowercase, no special chars. `characters/hero` not `Characters/Hero.prefab`.
8. **Simulate mode**: Addressables has "Simulate Mode" (no actual bundles, loads from assets). Use during development — no build needed.
