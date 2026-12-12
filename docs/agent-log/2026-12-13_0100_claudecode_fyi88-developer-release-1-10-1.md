---
date: "2026-12-13 01:00:00"
agent: "claudecode"
model: "Claude Opus 5.5"
session_type: "feature"
status: "completed"
sprint: "v1.10.1"
related_files:
  - "src/OgConverter.Windows/MainWindow.xaml"
  - "src/OgConverter.Linux/MainWindow.axaml"
---

# Agent Session Log: FYI88 in the About developers section, v1.10.1

## 1. Context & Objectives
- **User Goal**: add https://github.com/FYI88 (author of PRs #7, #8 and #9) to the developers in About, release, and build the Store package.

## 2. Actions Completed
- [x] Added FYI88 to the developers on Windows, Linux and in the README. The grid is now 2 columns, so four people make two full rows.
- [x] CHANGELOG `[1.10.1]`.

## 3. Files Created / Modified / Deleted
- `MODIFIED` both `MainWindow` files, `README.md`, `CHANGELOG.md`. `CREATED` this log.

## 4. Key Decisions & Rationales
- The GitHub handle is shown as the name; the user gave no other name.

## 5. Verification & Testing
- Release build: 0 warnings. Windows `--test`: exit 0, all passed. About page checked in `--snapshot` renders.
- Linux: the VM was off. Only the About page layout was checked, with the headless `--snapshot` on Windows; no Linux self-test for this version.

## 6. Handover / Next Steps
- Upload `dist/store/OGConverter_1.10.1.0_x64.msix` in Partner Center.
- The Windows About page still says "A Linux version is on the way", which is out of date.
