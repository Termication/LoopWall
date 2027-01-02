# LoopWall

LoopWall is a Windows animated-wallpaper application. The project uses a WPF front end and a native C++ engine.

---------------------------


## Current status — Phase 7 product polish

Included:
- WPF desktop application shell
- Import multiple local video files
- Video library persisted between launches
- Local video preview using WPF MediaElement
- Play, pause and stop preview controls
- Preview looping
- JSON settings stored under `%LOCALAPPDATA%\LoopWall\settings.json`
- Native C++ Media Foundation source-reader engine with a small C ABI
- Managed x64 P/Invoke bridge with deterministic native-thread cleanup
- Native Media Foundation output is capped at 3840×2160 when a larger source can be resized; unsupported codecs fall back safely to managed downscaling
- A separate native-engine test window with play, pause, stop and looping controls
- Bounded preview buffering and high-resolution frame downscaling: WPF receives at most one pending frame, drops frames while a render is in progress, and never allocates a surface larger than about 4.2 million pixels
- CMake builds and copies `LoopWall.Engine.dll` beside the managed application during a normal x64 build
- Apply/Stop wallpaper controls in the main window
- One borderless desktop-attached rendering window per detected monitor
- One shared WPF bitmap across monitor surfaces when the same frame is shown everywhere
- Native Direct3D 11 renderer with one swap chain per desktop monitor and a fullscreen textured quad
- Automatic WPF fallback when Direct3D 11 device, shader, swap-chain, or present setup is unavailable
- GPU texture upload and aspect-preserving crop for wallpaper frames
- Display-layout change handling that rebuilds the attached monitor windows
- Fullscreen-window detection with automatic wallpaper pause/resume
- Battery-power pause option for power saving
- Suspend/resume and Windows lock/unlock awareness
- Per-user Start with Windows registration
- Persisted Phase 5 automation settings in the existing JSON settings file
- Deterministic 0.6.0 version metadata and Windows application manifest
- Per-monitor DPI and long-path awareness in the application manifest
- Repeatable x64 publish profile and ZIP packaging script
- Release verification checklist and package-content validation
- Branded LoopWall logo asset used in the main window and title bar
- User-facing UI no longer exposes internal phase labels
- Product-polish release metadata at version 0.7.0
- Suspend-aware playback pause so the decoder and render pipeline are quiescent before Windows sleeps

Phase 5 automation options are available in the Video library panel. Fullscreen detection treats a visible non-LoopWall window covering a monitor's full physical bounds as fullscreen; normal maximized windows that leave the taskbar visible do not trigger it.

The original WPF `MediaElement` preview remains unchanged and separate from the native diagnostic preview. Applying a wallpaper stops that preview so only one media graph remains active. Phase 4 uses the native Direct3D 11 renderer for the desktop wallpaper when available; WPF `WriteableBitmap` remains an automatic compatibility fallback. Phase 5 automation pauses only the wallpaper decoder; it does not pause the main-window preview while the user is previewing a clip. When Windows reports that it is entering suspend, LoopWall pauses the wallpaper decoder synchronously and does not request an execution-state override, so the configured sleep timer remains authoritative.

The native engine requests Media Foundation video processing and hardware transforms where Windows can use them, then requests `RGB32` frames for the WPF diagnostic and Direct3D wallpaper surfaces. That request is only a preference: this project does not detect or prove NVIDIA, AMD or Intel hardware decoding. Windows selects the actual source handler and decoder. See [Phase 2 verification](docs/PHASE2-VERIFICATION.md), [Phase 3 verification](docs/PHASE3-VERIFICATION.md), [Phase 4 verification](docs/PHASE4-VERIFICATION.md), [Phase 5 verification](docs/PHASE5-VERIFICATION.md), and [Phase 6 verification](docs/PHASE6-VERIFICATION.md) for supported test expectations and manual checks.

## Requirements

- Windows 10 or Windows 11
- .NET 10 SDK
- Visual Studio 2022 with the **.NET desktop development** workload, plus **Desktop development with C++**, MSVC v143 x64 tools, and a Windows 10/11 SDK; **or** an x64 MinGW-w64 toolchain with Media Foundation headers/import libraries
- CMake 3.24+
- Windows 10 or 11 with Media Foundation available. Windows N editions need the Media Feature Pack.

## Build and run LoopWall (x64)

Open `LoopWall.sln`, select `Release | x64`, then build/run `LoopWall.App`.

Or from PowerShell in the repository root:

