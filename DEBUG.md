# KKS Ray Tracing - Debug & Troubleshooting

## Environment
- Game: Koikatsu Sunshine CharaStudio
- Unity: 2019.4.9f1 (50fe8a171dd9), Forward rendering, D3D11, Mono backend
- BepInEx: 5.4.23.5
- GPU: RTX 3060 Laptop
- Plugin target: net471, x86 (0x014C)

## Crash Log

### v1.1.0 - Immediate crash on startup
- Symptom: CharaStudio crashes immediately on launch
- Event Viewer: `Exception code: 0xc0000005` in `UnityPlayer.dll` at offset `0x18dbc0`
- BepInEx log: NOT updated (last entry from previous session) - crash happens BEFORE BepInEx chainloader writes new log
- Crash times: 18:50, 19:02 on 2026-09-16

### Root cause analysis
The crash is a native access violation in UnityPlayer.dll, NOT a managed .NET exception.
This means C# try-catch CANNOT catch it.

**Suspected causes (in order of likelihood):**

1. **AssetBundle.LoadFromFile() called too early** - In v1.1.0, bundle loading was in `Awake()`. At this point Unity's asset management system may not be fully initialized.
   - Fix in v1.1.1: Moved all bundle/shader loading to `Start()` instead of `Awake()`

2. **Invalid shader/material from bundle** - If the shader compiled in Unity Editor has compilation errors or uses features not supported in the game's runtime (different graphics API, shader model, render path), creating a Material from it can cause native crash when OnRenderImage tries to use it.
   - Mitigation: Added null checks and `isSupported` checks; wrapped all rendering in try-catch

3. **Paths.PluginPath timing** - BepInEx docs state `Paths.PluginPath` is "ONLY guaranteed to be set correctly when Chainloader has been initialized." Using it in Awake could return wrong path.
   - Fix: Use `Path.Combine(Paths.BepInExRootPath, "plugins")` instead

4. **DepthTextureMode.DepthNormals** - Setting this in OnPreRender may cause issues if camera setup is not ready.
   - Fix: Wrapped in try-catch

## ROOT CAUSE FOUND (2026-09-16)

The crash was NOT caused by the plugin. It was caused by **NVIDIA Overlay (NVIDIA App/GeForce Experience in-game overlay)**.

### Evidence
- Crash: `0xc0000005` in `UnityPlayer.dll` at offset `0x18dbc0`
- Player.log showed D3D11 device created successfully, then `Internal-ErrorShader.shader could not be loaded` x3, then Crash
- `nvspcap64.dll` (NVIDIA capture/overlay DLL) was in the loaded module list
- Killing `NVIDIA Overlay.exe` process immediately before launching the game resolved the crash
- Same crash happened with NO plugins (pure vanilla game)
- Same crash happened with ReShade disabled, BepInEx disabled, all NVIDIA DLLs removed

### Why it happens
NVIDIA Overlay injects `nvspcap64.dll` into the D3D11 device creation hook. This DLL is incompatible with Unity 2019.4.9's shader compilation path on Windows 10 25H2 (build 26200). The overlay hooks `D3D11CreateDeviceAndSwapChain`, and when Unity tries to compile its built-in shaders (Internal-ErrorShader), the hooked D3D compiler crashes.

### Fix
Use `StartStudio.bat` in the game directory, which:
1. Kills `NVIDIA Overlay.exe` and `nvcontainer.exe`
2. Waits 1 second
3. Launches CharaStudio.exe

Or manually:
```
taskkill /F /IM "NVIDIA Overlay.exe"
taskkill /F /IM nvcontainer.exe
```
Then launch CharaStudio.exe.

### Other dead ends tried
- Clearing Unity shader cache, NVIDIA DXCache, GLCache
- Disabling HVCI/Memory Integrity (registry access denied, needed reboot)
- Win8/Win7 compatibility mode
- force-d3d11, gpu-threads 0, singlethread
- Removing all ReShade/BepInEx/NVIDIA DLLs
- IFEO MitigationOptions registry
- Reinstalling/updating NVIDIA driver
- SFC / DISM system repair

---

## v1.1.1 Changes (original)
- Moved shader loading from Awake() to Start()
- All methods wrapped in try-catch
- Use Paths.BepInExRootPath + "plugins" instead of Paths.PluginPath
- Log all bundle asset names for diagnosis
- Added shader status tracking

## Isolation Testing
To isolate the crash:
1. **Bundle removed**: `kksraytracing` bundle moved out of plugins folder
2. **Test**: Launch game - should not crash, plugin will log "Bundle not found"
3. If still crashes: problem is in DLL loading (dependency issue)
4. If no crash: problem is in bundle/shader loading or rendering

## Known Facts
- All referenced DLLs exist in Managed folder: AssetBundleModule, CoreModule, IMGUIModule
- DLL architecture: x86 (0x014C) - matches game
- DLL runtime: v4.0.30319 (.NET 4.x) - correct
- v1.0.0 (no bundle loading) worked fine
- Bundle built with Unity 2019.4.9f1, same version as game

## Next Steps
1. Confirm v1.1.1 without bundle loads cleanly
2. If clean, add bundle back and test
3. If crash with bundle: simplify shader to blit-only, test
4. Gradually add GTAO, then SSR
5. If crash persists with simple blit: bundle format issue, rebuild with different settings
