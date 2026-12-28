# LoopWall Phase 5 verification

Phase 5 adds automation around the existing Phase 4 wallpaper renderer. It pauses and resumes the native playback engine without destroying the desktop-attached windows or Direct3D resources.

## Build

```powershell
dotnet build .\src\LoopWall.App\LoopWall.App.csproj -c Release -p:Platform=x64
```

Expected result: the managed app and `LoopWall.Engine.dll` build for x64. A `NU1900` warning may appear when NuGet's vulnerability endpoint is unavailable; it does not indicate a compile failure.

## Manual checks

1. Start LoopWall and select a valid local video.
2. Confirm the Video library panel shows **Pause for fullscreen apps** enabled by default, **Pause on battery power** disabled by default, and **Start with Windows** reflecting the current per-user startup entry.
3. Click **Apply wallpaper** and confirm the status reports Direct3D 11 or WPF fallback.
4. Open a game or another application in exclusive or borderless fullscreen. Within about one second, status should read **Paused for a fullscreen application**.
5. Exit fullscreen. Within about one second, playback should resume and the wallpaper status should return.
6. On a laptop, enable **Pause on battery power**, disconnect AC, and confirm the wallpaper pauses. Reconnect AC and confirm it resumes.
7. Lock Windows and unlock it. The wallpaper should pause while locked and resume after unlock.
8. Toggle **Start with Windows** and confirm the setting persists after restarting LoopWall. The registry value is under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
9. Click **Stop wallpaper**. Confirm the surfaces close and automation does not restart playback until Apply is clicked again.

## Implementation notes and limitations

- Fullscreen detection is conservative: it checks the foreground visible window and requires its bounds to cover a physical monitor exactly (within two pixels). A maximized window that leaves the taskbar visible is not treated as fullscreen.
- The pause operation calls Media Foundation `Pause`; it retains the existing decoder, wallpaper windows, swap chains and textures.
- Battery detection uses Windows `SystemInformation.PowerStatus` and treats `PowerLineStatus.Offline` as battery operation.
- Suspend/resume and session lock/unlock events are handled through `Microsoft.Win32.SystemEvents`; a one-second dispatcher poll provides recovery if an event is missed.
- Start with Windows is a per-user registry entry and does not require elevation. It starts the UI normally; a future phase can add a tray/minimized startup mode.
- Fullscreen detection cannot prove that a foreground application is a game. It intentionally uses window geometry rather than an application allowlist.
