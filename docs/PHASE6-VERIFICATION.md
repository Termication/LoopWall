# LoopWall Phase 6 verification

Phase 6 hardens the project for release: deterministic version metadata, Windows DPI/compatibility manifest, a repeatable x64 publish profile, and a packaging script that verifies the managed executable and native engine are together.

## Build verification

```powershell
dotnet build .\src\LoopWall.App\LoopWall.App.csproj -c Release -p:Platform=x64
```

Expected result: `0 Error(s)`. A `NU1900` warning is possible when NuGet's vulnerability endpoint is unavailable; it is not a compiler failure.

## Create a release package

Framework-dependent package (requires the .NET 10 desktop runtime on the target machine):

```powershell
.\scripts\Publish-LoopWall.ps1
```

Self-contained package:

```powershell
.\scripts\Publish-LoopWall.ps1 -SelfContained
```

The script creates an x64 folder and a sibling ZIP. It fails if `LoopWall.exe`, `LoopWall.dll`, or `LoopWall.Engine.dll` is missing.

## Manual release checklist

1. Extract the ZIP to a new folder on a Windows 10/11 x64 machine.
2. Launch `LoopWall.exe` and confirm the application opens without elevation.
3. Import/select an MP4 and click **Apply wallpaper**.
4. Verify Direct3D 11 or WPF fallback status, then test Stop wallpaper.
5. Test fullscreen pause, battery pause, lock/unlock, and Start with Windows using [Phase 5 verification](PHASE5-VERIFICATION.md).
6. Test at least one unsupported or unusual codec and confirm the app reports a readable error rather than crashing.
7. Test one-monitor and multi-monitor layouts, including changing display settings while wallpaper playback is active.
8. Confirm the package contains the MinGW runtime DLLs when the native build uses MinGW.

## Release limitations

- The package is x64 only.
- The framework-dependent package requires the .NET 10 Windows Desktop runtime; the self-contained option is larger but carries the runtime.
- Media Foundation codec availability and actual hardware decoding depend on Windows edition, installed codecs, and GPU drivers.
- The package script does not sign the executable or produce an installer. Code signing, installer/MSIX work, crash telemetry, and update delivery remain future release work.
