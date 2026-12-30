---
date: "2026-12-30"
agent: "claudecode"
model: "Claude Opus 5.6"
session_type: "release"
status: "completed"
related_files: ["src/OgConverter.Core/Services/DragShakeDetector.cs", "src/OgConverter.Windows/Services/GlobalHookService.cs", "src/OgConverter.Windows/MainWindow.xaml"]
---

# Agent Session Log: v1.12.0 (drag and shake)

## 1. Context & Objectives
- **User Goal**: fix the shake sensitivity found in the PR #13 review, add a setting to adjust it, merge, release v1.12.0 and build the Store package.

## 2. Actions Completed
- [x] Merged PR #13 and fixed the sensitivity on top of it.
- [x] Added **Settings › Advanced › Shake sensitivity** (five steps).
- [x] Updated README, CHANGELOG, AGENTS.md and the "Not on Linux yet" text in `release.yml`.
- [x] Built `dist/store/OGConverter_1.12.0.0_x64.msix` and `whats-new-1.12.0.txt` (both git-ignored).

## 3. Files Created / Modified / Deleted
- `MODIFIED` `DragShakeDetector.cs`, `DragShakeVerification.cs`, `Models.cs`, `GlobalHookService.cs`, `MainWindow.xaml(.cs)`, docs and `release.yml`.
- `CREATED` this log.

## 4. Key Decisions & Rationales
- **Leg distance** is 160 / 115 / 80 / 55 / 35 px for steps 1–5, default 3 (80 px; the PR used 24). It is multiplied by the scaling of the display where the drag starts.
- **`ShakeSensitivity`** is stored as the step, not pixels, so the distances can be tuned later.
- **Left alone**: a shake outside a file drag still puts the invisible probe window under the cursor for up to 600 ms.

## 5. Verification & Testing
- Release build: 0 warnings on both systems.
- Linux VM: full `--test`, `exit=0`.
- Windows: full `--test` passes in a throwaway copy that skips CLIPBRD_E_CANT_OPEN and the clipboard read-back checks. The unmodified build stops at the clipboard steps because OneDesk was holding the clipboard; 41397c7 (v1.11.0) fails the same way.
- Settings page checked in a snapshot.
- Not tested: the gesture with a real mouse and a real file drag.

## 6. Handover / Next Steps
- Try the gesture by hand, and rerun the Windows `--test` with OneDesk closed.
- The user uploads the .msix in Partner Center.
