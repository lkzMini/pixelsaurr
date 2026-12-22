# Pixelsaurr — lightweight media editor (image, vector illustration, basic video)

It was called Lienzo until 2026-12-22 (D-050).

A single desktop application, native and fast, that covers what the user needs from Photoshop, Illustrator and a basic video editor. It does not compete with professional suites: it covers a limited set of tools well, without gaps, and starts and responds quickly.

## Language

- **Everything written into the project is in English:** code, identifiers, comments, log messages, test names and test data, scripts, documentation (this file and `docs/`) and commit messages.
- **Chat replies to the developer are in Spanish.**
- The UI starts in **English**; Spanish is the second language, chosen in Settings. `Resources/Strings.resx` is the English (neutral) text and `Strings.es.resx` the Spanish one; every new key goes in both.

## Developer context

- Developer: Mini.
- Platforms: **Windows 11** and **Linux Mint 22 (Ubuntu 24.04 base, Cinnamon/X11)**; the same code has to compile, pass the tests and run on both. Fedora KDE (Wayland) is secondary. Development was on Mint up to phase 5e; since 2026-12-21 it is also on Windows 11.
- Reference hardware (the minimum on which it has to run smoothly): Lenovo V330-15IKB laptop, Intel Core i5-8250U, Intel UHD 620 integrated graphics, 12 GB of RAM, Linux Mint 22.3 (X11).
- Windows 11 development PC: Ryzen 5 3600, Radeon RX 9070 XT, 32 GB. It is much faster than the laptop: performance and memory goals are still measured on the reference hardware.
- Philosophy: native and lightweight. Electron, Chromium, CEF, WebView, Tauri or any web UI are **forbidden**.

## Stack (fixed; change only with a justification in docs/DECISIONS.md)

- **.NET 10 (LTS), C#**, `Nullable` enabled, analyzers on.
- **UI: Avalonia** (latest stable version; verify it on NuGet before starting), MVVM with **CommunityToolkit.Mvvm**. No ReactiveUI.
- **2D rendering: SkiaSharp** (the same Skia as Avalonia), with custom controls for canvases and timeline (`ICustomDrawOperation` or equivalent), redrawing only the dirty areas.
- **Image input/output: Magick.NET** to read and export as many formats as possible. Internally the app works with `SKBitmap` / its own buffers.
- **Vector:** own document model on top of `SKPath`. Import SVG with **Svg.Skia**. Export SVG (`SKSvgCanvas`), PDF (`SKDocument`) and PNG.
- **Audio and video decoding for preview: FFmpeg libraries through FFmpeg.AutoGen**, with the bindings version matching the system libraries (detect it with `ffmpeg -version` and the installed `.so` files; Mint 22 ships FFmpeg 6.1). The libraries are bundled with the app (D-002) and downloaded with `tools/fetch-ffmpeg.sh` or `tools\fetch-ffmpeg.ps1`.
- **Final render and export: the `ffmpeg` executable** run as a process, fed with the frames and the sound that the app composes with the preview's own code (D-041), and progress read with `-progress pipe:1`. It is the most robust option regarding codecs.
- **Audio (playback, mixing and microphone recording): OpenAL Soft through Silk.NET.OpenAL** (on Linux, the system libopenal on top of PipeWire or PulseAudio; on Windows, the one shipped by `Silk.NET.OpenAL.Soft.Native`, D-028). Tests never open the real audio output on Windows. If a real blocker appears, propose an alternative in DECISIONS.md before changing it.
- **Tests: xUnit** for everything that is not UI.
- Do not add heavy dependencies without justifying them in DECISIONS.md. Before adding one, check that it is maintained and that its license is compatible (MIT/Apache/BSD; dynamically linked LGPL is fine; write down the licensing implications of FFmpeg).

## Architecture

```
Pixelsaurr.sln
src/Pixelsaurr.App        Avalonia UI: shell, views, ViewModels, canvas and timeline controls
src/Pixelsaurr.Core       document models, commands/undo, project format, settings (no Avalonia references)
src/Pixelsaurr.Imaging    raster operations, I/O with Magick.NET, filters
src/Pixelsaurr.Vector     vector scene, path tools, booleans, import/export
src/Pixelsaurr.Media      demux/decode with FFmpeg, frame cache, audio engine, timeline engine, export
tests/Pixelsaurr.*.Tests
docs/
build.sh / build.ps1   same commands: build, test, run, publish, clean
```

