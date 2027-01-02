# LoopWall Phase 7 — Product polish verification

Phase 7 begins the release-candidate polish pass. The first deliverable is a consistent product identity in the desktop application.

## Implemented

- Added the branded `src/LoopWall.App/Assets/loopwall-logo.png` asset.
- Replaced the header's placeholder play glyph with the LoopWall logo.
- Applied the same logo to the main window icon.
- Removed internal phase wording from the main application interface.
- Bumped product metadata to `0.7.0-product-polish`.
- Pauses the wallpaper decoder when Windows reports that it is entering suspend.
- Stops the WPF preview when a wallpaper is applied so a second media graph is not left running.

## Verification

From the repository root:

```powershell
dotnet build .\src\LoopWall.App\LoopWall.App.csproj -c Release -p:Platform=x64
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Publish-LoopWall.ps1
```

Expected results:

- The x64 managed/native build completes with zero errors.
- The publish script reports `Publish verification passed.`
- `LoopWall.exe` starts from `artifacts\LoopWall-win-x64-release`.
- The main window shows the branded logo and no `PHASE n` label.
- Resume re-evaluates fullscreen, lock, and battery policies after a suspend event.

## Next work

Continue the release-candidate pass with installer/update experience, accessibility review, and a final manual playback matrix across supported codecs and multi-monitor layouts.
