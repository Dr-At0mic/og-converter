---
date: "2026-12-11 23:56:00"
agent: "opencode"
session_type: "feature"
status: "completed"
sprint: "N/A"
related_files:
  - "src/OgConverter.Core/Services/BackgroundRemovalService.cs"
  - "src/OgConverter.Core/Assets/u2netp.onnx"
  - "src/OgConverter.Core/OgConverter.Core.csproj"
  - "src/OgConverter.Core/Services/FormatRegistry.cs"
  - "src/OgConverter.Core/Services/ConversionEngine.cs"
  - "src/OgConverter.Core/Tests/BackgroundRemovalVerification.cs"
  - "src/OgConverter.Core/Tests/VerificationRunner.cs"
  - "README.md"
  - "CHANGELOG.md"
  - "THIRD-PARTY-NOTICES.md"
---

# Agent Session Log: Remove Background — on-device cutout with a bundled U2-Netp model

## 1. Context & Objectives

- **User Goal**: add a **Remove Background** tool for pictures. After comparing a flat-background flood fill, a
  first-use model download and a bundled AI cutout, the user chose **AI cutout with the model bundled**: real
  person/pet/product cutouts, fully offline (no upload, nothing fetched on first use), transparent PNG, about 1–3 s
  per photo.
- **Starting State**: `main` at `27566f4` (Wheel from Send To / `--wheel` / file drops, PR #8 open upstream). No
  background-removal code existed. The image Tools wheel had Compress, Crop, Half Size, Grayscale, Remove EXIF,
  Rotate and OCR; HEIC/HEIF only had OCR.

## 2. Actions Completed

- [x] Added **U2-Netp** (`u2netp.onnx`, 4,574,861 bytes) as an embedded resource in `OgConverter.Core`; SHA-256
      `309c8469258dda742793dce0ebea8e6dd393174f89934733ecc8b14c76f4ddd8`, Apache-2.0 (U-2-Net repo), ONNX conversion
      from the MIT-licensed rembg `v0.0.0` release.
- [x] Added **Microsoft.ML.OnnxRuntime 1.32.0** (MIT) to Core, so Windows and Linux both get the feature.
- [x] `BackgroundRemovalService`: decodes the picture upright via `ImageCodec`, converts to BGRA, resizes to 320×320
      (straight bilinear in managed code for identical results in both apps), normalizes with ImageNet mean/std,
      runs the model on the CPU in a shared lazy `InferenceSession`, takes the first of the seven output maps,
      min-max stretches it, upsamples the map to the original size with bilinear sampling, clamps alpha <2%→0 and
      >98%→255, and saves `name_no_bg.png` through `ImageCodec.SavePng`. The alpha channel of the source is replaced;
      RGB is untouched.
- [x] `FormatRegistry`: **Remove Background** (`tool_remove_bg`, glyph `\uE75C`) in the image Tools wheel and, for
      HEIC/HEIF, next to OCR (system codec reads them; output is always PNG).
- [x] `ConversionEngine.HandleToolAsync`: `tool_remove_bg` branch sets `TargetFormat = "PNG"` and calls the service
      with `GetTargetFilePath(..., "_no_bg")`. It wins over the `job.TargetFormat = job.Option.Title` assignment.
- [x] Self-test: `BackgroundRemovalVerification` (`[20b]`) draws a 240×160 red ellipse on white, asserts the wheel
      entry exists, the job succeeds, output is `.png` with alpha, size is preserved, corner alpha ≤ 40, centre ≥ 215,
      min ≤ 32, max ≥ 224, centre separates from corner by >100, and the source file is unchanged. Wired into the full
      run after `[20] Crop / Trim` and exposed as `--test background`.
- [x] README: key-features line, Tools-wheel description, a new **Remove Background** section (offline, subject
      behaviour, HEIC/GIF notes, memory/time, original untouched) and the licence paragraph.
- [x] CHANGELOG: `[Unreleased]` entry.
- [x] `THIRD-PARTY-NOTICES.md`: U2-Netp attribution with source/SHA-256/rembg provenance, plus the full MIT text for
      ONNX Runtime and the Apache-2.0 text.

## 3. Files Created / Modified / Deleted

| Action | File Path | Description |
|---|---|---|
| `CREATED` | `src/OgConverter.Core/Services/BackgroundRemovalService.cs` | Session, preprocessing, inference, mask upsampling, alpha clamps, PNG save |
| `CREATED` | `src/OgConverter.Core/Assets/u2netp.onnx` | Bundled segmentation model (Apache-2.0) |
| `CREATED` | `src/OgConverter.Core/Tests/BackgroundRemovalVerification.cs` | Synthetic-subject cutout assertions |
| `CREATED` | `THIRD-PARTY-NOTICES.md` | Model + ONNX Runtime notices and licence texts |
| `MODIFIED` | `src/OgConverter.Core/OgConverter.Core.csproj` | ONNX Runtime package; embedded model resource |
| `MODIFIED` | `src/OgConverter.Core/Services/FormatRegistry.cs` | `tool_remove_bg` in image and HEIC/HEIF Tools wheels |
| `MODIFIED` | `src/OgConverter.Core/Services/ConversionEngine.cs` | `tool_remove_bg` branch in `HandleToolAsync` |
| `MODIFIED` | `src/OgConverter.Core/Tests/VerificationRunner.cs` | `--test background` and full-run wiring |
| `MODIFIED` | `README.md` | Feature list, Tools wheel, Remove Background section, licences |
| `MODIFIED` | `CHANGELOG.md` | `[Unreleased]` entry |
| `CREATED` | `docs/agent-log/2026-12-11_2356_opencode_remove-background.md` | This log |

## 4. Key Decisions & Rationales

- **User's engine choice**: AI cutout with the model **bundled**. *Rationale*: the user wanted real cutouts with no
  upload and no first-run download; binary size (+~16 MB runtime, +4.6 MB model) was accepted.
- **U2-Netp over U2-Net full**: same family, much smaller and fast enough on a CPU. 320×320 input, ImageNet
  normalization, first of the seven output maps, min-max stretch — the rembg pipeline, verified against the real model
  with Python before implementing.
- **Alpha clamp <2% / >98%**: removes faint haze in the background while keeping antialiased edges; fully opaque areas
  stay byte-identical.
- **Output always PNG at source dimensions**: transparency has no good JPEG equivalent; keeping dimensions means the
  cutout drops into the same layout.
- **No dialog**: one wheel click is the whole interaction, matching the other one-click tools.
- **Core implementation**: both the Windows and Linux apps inherit the tool through `Platform.Images`; only the model
  session and pixel math live in the service.
- **License hygiene**: permissive only — U2-Netp is Apache-2.0 and ONNX Runtime MIT; the full texts are reproduced.

## 5. Verification & Testing

- **Build**: `dotnet build og-converter.sln -c Release` → 0 warnings, 0 errors.
- **`--test background`**: passed. `[20b] Background removal`: `Success=True`, `cutout_input_no_bg.png`, 3,810 bytes,
  `Alpha: corners = 0, centre 255, range 0-255`.
- **`--test edit`**: passed (crop/trim regression check), including animated GIF crop and MP4 crop/trim.
- **Full `--test`** (unlocked desktop): exit 0, no stderr, `=== ALL VERIFICATION TESTS PASSED SUCCESSFULLY ===`;
  includes `[20b] Background removal` and the OCR/clipboard and template sections.
- **Single-file publish** (`win-x64`, self-contained, `PublishSingleFile`, `IncludeNativeLibrariesForSelfExtract`):
  `194.3 MB` (was ~178 MB); the published exe's `--test background` also passed, so ONNX's native library loads from
  the bundle.
- **Visual check**: cut the Windows wallpaper (`img0.jpg`) with the same pipeline and composited the result over a
  checkerboard; subject and soft edges render correctly.

## 6. Blockers & Open Questions

- None. The feature is complete and tested locally.
- The README's "about 200 MB of memory" is an estimate, not a measured peak.
- The MSIX/Store packaging and Linux builds have not yet run with ONNX Runtime's native libraries; the published
  Windows single-file build covers the main release path.

## 7. Next Agent Handoff (Action Items)

1. **PR after #8**: the change is committed on `feature/remove-background` and pushed to `origin` (user's choice:
   back up the branch now, open the PR once PR #8 merges, so the diff is a clean single commit). Do not fold it into
   PR #8 (wheel/Send To only). Before opening, rebase onto upstream `main` if #8 landed differently.
2. **Linux**: verify the cutout on the VMware VM (`ssh ogvm`, see `docs/LINUX_TESTING.md`); ONNX Runtime ships native
   Linux libraries and the model is in Core, so no code change is expected.
3. **Packaging**: if an MSIX/Store package exists, confirm the ONNX native DLLs are included.
4. **Watch out for**: `Session.Value` is process-wide and lazy; keep it single-threaded-safe rather than creating a
   session per job. The mask upsampling deliberately avoids platform scalers so Windows and Linux results match.
   The 320×320 input size and ImageNet normalization match the model — changing them invalidates the self-test.