Principles:

- `Core`, `Imaging`, `Vector` and `Media` do not depend on the UI and can be tested on their own.
- Undo/redo with the command pattern, the same in all three modes. Configurable limit (100 steps or 1 GB of memory by default).
- Nothing heavy on the UI thread: decoding, filters, thumbnails, waveforms and export run in the background and can be cancelled.
- Cache (thumbnails, proxies, waveforms) in the XDG folder (`~/.cache/pixelsaurr`) or in `%LOCALAPPDATA%\Pixelsaurr\cache` on Windows.
- `.pixelsaurr` project format (the older `.lienzo` files must always open, and are saved in place): a zip with `manifest.json` (versioned) and resources. Raster layers are stored as PNG inside the zip. Video and audio media are **referenced** by path, not copied, with a "relink" dialog if the file is missing. Voice recordings are saved next to the project.

## Features

### Shell (common)

- Start screen: New image, New illustration, New video project, Open, Recent.
- Drag and drop files: opens the right type (image → raster editor, SVG → vector, video/audio → video project).
- Several documents in tabs. Dark theme by default, with a light option.
- UI in **English and Spanish** with resource files (English by default).
- Standard keyboard shortcuts (Ctrl+Z/Ctrl+Y, Ctrl+S, Ctrl+O, Space = play, S = split, Del, etc.) and a panel listing them.
- Autosave and recovery after an unexpected shutdown.
- Settings: ffmpeg path (auto-detected), cache folder, audio input and output devices, language, theme and undo limit.
- Errors when opening a format: a clear message saying what is missing (for example, a Magick delegate or a codec), never a crash.

### Image editor (raster)

- **Open:** JPG, PNG, WebP, GIF (first frame, with a notice), BMP, TIFF, HEIC/HEIF, AVIF, ICO, PSD (layers if Magick exposes them; otherwise flattened), SVG (rasterized at the chosen size) and camera RAW if the delegate is available.
- **Export:** PNG, JPG (quality), WebP (quality or lossless), AVIF, TIFF, BMP, ICO; option to keep or strip metadata.
- **Canvas:** zoom (wheel, fit to screen, 100%), panning (Space+drag or middle button), checkerboard background for transparency and optional rulers.
- **Layers:** create, delete, duplicate, reorder, hide and lock; opacity; blend modes Normal, Multiply, Screen, Overlay, Darken and Lighten; merge down and flatten.
- **Tools:** move; rectangular, elliptical and lasso selection; brush (size, hardness, opacity); eraser; paint bucket (tolerance); eyedropper; text (font, size, color); crop (free or fixed ratio); shapes (rectangle, ellipse, line).
- **Adjustments with live preview:** brightness/contrast, hue/saturation, exposure, levels, grayscale, invert, Gaussian blur and sharpen.
- **Image:** resize (with resampling method), canvas size, rotate 90/180 and flip.
- **Performance:** a 24 MP photo opens and moves smoothly on the reference hardware; the brush has no visible lag (rendering by tiles or dirty regions).

### Illustration (vector)

- Artboard with presets (A4, Letter, 1080×1080, 1920×1080) and custom size.
- **Objects:** rectangle (rounded corners), ellipse, line, polygon/star, **pen with Bézier curves** (add, move and convert nodes, drag handles), freehand pencil with smoothing, and text.
- **Properties:** fill (solid, linear or radial gradient), stroke (color, width, dashes, cap, join) and opacity.
- **Selection and transformation:** click, marquee, Shift to add; handles to move, scale and rotate; group/ungroup; Z order; align and distribute; snapping to the grid and to other objects.
- **Boolean operations:** union, subtract, intersect and exclude (`SKPath.Op`).
- Tree panel of layers and objects.
- **Import:** SVG, and raster images placed as objects.
- **Export:** SVG, PDF and PNG (@1x, @2x or any scale), with the option to export only the selection.

### Video editor (basic, but complete in the basics)

