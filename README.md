# KKS Ray Tracing

BepInEx plugin for Koikatsu Sunshine CharaStudio — native render-pipeline ray tracing post-processing (SSR / GTAO / SSGI) without ReShade.

## Features (v1.0.0)

- BepInEx native post-processing (no ReShade dependency)
- OnRenderImage render pipeline injection
- Built-in depth normal capture
- Configurable GUI panel
- Hotkeys: `Alt+R` toggle effects, `Alt+T` toggle GUI

## Planned (v1.1.0 — needs AssetBundle shaders)

- [ ] Screen Space Reflections (SSR)
- [ ] Ground-Truth Ambient Occlusion (GTAO)
- [ ] Screen Space Global Illumination (SSGI)
- [ ] Bloom + Vignette polish

## Build

```bash
dotnet build -c Release
```

Output: `bin/Release/KKSRayTracing.dll`

## Install

Copy `KKSRayTracing.dll` to `BepInEx/plugins/` in your game folder.

## Requirements

- Koikatsu Sunshine CharaStudio
- BepInEx 5.x
- .NET Framework 4.7.1
- Unity 2019.4.x (D3D11)

## License

MIT
