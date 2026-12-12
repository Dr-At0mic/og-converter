---
date: "2026-12-11 02:25:00"
agent: "opencode"
session_type: "feature"
status: "completed"
sprint: "N/A"
related_files:
  - "src/OgConverter.Windows/Services/WheelForwarder.cs"
  - "src/OgConverter.Windows/App.xaml.cs"
  - "src/OgConverter.Windows/MainWindow.xaml.cs"
  - "src/OgConverter.Windows/Services/InstallService.cs"
  - "src/OgConverter.Windows/Tests/WindowsSelfTests.cs"
  - "src/OgConverter.Core/Tests/VerificationRunner.cs"
  - "src/OgConverter.Core/Tests/ArchiveVerification.cs"
  - "src/OgConverter.Core/Tests/EverydayVerification.cs"
---

# Agent Session Log: Wheel from Send To / command line, single-instance handoff, self-test determinism

## 1. Context & Objectives

- **User Goal**: after a feature review, implement the agreed slice: make the self-test deterministic on this PC, and add the
  lightest Windows shell integration for opening the wheel (Send To, `--wheel`, dropping a file on the exe) without changing
  Windows behaviour.
- **Starting State**: `main` at `5f812b1` (v1.9.0 released, JFIF merged). Uncommitted work: the two self-test fixes and the
  Windows wheel/Send To implementation, building clean. `--test archive,everyday` failed at `Extract pack.tar.bz2` because the
  local `tar.exe` (bsdtar 3.5.2, no bz2lib/liblzma) silently writes a plain tar for `.tar.bz2`/`.tar.xz` names.

## 2. Actions Completed

- [x] `EverydayVerification.ArchivesAsync`: only creates tar kinds the local `tar.exe` was built to write (`zlib`, `bz2lib`,
      `liblzma` via `ArchiveService.BsdTarHas`); added `tar.bz2` and 7z cross-checks to `ArchiveVerification` keyed on
      `BsdTarHas("bz2lib")` / `BsdTarCan7z("lzma2")`.