- **Import** everything FFmpeg can decode: mp4, mkv, webm, mov, avi, mp3, wav, flac, ogg, m4a; images as still clips.
- **Media library** with thumbnail, duration and technical data.
- **Timeline:** several video and audio tracks. A video clip comes in with its linked audio; **"Detach audio"** turns it into an independent clip on an audio track.
  - Drag clips; trim from the edges; **split at the playhead (S)**, as many times as needed; delete segments, with or without closing the gap (ripple); magnetic snapping; timeline zoom.
  - Thumbnails on video clips and **waveform** on audio clips.
  - Mute, solo and volume per track; volume and fade in/out per clip.
- **Viewer:** play/pause, drag the playhead, step frame by frame, J/K/L, preview resolution (full, 1/2, 1/4) so it is smooth on weak hardware, and audio in sync with the video.
- **Voice-over recording (priority):** choose the microphone, arm an audio track, record from the playhead **while the video plays**, with an optional countdown and a live level meter. The result stays as a clip on the track, saved as WAV next to the project. Option to mute the other tracks while recording, and latency compensation setting.
- **Export:** presets MP4 H.264 + AAC (1080p, 720p), WebM VP9 + Opus and audio only (MP3 or WAV); also custom resolution, fps, CRF or bitrate. Hardware encoding (VAAPI on Intel) if available, with a software fallback. Progress bar and cancellation; exports in the background without blocking the UI.

## Phases (in order; do not skip any)

0. **Environment and skeleton:** check `dotnet --list-sdks`, `ffmpeg -version`, the libav* libraries, libopenal and the fonts. Write `docs/SETUP.md` with the exact commands Mini has to run for whatever is missing. Create the solution, `build.sh`/`build.ps1`, and get an empty window running.
1. **Foundation:** Core models, undo/redo, `.pixelsaurr` format, shell (start, tabs, settings, languages, theme, shortcuts), autosave.
2. **Image editor.**
3. **Vector illustration.**
4. **Video, part 1:** import, library, viewer and timeline editing.
5. **Video, part 2:** audio engine, mixing, waveforms and voice-over recording.
6. **Video export.**
7. **Polish:** performance on the reference hardware, crash recovery, packaging (Linux: self-contained publish with `.desktop` file and icon, AppImage if it can be done without complications; Windows: published folder).

When closing each phase: it compiles without errors, the tests pass, the phase's manual checklist is added to `docs/TESTING.md`, a `phase N: ...` commit is made and `docs/PROGRESS.md` is updated.

## Working rules

- **Do not use `sudo`**, and on Windows do not install anything without asking. If a system package is needed, add it to `docs/SETUP.md` and to the "Blockers" section of `PROGRESS.md`, and carry on with whatever does not depend on it.
- Verify the real versions of NuGet packages before using them; do not assume.
- Goals on the reference hardware: startup under 2 s, less than 200 MB of RAM at idle and no UI freezes. RAM is measured as **PSS** (`tools/measure.sh`), at idle, on the start screen with no documents open; RSS is also recorded as a reference.
- UI testing: never on Mini's real session (not their mouse, keyboard or display). An isolated display and xdotool are used through `tools/run-isolated.sh`, and no files are created or deleted outside the project and temporary folders (see `docs/TESTING.md`). On Windows there is no isolated display: Code does not drive the UI, Mini tests it.
- Anything changed on one system that could not be checked on the other is noted in `docs/PROGRESS.md`.
- Do not claim something works without compiling it and running the tests. UI that could not be checked visually goes under "Unverified".
- `docs/PROGRESS.md` is always up to date: current phase, what is done, **the exact next step** and the blockers. If the session may be cut off by a usage limit, commit and update PROGRESS.md first, so a new session can resume without losing anything.
- Important decisions go in `docs/DECISIONS.md` (what was decided, why, and which alternatives were discarded).
- Clear code, no obvious comments and no dead code.

## Final delivery: `docs/SUMMARY.md` (in English)

1. What was done, module by module.
2. How to build and run it (Linux and Windows).
3. What is missing with respect to this document.
4. Known problems and bugs.
5. What remains unverified.
6. Decisions taken and why.
7. Suggested next steps, in order of priority.
