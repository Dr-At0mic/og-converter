---
date: "2026-12-26 21:45:00"
agent: "opencode"
session_type: "feature"
status: "completed"
sprint: "Drag-and-shake gesture for the Convert wheel"
related_files:
  - "src/OgConverter.Core/Services/DragShakeDetector.cs"
  - "src/OgConverter.Core/Tests/DragShakeVerification.cs"
  - "src/OgConverter.Core/Tests/VerificationRunner.cs"
  - "src/OgConverter.Core/Models/Models.cs"
  - "src/OgConverter.Windows/Services/GlobalHookService.cs"
  - "src/OgConverter.Windows/MainWindow.xaml.cs"
  - "src/OgConverter.Windows/MainWindow.xaml"
  - "README.md"
  - "CHANGELOG.md"
---

# Agent Session Log: Drag-and-shake opens the Convert wheel

## 1. Context & Objectives
- **User Goal**: add a drag-and-shake gesture that opens the radial conversion wheel while dragging files, like the Mac app (Tangerine) that inspired OG Converter.
- **Starting State**: branch `feature/drag-shake-wheel` cut from `upstream/main` at `41397c7` (v1.11.0). Existing Windows input path: `GlobalHookService` watches the left button and modifier keys, and `DragProbeWindow` validates that a drag carries real files/folders before opening the wheel. Constraints: permissive licences only, no new packages/models, keep Core free of WPF/Win32 APIs, preserve Windows behaviour and pass the self-test, ask before pushing or opening a PR.

## 2. Actions Completed
- [x] Added a pure, testable `DragShakeDetector` in Core: tracks both axes during a left-button drag; recognises three direction reversals (four legs) with at least 24 px per leg, each leg within 500 ms and the whole shake within 1400 ms; ignores jitter/slow movement; resets after firing.
- [x] Wired shake detection into `GlobalHookService` on the hook thread without waking the UI thread during ordinary mouse movement. Once past the drag rectangle, a shake posts `DragShakeRequested` once per drag; modifier-key wheel triggers, `Esc` and button release reset/latch the detector. Added `ShakeToOpenWheel` property.
- [x] MainWindow begins `DragProbeWindow` in `Convert` mode on `DragShakeRequested`, reusing the existing file-drag validation and full-screen guard. The probe still ignores games, text selections, browser links/pictures and other non-file drags. Added Settings › Advanced toggle "Shake while dragging" (on by default), persisted as `AppSettings.ShakeToOpenWheel` and applied live to the hook.
- [x] Added Core self-test section `[26] Drag shake` (`--test shake` or full `--test`) covering trigger timing, two reversals, slow movement, jitter, straight drag, vertical shake, reset and single-fire behaviour.
- [x] Updated README (intro, features, shortcuts, settings table) and CHANGELOG (`[Unreleased]` entry). Documented the gesture as Windows-only for now; Linux code compiles unchanged and has no UI toggle yet.
- [x] Built in Release, ran targeted and full self-tests, cleaned the leftover self-test temp folders, and committed locally.

## 3. Files Created / Modified / Deleted
| Action | File Path | Description |
|---|---|---|
| `CREATED` | `src/OgConverter.Core/Services/DragShakeDetector.cs` | Pure drag-shake detector (24 px legs, 3 reversals, timing limits, horizontal/vertical axes) |
| `CREATED` | `src/OgConverter.Core/Tests/DragShakeVerification.cs` | Self-test checks for the detector |
| `MODIFIED` | `src/OgConverter.Core/Tests/VerificationRunner.cs` | Registers `[26] Drag shake` in full and `--test shake` runs |
| `MODIFIED` | `src/OgConverter.Core/Models/Models.cs` | `AppSettings.ShakeToOpenWheel` (default `true`) |
| `MODIFIED` | `src/OgConverter.Windows/Services/GlobalHookService.cs` | Hook-thread shake tracking, one-fire latch, `DragShakeRequested` event and `ShakeToOpenWheel` property |
| `MODIFIED` | `src/OgConverter.Windows/MainWindow.xaml.cs` | Opens drag probe in Convert mode on shake; loads/saves/applies the setting |
| `MODIFIED` | `src/OgConverter.Windows/MainWindow.xaml` | Settings › Advanced "Shake while dragging" toggle |
| `MODIFIED` | `README.md` | Feature/shortcut/settings docs for drag-and-shake (Windows) |
| `MODIFIED` | `CHANGELOG.md` | `[Unreleased]` Drag and shake entry |
| `CREATED` | `docs/agent-log/2026-12-26_2145_opencode_drag-shake-wheel.md` | This log |