```powershell
dotnet restore .\src\LoopWall.App\LoopWall.App.csproj
dotnet build .\src\LoopWall.App\LoopWall.App.csproj -c Release -p:Platform=x64
dotnet run --project .\src\LoopWall.App\LoopWall.App.csproj -c Release -p:Platform=x64
```

The managed build configures CMake under a generator-specific directory below `src\LoopWall.App\obj\native`. If `C:\ProgramData\mingw64\mingw64\bin\mingw32-make.exe` is present, it uses the available MinGW x64 generator; otherwise it uses the Visual Studio 2022 x64 generator. It copies `LoopWall.Engine.dll` into the managed output folder and, for MinGW builds, bundles the required C++ runtime DLLs beside it. Do not copy a 32-bit DLL beside the x64 application.

## Build the native C++ engine directly

From the repository root, the Visual Studio generator is:

```powershell
cmake -S .\native\LoopWall.Engine -B .\native\LoopWall.Engine\build -G "Visual Studio 17 2022" -A x64
cmake --build .\native\LoopWall.Engine\build --config Release --target LoopWall.Engine
```

The DLL is generated at `native\LoopWall.Engine\build\Release\LoopWall.Engine.dll` for the Visual Studio generator. On this machine, where Visual Studio is not installed, the equivalent available MinGW build is:

```powershell
cmake -S .\native\LoopWall.Engine -B .\native\LoopWall.Engine\build-mingw -G "MinGW Makefiles" `
  -DCMAKE_BUILD_TYPE=Release `
  -DCMAKE_CXX_COMPILER="C:\ProgramData\mingw64\mingw64\bin\g++.exe" `
  -DCMAKE_MAKE_PROGRAM="C:\ProgramData\mingw64\mingw64\bin\mingw32-make.exe"
cmake --build .\native\LoopWall.Engine\build-mingw --target LoopWall.Engine
```

The direct build is useful for troubleshooting; the regular .NET build performs the same generator selection and copies the correct DLL and MinGW runtime dependencies automatically.

When enabled, **Start with Windows** writes a per-user entry under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. It does not require administrator rights.

## Project layout

```text
LoopWall/
├── LoopWall.sln
├── README.md
├── scripts/
│   └── Publish-LoopWall.ps1
├── src/
│   └── LoopWall.App/
│       ├── app.manifest
│       ├── App.xaml
│       ├── MainWindow.xaml
│       ├── MainWindow.xaml.cs
│       ├── Interop/
│       │   └── NativePlaybackEngine.cs
│       ├── Models/
│       │   ├── AppSettings.cs
│       │   └── WallpaperVideo.cs
│       ├── Services/
│       │   ├── SettingsService.cs
│       │   ├── VideoLibraryService.cs
│       │   ├── DesktopWallpaperService.cs
│       │   ├── WallpaperAutomationService.cs
│       │   ├── StartupService.cs
│       │   ├── FrameBufferScaler.cs
│       │   └── NativeD3DRenderer.cs
│       ├── Properties/
│       │   └── PublishProfiles/WinX64.pubxml
│       └── Views/
│           ├── NativeEngineTestWindow.xaml
│           ├── NativeEngineTestWindow.xaml.cs
│           └── WallpaperWindow.cs
├── native/
│   └── LoopWall.Engine/
│       ├── CMakeLists.txt
│       ├── include/
│       │   └── LoopWallEngine.h
│       └── src/
│           ├── Direct3D11Renderer.cpp
│           ├── Direct3D11Renderer.h
│           └── Engine.cpp
└── docs/
    ├── PHASE2-VERIFICATION.md
    ├── PHASE3-VERIFICATION.md
    ├── PHASE4-VERIFICATION.md
    ├── PHASE5-VERIFICATION.md
    └── PHASE6-VERIFICATION.md
```

## Settings and library

LoopWall stores settings and imported file paths in:

```text
%LOCALAPPDATA%\LoopWall\settings.json
```

The app stores file paths, not copies of the video files. If a video is moved or deleted, it will be skipped when the library is loaded.

## Development direction

1. Phase 1: WPF application foundation and local preview.
2. Phase 2: Native Media Foundation playback engine and diagnostic preview.
3. Phase 3: Windows desktop attachment and multi-monitor support — complete baseline.
4. Phase 4: Direct3D 11 rendering and resource policies — complete baseline.
5. Phase 5: Startup, power management and fullscreen-aware pause — implemented baseline.
6. Phase 6: Packaging, testing and release hardening — implemented baseline.
7. Phase 7: Product polish and release-candidate branding — in progress; the first pass is implemented and verified.
