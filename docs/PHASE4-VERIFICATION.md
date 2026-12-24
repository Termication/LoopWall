# Phase 4 Direct3D 11 verification

Phase 4 adds a native Direct3D 11 wallpaper renderer. The managed Phase 3 frame gate still bounds and drops frames, but the wallpaper surface is now uploaded to one GPU texture and presented through one swap chain per monitor when Direct3D 11 is available.

## Build and run

Close any running LoopWall instance before rebuilding the normal output:

```powershell
dotnet build .\src\LoopWall.App\LoopWall.App.csproj -c Release -p:Platform=x64 --nologo -v:minimal
& ".\src\LoopWall.App\bin\x64\Release\net10.0-windows\LoopWall.exe"
```

If the normal executable is locked, validate into a separate output directory:

```powershell
dotnet build .\src\LoopWall.App\LoopWall.App.csproj -c Release -p:Platform=x64 `
  -p:OutDir=.\src\LoopWall.App\bin\x64\Release\phase4-validation\ --nologo -v:minimal
```

## Manual checks

1. Import a local MP4/H.264 video and select it.
2. Click **Apply wallpaper**.
3. Confirm the status line reports `Direct3D 11` rather than `WPF fallback`.
4. Confirm the same frame appears on every detected monitor behind desktop icons.
5. Leave playback running for at least 60 seconds and watch private memory and GPU memory.
6. Change the Windows display layout, then confirm the wallpaper surfaces rebuild.
7. Click **Stop wallpaper** and confirm the desktop returns to its normal background.

If Direct3D 11 creation or presentation fails, LoopWall keeps the wallpaper alive through the Phase 3 WPF renderer and reports `WPF fallback` in the status line. This is an intentional compatibility path, not proof that the GPU renderer succeeded.

## What is implemented

- `Direct3D11Renderer` creates one hardware D3D11 device/context and one flip-model swap chain per wallpaper HWND.
- A single dynamic BGRA texture is updated per frame and sampled by a fullscreen vertex/pixel shader pair.
- The shader applies an aspect-preserving center crop equivalent to `UniformToFill`.
- Swap chains are released before desktop windows close and recreated after display-layout changes.
- D3D11 errors are isolated from the native decoder; the managed service disposes the renderer and switches to WPF fallback.
- The existing WPF preview and native diagnostic preview remain unchanged.

## Boundaries and limitations

- The current native decoder still delivers CPU-readable RGB32 frames. Phase 4 uploads those frames to the GPU; it does not yet provide a zero-copy decoder-to-texture path.
- Media Foundation hardware transforms are requested but actual GPU decoder selection is not proven.
- Direct3D runtime behavior requires a Windows 10/11 desktop with a working D3D11 device. The available build environment can compile and export the renderer, but a real wallpaper Apply/present test remains a manual desktop verification.
- Fullscreen-game detection, power policy, startup integration, and adaptive frame-rate governance remain Phase 5 work.