- [x] `EverydayVerification.SaveTextAsync`: retries deleting the temporary PDF for up to 1 s, so a held renderer file can't fail
      the OCR tests (temp cleanup only; the temp folder's best-effort delete still has the rest).
- [x] Added `WheelForwarder`: parses `--wheel <path>... [--mode convert|tools|actions]` and bare existing paths (folders default
      to Actions), forwards every selected path over a per-exe named pipe (`PipeOptions.CurrentUserOnly`, SHA-256 of the exe path)
      and serves requests on a background thread that marshal to the UI dispatcher.
- [x] Multi-file Send To: `ParseRequest` returns every path (duplicates collapsed, a missing `--wheel` path kept for the app to
      report, bare missing paths ignored); the pipe protocol sends mode, count, then each path.
- [x] `App.xaml.cs`: wheel requests are handled before the kill-previous-instance loop; a missing path exits 2; a successful
      handoff exits 0; an unanswered request falls through to a normal launch (hidden when wheel-only); the listener starts once
      the window exists.
- [x] `MainWindow.ShowWheelFor(IReadOnlyList<string>, WheelMode)`: opens one overlay at the cursor for the whole selection
      (primary-screen centre when there is no pointer); dismisses an open wheel first.
- [x] `InstallService`: creates `%AppData%\Microsoft\Windows\SendTo\OG Converter.lnk` with argument `--wheel` (Explorer appends
      every selected path), removes it on uninstall, and repairs it on startup of an installed copy (`EnsureSendToShortcut`).
- [x] Tests: `PlatformSelfTests.WheelRequests` hook + `WindowsSelfTests.CheckWheelRequests` cover single/multi file, mode before
      or after paths, bare paths, folder→Actions, mixed file+folder→Convert, missing paths, duplicates and option-only launches.
      Wired into the full run after the drag checks and exposed as `--test wheel` (`[24] Wheel requests`).
- [x] README: install paragraph now mentions Send To; new "Open the wheel from the command line, Send To, or a drop on the exe"
      section with single/multi-file examples and exit codes.
- [x] CHANGELOG: `## [Unreleased]` section for the Send To/`--wheel` feature and the tar-codec-aware self-test.

## 3. Files Created / Modified / Deleted

| Action | File Path | Description |
|---|---|---|
| `CREATED` | `src/OgConverter.Windows/Services/WheelForwarder.cs` | Parse, pipe forwarding, listener |
| `MODIFIED` | `src/OgConverter.Windows/App.xaml.cs` | Request handling, hidden wheel launch, listener start, Send To repair |
| `MODIFIED` | `src/OgConverter.Windows/MainWindow.xaml.cs` | `ShowWheelFor` list overload, `GetCursorPos` P/Invoke |
| `MODIFIED` | `src/OgConverter.Windows/Services/InstallService.cs` | Send To create/ensure/remove; `CreateShortcut` arguments |
| `MODIFIED` | `src/OgConverter.Windows/Tests/WindowsSelfTests.cs` | `CheckWheelRequests` request-parsing checks |
| `MODIFIED` | `src/OgConverter.Core/Tests/VerificationRunner.cs` | `WheelRequests` hook, `--test wheel` section |
| `MODIFIED` | `src/OgConverter.Core/Tests/ArchiveVerification.cs` | bz2/7z cross-check capability skips |
| `MODIFIED` | `src/OgConverter.Core/Tests/EverydayVerification.cs` | Codec-aware tar creation; PDF temp-delete retry |
| `MODIFIED` | `README.md` | Send To + `--wheel` documentation |
| `MODIFIED` | `CHANGELOG.md` | `[Unreleased]` |
| `CREATED` | `docs/agent-log/2026-12-11_0225_opencode_wheel-sendto-selftest.md` | This log |

## 4. Key Decisions & Rationales

- **Reviewed plan, kept the light slice**: `--wheel` + Send To + pipe forwarding only. Persistent Recent activity (needs both
  UIs and UX decisions) stays out; golden output-size assertions stay out as brittle across Office/FFmpeg versions.
- **Capability detection, not format lists**: the self-test now asks the local tar what it can write. `tar -a -cf x.tar.bz2`
  exits 0 and writes a plain tar when the codec is missing, so checking the exit code was not enough.
- **Per-exe pipe name**: the dev build and the installed copy never forward to each other, and another Windows user can't
  connect (`CurrentUserOnly`).
- **Forward, don't replace**: a second launch used to kill the previous instance. A wheel request now hands over and exits 0, so
  hooks, tray and in-flight work survive. Missing path exits 2.
- **Folders always Actions**; `--mode convert` on a folder is promoted to Actions.
- **Send To arguments are just `--wheel`**: Explorer appends every selected path (and can repeat one), so a multi-selection
  opens a single wheel for the whole selection; duplicates collapse and parameters stay optional so existing shortcuts are
  unchanged.
- **Repair on startup**: existing installs (including v1.9.0) get the Send To entry on their first run of a build with this code,
  instead of requiring a reinstall.

## 5. Verification & Testing

- **Build**: `dotnet build og-converter.sln -c Release` → 0 warnings, 0 errors.
- **`--test archive`**: passed (all archive formats, levels, passwords, refusals; tar cross-checks skip only what this bsdtar
  cannot read).
- **`--test wheel`**: passed (`[24] Wheel requests`, `=== SELECTED VERIFICATION TESTS PASSED ===`).
- **Full `--test`** (unlocked desktop): exit 0, 304 lines, no stderr, `=== ALL VERIFICATION TESTS PASSED SUCCESSFULLY ===`.
  Includes the OCR/clipboard checks and the template section. The earlier failure at `Picture → Extract Text (OCR)` was the
  locked session (`OpenClipboard` ACCESS_DENIED), not a regression.
- **Wheel runtime** (dev build, overlay window detected with `EnumWindows`):
  - background instance + `--wheel "wheel probe.png"` → overlay visible, second process exit 0, first still alive;
  - two paths → one instance, second process exit 0, overlay visible (`OG Converter Overlay`);
  - bare path → exit 0; `--wheel <missing>` → exit 2; `--wheel <file> --mode tools` → exit 0; folder → exit 0;
  - no instance running + `--wheel <file>` → a new hidden instance with only the overlay visible.
- **Real install**: backed up the installed v1.9.0, ran the dev build from `%LocalAppData%\Programs\OG Converter`, and its
  startup repair created `Send To\OG Converter.lnk` (`TargetPath` = installed exe, `Arguments=--wheel`, working directory set).
  Then restored the v1.9.0 exe (only file in the folder), removed the test Send To entry, and verified the Start menu shortcut
  and the `OGConverter` run key still point at the installed exe.

## 6. Blockers & Open Questions

- None. The earlier clipboard failures were the locked session; the unlocked full run is green.
- The installed copy is still v1.9.0 on purpose (the real-install check only borrowed the folder and restored it); it gains Send To
  on its next start after this build is installed/updated. The test Send To entry was removed so v1.9.0, which doesn't know
  `--wheel`, doesn't get a broken menu entry.
- Release tagging and the version bump are not part of this change (CHANGELOG has `[Unreleased]`).

## 7. Next Agent Handoff (Action Items)

1. Watch CI after the push; the change is committed directly on `main` per the user's "do it and push".
2. When releasing, move the `[Unreleased]` CHANGELOG section under the new version and tag. No version bump was made here.
3. Watch out for: the tar codec skips depend on `ArchiveService.BsdTarVersion`; keep them capability-based if formats are added.
   The installed copy and the dev build use different pipes on purpose — don't "fix" that.
4. `--wheel` with no paths is not a wheel request (it starts/opens the app normally); the self-test asserts that.
