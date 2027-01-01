# Changelog

What changed in each release. The release workflow copies a version's section into its GitHub release, and
**Settings › System › Check for updates** shows it as "What's new" before updating.

Before tagging `vX.Y.Z`, add a `## [X.Y.Z]` section at the top. The release fails if it's missing.

## [Unreleased]

- **Remove EXIF** now really removes the location, camera details and comments from JPEG, PNG, WebP, TIFF and GIF
  pictures. Before, it could report success and leave them in the file. Clean and share such pictures again.
- **Extract** uses the folder from **Settings › Output** and no longer replaces files when you extract an archive again,
  unless **Replace existing files** is on.
- **Transparent pictures** converted to JPG or AVIF get a white background instead of a black one.
- **720p** works for WebM and portrait videos, and leaves videos that are already small enough alone.
- **MP4 and MKV**: videos that only need a different container are copied instead of re-encoded, so they're done in
  seconds at the original quality. Use **Compress** to make a video smaller.

All contributed by FYI88.

## [1.12.0]

- **Drag and shake** (Windows): while dragging files or folders, shake the mouse left and right (or up and down) a few
  times to open the **Convert** wheel without pressing a key. It only reacts to real file drags, so games and text
  selections are ignored. On by default; turn it off or set the **shake sensitivity** (five steps) in
  **Settings › Advanced**. Contributed by FYI88.

## [1.11.0]

- **PDF to PowerPoint**: a PDF's Convert wheel now offers **PowerPoint**: each page becomes a full-slide, high-resolution
  picture in a `.pptx` that looks exactly like the PDF. It works offline with no Office or LibreOffice installed; the text on
  the slides is not editable. The first page sets the slide shape (up to 16:9), and pages of a different shape are fitted on
  white. Contributed by FYI88.
- **Image Sequence** (Windows): the video Tools wheel exports a MOV or MP4 as numbered **PNG** (8-bit or 16-bit) or
  **OpenEXR** (32-bit float RGB) frames. Pick the frame range, output size, frame rate, bit depth and output folder; frames
  keep their original order starting at `name_000001` in `name_png` / `name_exr` (or the chosen folder). A folder that
  already holds this video's frames gets a numbered sibling like `name_png_1`, or its frames are replaced when overwrite is on
  in Settings. Needs FFmpeg. Contributed by FYI88.
- **Linux is out of beta**. Templates with a renderer plugin, Image Sequence and several files per drag are still Windows only.

## [1.10.2]

- **About** (Windows): says the Linux beta is available, instead of on the way.

## [1.10.1]

- **About**: added **FYI88** to the developers, who contributed JFIF support, the wheel from Send To and Remove Background.

## [1.10.0]

- **Remove Background for pictures**: the Tools wheel now cuts the subject out of a photo and saves a transparent
  `name_no_bg.png` at the original size. A small U2-Netp model and ONNX Runtime run entirely on this PC — offline, no
  upload, no extra download — with soft alpha for hair and edges. Parts that were already transparent stay transparent.
- **Send To and the wheel from a shortcut**: right-click one or more files (or a folder) in Explorer and choose **Send To › OG Converter** to
  open the wheel for the whole selection, with no drag. `og-converter.exe --wheel <path>... [--mode convert|tools|actions]` and dropping files on
  the exe do the same. A second launch hands the paths to the running copy over a private pipe and exits (0 sent, 2 path not
  found) instead of replacing it, so its hooks, tray and work are kept. Delete the Send To entry if you don't want it; it isn't
  added again. (The Microsoft Store version doesn't add one.)
- The self-test now skips archive formats the local `tar.exe` can't write (Windows' libarchive may lack bzip2 or xz), instead
  of failing on the plain tar it silently writes when the codec is missing.

## [1.9.0]

- **JFIF files**: a `.jfif` (or `.jif`) picture is now recognised as the JPEG it is, so dragging one opens the same wheel as a
  `.jpg`: Convert, Crop, Rotate, Compress, Remove EXIF and pictures-to-one-PDF all work on it. **JFIF** is also offered as an output
  format on the Convert wheel, next to JPG, and compressing a `.jfif` keeps its extension.
