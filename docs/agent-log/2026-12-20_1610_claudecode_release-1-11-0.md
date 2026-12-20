---
date: "2026-12-20 16:10:00"
agent: "claudecode"
model: "Claude Opus 5.5"
session_type: "release"
status: "completed"
sprint: "v1.11.0"
related_files:
  - "src/OgConverter.Core/Services/ImageSequenceService.cs"
  - "src/OgConverter.Core/Services/PptxWriter.cs"
  - "src/OgConverter.Core/Assets/blank.pptx"
  - "src/OgConverter.Windows/Views/ImageSequenceDialog.xaml.cs"
---

# Agent Session Log: Merge PRs #11 and #12 with fixes, Linux out of beta, v1.11.0

## 1. Context & Objectives
- **User Goal**: fix the issues from the review (`2026-12-20_1552`), test on Windows and the Linux VM, update the docs, drop Linux's beta label, release, and build the Store package.

## 2. Actions Completed
- [x] Merged PR #11 and PR #12 (one `CHANGELOG.md` conflict).
- [x] PDF → PowerPoint: the template has no author and en-US text; each deck gets its own created/modified date.
- [x] Image Sequence: `%` in file and folder names works; frames go to a temporary subfolder and replace the old ones only after FFmpeg succeeds; same-named videos exported at once get separate folders; changing width or height adjusts the other; the OpenEXR text no longer claims linear light; the item is on the Windows wheel only.
- [x] Self-tests for all of these except the size boxes (checked in a snapshot); Image Sequence added to the Windows `--snapshot`.
- [x] Beta label removed from the README, docs, Windows About page and release notes template.

## 3. Files Created / Modified / Deleted
- `MODIFIED` the files above, `FormatRegistry.cs`, `DocumentVerification.cs`, `EditVerification.cs`, `SnapshotRunner.cs` (Windows), `ImageSequenceDialog.xaml`, `MainWindow.xaml`, `release.yml`, `README.md`, `CHANGELOG.md`, `CONTRIBUTING.md`, `AGENTS.md`, `docs/TEMPLATES.md`, `docs/PLUGIN_GUIDE.md`. `CREATED` this log.

## 4. Key Decisions & Rationales
- Linux out of beta is the user's decision. The docs still list what Linux doesn't do.
- Image Sequence is hidden on Linux rather than shown and always failing; porting the dialog is separate work.

## 5. Verification & Testing
- Release build: 0 warnings on both systems.
- Windows `--test`: exit 0, all passed. Image Sequence dialog and About page checked in `--snapshot` renders.
- Linux VM (Ubuntu 26.04, the tree of this commit): full `--test`, `exit=0`, all passed. The app and the wheel open in the GNOME session. Real drag-and-tap not tested.

## 6. Handover / Next Steps
- Upload `dist/store/OGConverter_1.11.0.0_x64.msix` in Partner Center.
- Open: an Image Sequence dialog for Linux.
