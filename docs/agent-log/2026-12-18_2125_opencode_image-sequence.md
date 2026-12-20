---
date: "2026-12-18 21:25:00"
agent: "opencode"
session_type: "feature"
status: "completed"
sprint: "GitHub issue #10: Image Sequence"
related_files:
  - "src/OgConverter.Core/Models/Models.cs"
  - "src/OgConverter.Core/Services/ImageSequenceService.cs"
  - "src/OgConverter.Core/Services/ConversionEngine.cs"
  - "src/OgConverter.Core/Services/FormatRegistry.cs"
  - "src/OgConverter.Core/Tests/EditVerification.cs"
  - "src/OgConverter.Windows/MainWindow.xaml.cs"
  - "src/OgConverter.Windows/Views/ImageSequenceDialog.xaml"
  - "src/OgConverter.Windows/Views/ImageSequenceDialog.xaml.cs"
  - "README.md"
  - "CHANGELOG.md"
---

# Agent Session Log: Image Sequence (video frames to PNG / OpenEXR)

## 1. Context & Objectives
- **User Goal**: implement [issue #10](https://github.com/Dr-At0mic/og-converter/issues/10): convert MOV/MP4 videos into image sequences (PNG and OpenEXR) with customizable frame range, output resolution, frame rate, image format, bit depth where supported, and output folder, preserving original frame order and accurate frame-by-frame extraction.
- **Starting State**: branch `feature/video-image-sequence` cut from `upstream/main` at `3433a79` (v1.10.2). Constraints: permissive licences only, no ImageSharp/GPL/AGPL, PDFsharp pinned `[6.2.4]`, no new packages/models, keep existing Windows behaviour and self-test output sizes, ask before pushing.

## 2. Actions Completed
- [x] **Core model**: added `ImageSequenceFormat` (`Png`, `OpenExr`), `ImageSequenceOptions` (format, bit depth, 1-based inclusive `FirstFrame`/`LastFrame` with `0` = through the end, `Width`/`Height` with `0` = source or follow the other side's aspect, `FrameRate` with `0` = source, `OutputDirectory` with empty = default folder) and `ToolParameters.ImageSequence`.
- [x] **Core service**: `ImageSequenceService` (`ToolId = "tool_image_sequence"`) probes the video, validates options, and runs FFmpeg with `trim=start_frame=N` (+ `end_frame=M`), `setpts=PTS-STARTPTS`, optional `fps=`, optional Lanczos `scale=` (`-1` for a `0` side; skipped when both sides stay at source), `-fps_mode passthrough -start_number 1`, PNG `-c:v png -pix_fmt rgb24|rgb48be` or EXR `-c:v exr -pix_fmt gbrpf32le`. Output is `<name>_000001.<ext>` in the requested/default folder (`<name>_png` / `<name>_exr`).
- [x] **Folder handling**: overwrite off reuses a folder with no matching frames of this video and picks a numbered sibling (`name_1`, `name_2`, …) when matching frames exist, skipping files and folders with frames; overwrite on deletes only this video's numbered frames in the requested folder; failures/cancel clean up partial matching frames and remove a newly created empty folder. A range that yields no frames fails with the estimated frame count in the message.
- [x] **Progress**: selected range duration is passed to `MediaToolkit.RunAsync` so trimmed runs reach 100%.
- [x] **Engine wiring**: `ConversionEngine.HandleToolAsync` dispatches `tool_image_sequence` (requires FFmpeg and options), sets `TargetPath` to the folder and `TargetFormat` to `"PNG sequence"` / `"EXR sequence"`; `GetOutputDirectory` is now `public static` for the default folder.
- [x] **Wheel + WPF dialog**: `FormatRegistry` adds **Image Sequence** (`\uE91B`) to the video Tools wheel; Windows `ImageSequenceDialog` picks PNG/OpenEXR, bit depth (8/16 PNG, 32-bit float EXR), From/To frames (default 1 to estimated end), width/height/fps (default source, blank = keep source), and output folder (default updates with format until edited, Browse uses `OpenFolderDialog`), with live summary, validation, probe state, FFmpeg-missing warning, and disabled Export on errors; wired into `MainWindow.TryCollectToolParameters`.
- [x] **Self-test**: `EditVerification` now asserts the wheel entry exists (before the FFmpeg-missing early return) and, with FFmpeg, creates a synthetic 10-frame 64×48/10 fps MP4 + MOV and checks: full 8-bit PNG (10 files, names, IHDR, progress, pixels equal source frames 1 and 10), MOV frames 3–7 scaled 32×24 as 16-bit PNG (5 files, IHDR, raw 16-bit pixels equal scaled source frames 3 and 7, progress), OpenEXR 32-bit 3 frames (magic `76 2F 31 01`, channels R/G/B), fps 10→5 gives 5 frames, default folder + sibling `_1` + reuse of `_2` with unrelated file kept, overwrite on replaces a stale `seq_source_000099.png` while keeping notes, five invalid option sets rejected, and frames 50–60 fails with "No frames were extracted… about 10 frames…" leaving no folder.
- [x] **Docs**: README updated (key features, Tools wheel lists, Crop & Trim section now documents Image Sequence, Everyday extras table, optional FFmpeg row, self-test paragraph, architecture tree, Linux limitations note). `CHANGELOG.md` gets an `[Unreleased]` entry. No new packages or licences.

## 3. Files Created / Modified / Deleted
| Action | File Path | Description |
|---|---|---|
| `MODIFIED` | `src/OgConverter.Core/Models/Models.cs` | `ImageSequenceFormat`, `ImageSequenceOptions`, `ToolParameters.ImageSequence` |
| `CREATED` | `src/OgConverter.Core/Services/ImageSequenceService.cs` | Export, validation, filter builder, folder reuse/cleanup, frame helpers |
| `MODIFIED` | `src/OgConverter.Core/Services/ConversionEngine.cs` | `tool_image_sequence` dispatch; `GetOutputDirectory` made public |
| `MODIFIED` | `src/OgConverter.Core/Services/FormatRegistry.cs` | Image Sequence item in the video Tools wheel |
| `MODIFIED` | `src/OgConverter.Core/Tests/EditVerification.cs` | Image Sequence self-tests and helpers |
| `MODIFIED` | `src/OgConverter.Windows/MainWindow.xaml.cs` | Opens `ImageSequenceDialog` and passes its options to the engine |
| `CREATED` | `src/OgConverter.Windows/Views/ImageSequenceDialog.xaml` | Export options dialog layout |
| `CREATED` | `src/OgConverter.Windows/Views/ImageSequenceDialog.xaml.cs` | Dialog probing, validation, live summary and folder picker |
| `MODIFIED` | `README.md` | Feature lists, Crop & Trim section, extras table, requirements, self-test, architecture tree, Linux note |
| `MODIFIED` | `CHANGELOG.md` | `[Unreleased]` Image Sequence entry |
| `CREATED` | `docs/agent-log/2026-12-18_2125_opencode_image-sequence.md` | This log |

## 4. Key Decisions & Rationales
- **Frame numbering / trimming**: FFmpeg's `trim=start_frame` is 0-based while the UI is 1-based inclusive, so the filter uses `start_frame=FirstFrame-1` and `end_frame=LastFrame`; `setpts=PTS-STARTPTS` plus `-fps_mode passthrough` and `-start_number 1` keeps exact frames in original order when no rate change is requested.
- **Format handling**: PNG supports 8-bit (`rgb24`) and 16-bit (`rgb48be`); OpenEXR is always 32-bit float RGB (`gbrpf32le`), validated before FFmpeg runs. Both are native FFmpeg encoders, so no new dependencies or licences are introduced.
- **Folder safety**: matching is limited to `<name>_NNNNNN.<ext>` frames, so unrelated files are never deleted; overwrite off avoids clobbering prior exports by choosing a numbered sibling; failed/cancelled runs clean up only their own frames.
- **Where the feature lives**: Core owns the service and options (portable, testable without UI); WPF owns the dialog. The Linux project compiles unchanged.
- **Progress duration**: trimmed exports report progress against the selected frame count's duration rather than the whole video's duration, so the bar reaches 100% at the last extracted frame.

## 5. Verification & Testing
- **Build**: `dotnet build og-converter.sln -c Release -v minimal` → Build succeeded, 0 warnings, 0 errors (all three projects including Linux).
- **Self-test (`--test edit`)**: passed with FFmpeg; all new Image Sequence checks printed Success (PNG 10 frames progress 1.00, MOV 5 frames progress 1.00, EXR 3 frames, fps 5, overwrite 10 PNGs, past-end message with 10 frames).
- **Full `--test`**: passed (exit 0), including Images, Clipboard, PDF, Office, Archive, Batch, Folder icons and Wheel templates sections; the Image Sequence checks printed Success in the same run and existing output-size assertions still pass.
- **Manual UI check**: not run in this session; the WPF dialog compiles and is wired into `TryCollectToolParameters`. Existing image/PDF/Office conversion code paths are untouched.

## 6. Blockers & Open Questions
- **Linux UI gap**: the Linux (Avalonia) app has no Image Sequence dialog/parameter collector yet, so the tool shows in the Linux wheel and fails with "No image sequence options were chosen." when picked. The README Linux limitations section notes the export dialog is Windows-only for now.
- **Clipboard test environment**: full self-test still needs an unlocked desktop/clipboard to pass the clipboard section.
- **Push / PR**: branch is committed locally only; ask the user before pushing or opening a PR.

## 7. Next Agent Handoff (Action Items)
1. **Commit** the branch `feature/video-image-sequence` with the changes above (branch was cut from `upstream/main` `3433a79`).
2. **Ask before pushing**; issue #10 remains open until a PR is opened/merged.
3. **Optional Linux follow-up**: port `ImageSequenceDialog` to `OgConverter.Linux` and wire it into `MainWindow.CollectToolParametersAsync`, or gate the wheel item until then.
4. **Unrelated work**: local branches `feature/pdf-to-pptx-editable` (`581dbce`, stacked on `feature/pdf-to-pptx` `53af196`, PR #11 open) remain untouched; do not push or force-push either branch without user confirmation.
5. **Testing tip**: run `src\OgConverter.Windows\bin\Release\net10.0-windows10.0.19041.0\og-converter.exe --test edit` via `Start-Process -Wait -RedirectStandardOutput` because the WinExe hides console output.