- The Convert wheel no longer offers a picture's own format under another name: a `.jpeg` isn't offered JPG, and a `.tif` isn't
  offered TIFF.

## [1.8.0]

- **Several pictures to one PDF**: select several pictures, tap the wheel key and choose **PDF**. OG Converter now asks whether to
  **merge them into a single PDF** (a page per picture, sorted by name, with the order editable in the list) or **create a PDF for
  each picture**, as before. It remembers your last choice. Each page is made the same way as converting that picture alone (JPEGs
  are kept as they are, SVGs stay vector).
- Linux (beta): the same choice when you drag several pictures from Files and pick **PDF** (individual PDFs are made one after another).
- **Folder Icon** (Actions wheel, for folders): give a folder a coloured icon with a symbol from the built-in library (10 colours,
  32 symbols) or your own picture, with a live preview, and **Reset to default** to undo. Drag several folders to give them all the
  same icon. The icon is kept inside the folder, so it moves with it. Works on Windows and on Linux (GNOME Files, Nemo, Caja).
- Fixed: a JPEG with neither a JFIF nor an Exif header (written by some web and editing tools) failed to convert to PDF with
  "Unsupported image format". It's now embedded as a lossless PNG instead.

## [1.7.0]

- **Convert many files at once**: select several files, drag them and tap the wheel key. The option you pick runs on every file it
  suits (the wheel shows "+N more files"); files it doesn't suit are listed in Recent activity with the reason.
- **Runs a few at a time**: videos convert 2 at once (3 on PCs with 16 or more threads) and lighter files up to 4 at once, so a big
  batch finishes sooner without freezing the PC. The rest show "Waiting…" until a slot frees up.
- **One notification for the batch**: "4 of 10 done · 2 running · 1 failed" with an overall progress bar, then a summary with the
  first problem and **Open folder**.
- **Cancel**: a **Cancel** button on the progress notification, a **×** on each running file in Recent activity, and **Cancel all**
  while several run. Video and audio work stops at once and the half-written file is removed.
- Compress asks for its settings once per kind of file in a batch, and Zip once; Crop, Trim and the other tools still ask for each
  file. Dragging several PDFs and choosing **Merge** starts the merge with all of them.
- Two files that would get the same output name (for example `clip.mov` and `clip.mkv` to MP4) no longer overwrite each other.
- Fixed: a finished conversion's notification could briefly show "100%" instead of its result.
- Linux (beta) still converts one file per drag; batches come to Linux in a later release.

## [1.6.1]

- **The wheel only opens for file and folder drags**: holding the left mouse button in a game (or selecting text, or moving a window)
  and pressing Shift, Ctrl or Alt no longer opens the wheel. It now opens only when you're actually dragging files or folders
  (from Explorer, VS Code, JetBrains IDEs and so on), and never while a full-screen game or app is in front.
- **Recommended extras**: an install of FFmpeg or LibreOffice can now be cancelled with **Cancel install**, Esc or Alt+F4, so a hidden
  admin prompt or a stuck download no longer leaves the window stuck. If the LibreOffice admin prompt doesn't show up, click the
  flashing shield icon on the taskbar. Nothing needs a restart: installed helpers are picked up straight away.

## [1.6.0]

- **Compress to a target file size**: in Compress › Lossy, choose **Size control › Target file size** and type the size you need
  (for example `1` for 1 MB or `0.5` for 500 KB) instead of trying qualities by hand. OG Converter finds the highest quality that fits:
  for images (JPEG, WebP, AVIF, JPEG XL, palette PNG, TIFF), GIFs, PDFs and Word/Excel/PowerPoint/OpenDocument files it tries
  qualities from the best down, and only makes the picture smaller (or lowers the resolution of pictures in a document) when even a
  low quality doesn't fit. Audio gets the highest bitrate that fits its length. Video keeps its two-pass target size.
  New presets: **Under 2 MB**, **Under 1 MB** and **Under 500 KB** for images, PDFs and Office files. The limit counts 1 MB as
  1,000,000 bytes, so the file is under it however a site counts megabytes. If a file can't get that small, the smallest result is
  kept and marked "Smallest possible, over target".

