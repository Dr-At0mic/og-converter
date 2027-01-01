---
date: "2027-01-01"
agent: "claudecode"
model: "Claude Opus 5.6"
session_type: "review"
status: "completed"
related_files: ["src/OgConverter.Core/Services/ImageMetadata.cs", "src/OgConverter.Core/Services/ConversionEngine.cs", "src/OgConverter.Core/Services/MediaEditService.cs"]
---

# Agent Session Log: Review of PRs #14–#18

## 1. Context & Objectives
- **User Goal**: security-check and test the five open PRs (all by FYI88) on Windows and the Linux VM, and report. **Nothing is to be pushed or merged** without the user's go-ahead.

## 2. Actions Completed
- [x] Read all five diffs. Merged them in a throwaway worktree: no conflicts, 0 warnings.
- [x] Ran edge cases through `--convert` on v1.12.0 and on the combined build.

## 3. Files Created / Modified / Deleted
- `CREATED` this log and `Mp4Edits.cs`. `MODIFIED` `ImageMetadata.cs`, `ConversionEngine.cs`, `MediaToolkit.cs`, `WpfImageBackend.cs`, their tests and `CHANGELOG.md`.

## 4. Key Decisions & Rationales
Nothing malicious: no network code, process launches outside the existing FFmpeg runner, new packages, scripts or binaries.

| PR | Verdict | Finding |
|---|---|---|
| #14 Remove EXIF | Fix first | Fixes a real leak: v1.12.0 keeps the metadata of a JPEG. But `TiffCleaner` recurses per nested directory, so a crafted TIFF (300,000 levels, 5 MB) kills the app with a stack overflow, via SubIFDs or the EXIF pointer. A 60 MB TIFF with 60,000 tags on one area ran for over 50 s (stopped). BigTIFF still reports success with its metadata left in, as in v1.12.0. |
| #15 Extract | OK | From reading only: with overwriting on, two same-named archives extracted at once share a folder, and if the one that created it fails, the other's files are deleted. |
| #16 Transparent to JPG/AVIF | Fix first | Its own test fails on this PC: transparent WebP to JPG is still black. Windows' WebP decoder returns `PixelFormats.Default`, which `WpfImageBackend` treats as having no alpha. PNG works, and so does WebP on Linux. |
| #17 720p | OK | None. |
| #18 Copy streams | Fix first | Trimmed MOV to MKV brings back the cut footage (6 s source, 10 s result, first frame identical to the hidden one). MP4 keeps it hidden in the file. MP4 to MKV loses the subtitles v1.12.0 kept. A rotated video stays sideways with a rotation flag instead of being turned upright. |

## 5. Verification & Testing
- Linux VM: full `--test` on all five combined, `exit=0`.
- Windows, all five: stops in `compression` at the #16 WebP check; the same with #16 alone. The archive, protection, metadata, background, markdown, foldericon, batch, wheel and shake sections pass.
- Windows, #14 + #15 + #17 + #18: full unmodified `--test`, exit 0, clipboard checks included (OneDesk was closed).
- `dotnet list package --vulnerable`: none.

## 6. Fixes (local branch `review/pr-14-18`, asked for by the user)
- **#14**: nested TIFF directories go on a stack instead of recursing; the work is capped at 4x the file's size; BigTIFF is refused instead of reported as cleaned.
- **#16**: `WpfImageBackend` converts layouts WPF has no name for to Bgra32, so transparency in WebP is noticed. The format prints as "Default" but doesn't equal `PixelFormats.Default`.
- **#18**: videos that are stored turned, have subtitles (to MKV) or still hold trimmed-off parts are encoded as before. New `Mp4Edits.cs` reads the MP4/MOV edit lists (more than 0.25 s hidden, or several edits).
- Each finding has a test in the `metadata`, `compression` or `batch` section.
- Full unmodified `--test` with the fixes: passes on Windows (clipboard checks included) and on the Linux VM (`exit=0`).

## 7. Handover / Next Steps
- The user approved "Push and release": pushed to `main` and tagged v1.13.0. README updated. Store package: `dist/store/OGConverter_1.13.0.0_x64.msix` (git-ignored); the user uploads it.
- #15's shared-folder case with overwriting on is not changed.