## 4. Key Decisions & Rationales
- **Detector in Core**: keeping the algorithm pure and UI-free makes it unit-testable in the portable self-test and avoids platform APIs in Core. *Rationale*: follows the existing Core/Platform split.
- **Reuse `DragProbeWindow`**: the shake only *requests* the probe in Convert mode; only a real OLE file/folder drag confirms the wheel. *Rationale*: prevents games, text selection, window moves and browser link/image drags from opening the wheel, and respects full-screen apps.
- **Hook-thread detection**: mouse moves are checked inside the low-level mouse hook with one latch and one UI dispatch per drag, so idle/waking cost stays low and ordinary movement does not wake the UI thread. *Rationale*: matches the existing hook-thread design.
- **Three reversals / 24 px legs / timing window**: deliberate shaking triggers easily, slow drags and small hand jitter do not. Either horizontal or vertical shaking is accepted. *Rationale*: usable gesture with low false-positive rate; file-drag validation is the second safety net.
- **Setting default on with toggle**: the user asked for the gesture, and a Settings › Advanced toggle lets users disable it without code changes. *Rationale*: matches the existing reduce motion / shortcut hints pattern.
- **Windows first**: the Linux input path lives in the GNOME Shell extension and requires VM testing; this change leaves Linux compiling and documents the gesture as Windows-only. *Rationale*: avoid unverified VM-dependent changes while keeping the feature ready for later porting.

## 5. Verification & Testing
- **Build**: `dotnet build og-converter.sln -c Release` → Build succeeded, 0 warnings, 0 errors (Core, Windows, Linux).
- **Targeted self-test (`--test shake`)**: exit 0; all 8 drag-shake checks passed.
- **Full self-test (`--test`)**: exit 0 in 392.3 s; `[26] Drag shake` passed along with all existing conversion, Office, archive, everyday, batch, folder icon and wheel template checks; existing output-size assertions passed.
- **Cleanup**: removed the two leftover temp folders generated by the full self-test (`og-converter-test-2b25f75b`, `og-template-test-5ddaa39e`).
- **Manual UI check**: not run with a live mouse; the app compiles and the self-test passes. Real drag-and-shake can be tried by launching a dev build or installing it locally.

## 6. Blockers & Open Questions
- **Linux parity**: drag-and-shake is not implemented in the GNOME Shell extension / `WheelController` yet; needs VMware VM testing if wanted.
- **Tuning**: thresholds (24 px legs, 3 reversals, 500 ms/leg, 1400 ms total) are centralized in `DragShakeDetector` and can be adjusted after real-world use.
- **Push / PR**: branch is committed locally only; do not push or open a PR without user confirmation.

## 7. Next Agent Handoff (Action Items)
1. **Next step**: optionally test the gesture live on Windows (start the Release build, drag a file from Explorer and shake left/right/up/down); if thresholds need tuning, adjust constants in `DragShakeDetector` and rerun `--test shake`.
2. **Before pushing**: ask the user; branch `feature/drag-shake-wheel` is based on `upstream/main` `41397c7`.
3. **Linux follow-up**: port detection into `linux/gnome-extension/.../extension.js` (it already polls `global.get_pointer()` while button 1 is held) and expose a trigger/D-Bus path to `WheelController`, then test on the VMware VM per `docs/LINUX_TESTING.md`.
4. **Watch out for**: two older untracked logs (`2026-12-23_0512_opencode_install-v1-11-0.md`, `2026-12-26_2017_opencode_move-workspace.md`) remain in `docs/agent-log/` and were intentionally left out of this feature commit.
5. **Test tip**: run `src\OgConverter.Windows\bin\Release\net10.0-windows10.0.19041.0\og-converter.exe --test` via `Start-Process -Wait -RedirectStandardOutput` because it is a WinExe.
