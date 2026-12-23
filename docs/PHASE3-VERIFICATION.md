# Phase 3 desktop-integration verification

Phase 3 adds the first real wallpaper path. LoopWall creates one borderless WPF rendering window for each display, asks Windows Explorer to expose the desktop `WorkerW` host, reparents those windows behind the desktop icons, and fans out decoded native frames to every monitor surface.

## Run the feature

Build the x64 application from the repository root:

```powershell
dotnet build .\src\LoopWall.App\LoopWall.App.csproj -c Release -p:Platform=x64 --nologo -v:minimal
& ".\src\LoopWall.App\bin\x64\Release\net10.0-windows\LoopWall.exe"
```

The Phase 3 implementation is build-verified with 0 warnings and 0 errors. This environment uses the available MinGW CMake fallback because Visual Studio is not installed.

Use a short local MP4/H.264 file for the first test:

1. Click **Import videos**.
2. Select the video in the library.
3. Confirm the existing WPF preview still works.
4. Click **Apply wallpaper**.
5. Minimize or move the LoopWall window and confirm the video is visible behind desktop icons.
6. On a multi-monitor system, confirm a wallpaper surface appears on each detected monitor.
7. Click **Stop wallpaper** and confirm the desktop returns to its normal background.
8. Open **Native engine test** separately if you need to inspect decoded dimensions and pause/resume behavior.

For the memory check, watch LoopWall in Task Manager for at least 60 seconds after **Apply wallpaper**. A one-time rise while the decoder and monitor surfaces initialize is expected; private memory should then level off rather than grow linearly. If it still rises continuously, record the video resolution, monitor count, and whether **Memory** or **GPU memory** is increasing.

The application responds to Windows display-layout changes by rebuilding the attached monitor windows. If Explorer has just restarted, press **Stop wallpaper** and **Apply wallpaper** again if the desktop host is not yet available.

## What is implemented

- `DesktopWallpaperService` owns one native decoder and one wallpaper window per `Screen.AllScreens` display.
- All monitor windows share one `WriteableBitmap` for the current frame because Phase 3 shows the same video on every display; this avoids duplicating the large pixel surface per monitor.
- `DesktopWindowHost` sends the standard `Progman` message, locates a `WorkerW` host, and reparents each WPF HWND using Win32 APIs.
- Monitor bounds are positioned in physical pixels, which avoids treating `Screen.Bounds` as WPF device-independent units.
- Media Foundation is asked to resize sources larger than 3840×2160 before delivering RGB32 samples. If a codec or Windows build rejects that output type, playback falls back to the native format and the managed scaler remains as a safety net.
- The managed native-frame callback is downscaled into one bounded pooled buffer before WPF sees it. The scaler limits the frame to about 4.2 million pixels and the largest detected monitor dimensions, preventing high-resolution sources from forcing an oversized `WriteableBitmap`. The UI thread then writes that frame to each monitor surface; frames arriving while a render is queued or in progress are dropped, so WPF cannot accumulate a render backlog.
- Stop/dispose closes all monitor windows and synchronously joins the native decode worker before callback handles are released.

## Boundaries and limitations

- This phase uses WPF `WriteableBitmap` surfaces and CPU copies. It is not the Direct3D 11 renderer planned for Phase 4 and should not be treated as a performance benchmark.
- The desktop `WorkerW` arrangement is a Windows Explorer implementation detail. Explorer restarts, shell customizations, virtual desktops, and some third-party shell tools may require reapplying the wallpaper.
- The same video frame is shown on every monitor. Per-monitor video selection, crop policies, and independent playback are not implemented yet.
- There is no fullscreen-game detection, battery policy, sleep/display-power policy, startup integration, or frame-rate governor yet.
- Media Foundation codec support and hardware decoding remain Windows-, driver-, and codec-dependent. The engine requests hardware transforms but does not prove that a GPU decoder was selected.
- Runtime wallpaper playback still requires a manual Windows desktop check with a local MP4/H.264 file. The managed build, native ABI loading, and high-resolution frame-bounding code were verified; codec selection and actual hardware decode were not.

## Troubleshooting

| Symptom | Next check |
| --- | --- |
| Apply wallpaper reports no desktop host | Restart Explorer or stop/apply again after the desktop has finished loading. |
| Wallpaper appears above icons | Stop and apply again; confirm no shell replacement is managing the desktop host. |
| Only one monitor updates | Confirm Windows sees all displays in Settings, then stop/apply after the display layout is settled. |
| App closes but wallpaper remains | Reopen LoopWall and click **Stop wallpaper**; this is a shell-host race to investigate before release. |
| Video is black or fails | Try a local MP4/H.264 file, then follow the Phase 2 codec checks. |
| Build says `LoopWall.exe` is locked | Close the running LoopWall instance, then rebuild. A separate validation build can use `-p:OutDir=.\src\LoopWall.App\bin\x64\Release\phase3-polish\`. |
