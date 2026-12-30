---
date: "2026-12-20"
agent: "claudecode"
model: "Claude Opus 5.5"
session_type: "docs"
status: "completed"
related_files: []
---

# Agent Session Log: GitHub description and Store notes for v1.11.0

- **User Goal**: mention Linux in the GitHub repo description; write the Store release notes.
- **Done**: description now says "for Windows and Linux". Store "What's new" text is in `dist/store/whats-new-1.11.0.txt` (git-ignored). It covers 1.11.0 only and leaves out Linux, since the Store listing is for the Windows app.
- **Verification**: description read back from GitHub. No code changed, so no build or tests.
- **Next**: the user pastes the notes in Partner Center with the 1.11.0 package.