## [1.5.0]

- **Linux version (beta)**: OG Converter now runs on Linux, as `og-converter-vX.Y.Z-linux-x64.tar.gz` next to the Windows exe.
  The wheel, the dashboard, every dialog, notifications, the tray and templates work. On GNOME, a small helper extension
  (Settings › Desktop integration) brings drag-and-tap; on other desktops, use the file manager's right-click menu.
  **Still being sorted out:** templates with a renderer plugin (`.dll`) are Windows only for now and are drawn with the classic ring
  on Linux, and Linux copies don't update themselves yet (the updater links to the release page). Please report any bugs you notice.
- **Crop**: zoom in with Ctrl+scroll or the new −/+ buttons, scroll or middle-drag to move around, **Fit** to see the whole picture and
  **Width** to fill the width at the top of the selection, which makes long pictures (a README saved as one image) easy to crop.
  Dragging a handle past the edge scrolls the picture.
- Web pages, Markdown and SVG: two jobs that render at the same time no longer delete each other's output (which failed with "The
  browser didn't produce a PDF"), a browser that exits without output gets one more try, and the error now says why the browser failed.

## [1.4.1]

- Developers list: added Bijo Prasad, with a GitHub link, in About and the README.

## [1.4.0]

- **Archive** replaces Zip in the Actions wheel. Pack files and folders as ZIP, 7z, RAR, TAR, tar.gz, tar.bz2, tar.xz, tar.zst, tar.lz4, tar.lz, tar.br, gz, bz2, xz, zst, lz4, lz, br, cpio, ISO or ar. Each format has its own settings: compression level, method (Deflate, LZMA2, PPMd…), solid mode, all CPU cores, zstd long-range matching, Brotli window size and RAR recovery records.
- **Passwords in Archive › Advanced** for ZIP (AES-256 or ZipCrypto), 7z and RAR (AES-256, optionally hiding file names).
- **Protect › Password-protected archive** can now make a 7z or RAR as well as a ZIP, with the compression level and file-name encryption. **Unlock** opens password-protected 7z and RAR archives.
- **Guetzli** JPEG re-encoding: in Compress (as an output format) and in Archive (for every JPEG in the folder). JPEGs come out 20–30% smaller and look the same. Downloaded on request. The dialogs show this PC's CPU and free memory, the memory and time the job needs, and how many pictures to encode at once (each choice with its cost). Pictures bigger than the free memory are skipped unless you tick **Do it anyway**.
- 7-Zip and WinRAR install from the Archive and Protect dialogs when a format needs them.
- Archive and Protect show live progress like conversions do, and quitting OG Converter stops any Guetzli, 7-Zip or WinRAR still running.
- Extract now handles .tar.zst, .tar.lz4, .tar.br, .tar.lz, .zst, .lz4, .br, .lz, .cpio and .iso too.
- **In-app updates**: Settings › System › Check for updates finds the latest release, shows what's new, then downloads it, verifies its checksum and restarts. Settings and templates are kept. OG Converter only contacts GitHub when you click.
- **About**: shows the real version of the build, plus **Source code** (opens the GitHub repository) and **Release notes** buttons.
- **Recommended extras**: on first start and right after installing, OG Converter offers to install FFmpeg if it's missing, and the free LibreOffice suite if neither Microsoft Office nor LibreOffice is found. Settings › Engine has the same Install buttons and now also shows the web browser's status. Nothing installs unless you click Install.
- New wheel defaults: 45% size, with the shortcut hints under the wheel hidden (turn them on in Settings › Advanced).
- Developers list updated, with GitHub links for Anandhu Suresh and Mahesh P S.

## [1.3.0]

- OCR, archives, web page / SVG / HEIC conversion, and command-line conversion (`--convert`).
