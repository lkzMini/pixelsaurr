# Progress — Pixelsaurr

> This file must always be up to date. A new Claude Code session starts by reading `CLAUDE.md` and then this file.

> Until 2026-12-22 the app was called Lienzo (D-050). Below, `.lienzo` and the folders of old builds are named as they were then.

## Current phase

**Phase 7 — Polish and packaging: done on Windows, waiting for Linux and for Mini's tests** (`docs/TESTING.md`, last three sections). There are packages for both systems that work without installing anything else; the Linux one was made on Windows and **has never been run**. Before it, the image and illustration editors were audited and made as clear as the video one. 946 tests pass on Windows, without warnings. **Latest (2026-12-22, D-059 to D-062):** the image editor works layer by layer: folders, a "This layer / Whole image" selector, handles and guides on the canvas, and an opacity that is seen whole while it is dragged. Before it (D-058): BiRefNet lite finds the subject of a photo, on the computer; it removes the background in one click and also blurs it, takes its color away, brightens the subject or moves it to a layer. A new checkout has to run `tools/fetch-model.*` once. Exact next step: Mini tries "Working layer by layer" and "The subject of a photo" in `docs/TESTING.md`, and on Mint `tools/fetch-model.sh`, build, test and measure it on the laptop. Nothing since D-028 was built or run on Linux. Phases 5 and 6 also wait for Mini's checklists.

**Windows 11 port done (2026-12-21, D-028):** builds without warnings and all 454 tests pass on Windows. Mini tried the app there and reported that it works (the checklist items have not been marked one by one). The changes have not been rebuilt on Linux.

**English project and UI (2026-12-21, D-029):** code, test data, `CLAUDE.md` and `docs/` are in English; the UI starts in English and Spanish is chosen in Settings. 454 tests pass on Windows. Not checked by hand in the app, and not rebuilt on Linux. A `settings.json` from an earlier run keeps `"language": "es"`: pick English in Settings once.

**Video titles (2026-12-31, D-066):** finished and tested without a window on Windows (970 tests, no warnings); GitHub Actions runs them on Windows and Ubuntu. Nobody has used them by hand. Exact next step: Mini tries "Video titles" in `docs/TESTING.md`.

**Eight features of 2026-12-31 (D-067 to D-070):** cut silences, summary, music under the voice, clip speed, clip color, markers and freeze frame, subtitles (whisper.cpp), eleven brushes. Built and tested without a window on Windows, one commit each on `testing`. Nobody has used them by hand. Not verified: speed of subtitles and brushes on the reference laptop, a tablet, and the Windows package on a clean computer (`vcomp140.dll` was added to `build.ps1`; the package is only made and tried by CI on a tag). On Linux only CI. Linux needs `libgomp1` (part of Mint). Exact next step: Mini tries the last two sections of `docs/TESTING.md`.

**Video layout, tabs and summary (2026-12-31, D-071):** the video tools are in the left column, the open tab is filled with the accent color, new tabs are announced, and the summary is saved without asking. 1007 tests pass on Windows without warnings; screenshots without a window at 1366×697 and 1920×1009. Nobody has used it by hand; on Linux only CI. Exact next step: Mini tries "Video layout, tabs and summary" in `docs/TESTING.md`; no merge to `master` and no tag until then.

## Done

### Adjustments before phase 2 (requested by Mini)
- UI tests on an isolated display: `tools/run-isolated.sh` (Xvfb + xdotool, or headless gamescope with GPU). HOME, XDG_* and D-Bus are temporary. The procedure is in `docs/TESTING.md` and in D-014. `tools/measure.sh` now also measures on an isolated display with GPU.
- GPU verified: the app renders with `Mesa Intel(R) UHD Graphics 620 (KBL GT2)`, OpenGL 4.6 (not llvmpipe). It shows in Settings → Rendering, with `pixelsaurr --render-info` and in the log.
- Memory goal: measured as **PSS**, at idle, on the start screen and with no documents (CLAUDE.md and below).

### Phase 1 (see git log `phase 1`)
Core, undo/redo, `.lienzo` format, shell, languages, themes, shortcuts, settings and autosave.

### Phase 2a — Raster canvas, layers, I/O and image operations
- `Pixelsaurr.Core/Raster`: `PixelRect`, `TileGrid`, `PixelCopy`, `PixelEditRecorder`/`PixelEditCommand` (tile-based undo), `ReplaceLayersCommand` and `Viewport` (zoom and pan).
- `Pixelsaurr.Imaging`:
  - `Compositor` (6 blend modes with Skia and premultiplied alpha).
  - `CompositeTileCache` (background tile composition).
  - `ImageImporter` (Skia for the common formats, Magick for the rest, PSD by layers and rasterized SVG; clear errors) and `MetadataReader`.
  - `ImageExporter` (PNG, JPEG, WebP, AVIF, TIFF, BMP and ICO; metadata kept or not).
  - `RasterTransforms` (rotate, flip, change canvas and resize with 4 methods).
- App:
  - Raster editor with `RasterCanvas` (GPU, wheel zoom at the cursor, pan with Space+drag or middle button, Shift+wheel horizontal, checkerboard) and rulers (Ctrl+R).
  - Layer panel: create, duplicate (Ctrl+J), delete, move up and down, eye and lock, name, opacity, blend mode, merge down (Ctrl+E) and flatten.
  - Image menu (image size Ctrl+Alt+I, canvas size Ctrl+Alt+C, rotate 90° and 180°, flip) and Layer menu. File → Export (Ctrl+Shift+E). View → zoom (Ctrl+=, Ctrl+-, Ctrl+0 fit, Ctrl+1 100%).
  - Images open in the background with a cancellable overlay.
- The source EXIF and XMP are stored in the `.lienzo` (optional manifest fields, no version change).
- Tests: 202 in total, all passing.

### Phase 2b — Tools and adjustments
- Core: `RasterSelection` (8-bit mask with anti-aliased edges + SVG outline) and `SetSelectionCommand`; `PixelEditCommand.FromRegion` (undo of a region from its previous copy, without duplicating it).
- Imaging:
  - `Selections` (rectangle, ellipse and lasso; add, subtract, intersect, invert and move with `SKPath` booleans).
  - `PaintStroke`: brush, eraser, shapes, text and fill on a stroke mask (maximum of the dabs, opacity as a ceiling). It reads the "before" from the `PixelEditRecorder` tiles, so it only copies touched tiles.
  - `RasterOps`: flood fill (tolerance and contiguous), eyedropper on the composition, move the selection and clear the selection.
  - `Adjustments`: brightness/contrast, hue/saturation/lightness, exposure (+ gamma), levels, grayscale, invert, Gaussian blur and sharpen (unsharp mask), in parallel bands, cancellable and respecting the selection.
- App:
  - Toolbar on the left (11 tools, each with a key), options bar on top according to the tool, foreground and background colors with `ColorPicker` (X swaps, D resets).
  - Tools: move (with live layer preview; arrows 1 px, Shift 10 px), selections (Shift adds, Alt subtracts), brush and eraser (size, hardness and opacity; `[` and `]` change the size; Shift+click draws a straight line), bucket, eyedropper (right click for the background color), text (dialog with font, size, bold, italic and color), crop (free, original, 1:1, 4:3, 3:2 and 16:9; Enter or double click applies and Esc cancels) and shapes (rectangle, ellipse and line; filled or outline; Shift for square or 45°).
  - Edit: select all (Ctrl+A), deselect (Ctrl+D), invert selection (Ctrl+Shift+I) and clear contents (Del). Image → Adjustments with a slider dialog, live preview recomputed in the background, "Reset" and "Cancel" which restores.
  - Tool keys also work when the focus is on a panel (not in text fields).
  - Shortcuts panel (F1) with a new group of canvas keys.
- Tests: 241 in total, all passing.

### Phase 4a — Video: model, import, library and viewer
- Core (`Pixelsaurr.Core/Timeline`): `MediaTime` (integer ticks, 705,600,000 per second) and rational `FrameRate` (D-021). `VideoDocument` model with video and audio tracks and immutable `Clip`s (source, in point, duration and position). `TimelineEditor` with the pure operations (add, split, move, trim, delete with and without ripple, detach audio, snap points) and `TimelineEditCommand` (exact undo).
- `.lienzo` version 3: the whole timeline in ticks, media by path with their properties. v1 and v2 open (the old clips in seconds are discarded).
- Media: LGPL FFmpeg 8.1 bundled with the app (D-002, `tools/fetch-ffmpeg.sh`); decoder with precise seek (previous keyframe + decode forward) tested with long GOP and VFR; `PreviewPlayer` on its own thread (last seek wins, late frames dropped and counted, 160 MB cache), with an abstract clock; `MediaAnalyzer` with thumbnails and data in `~/.cache/pixelsaurr/library`. VAAPI implemented but not usable on Mint 22 (D-020).
- App: video editor with library, viewer (play/pause, frame by frame, J/K/L, Home/End, full/1/2/1/4 resolution, statistics), import of everything FFmpeg decodes (and images as still clips), relink dialog.

### Phase 4b — Timeline editing
- Clip selection (click, Shift/Ctrl), drag with snapping (8 px) between tracks of the same type, edge trimming with snapping, split with S, Del and Shift+Del (ripple), "Detach audio", zoom (Ctrl+wheel, buttons, fit) and thumbnails on video clips (`FilmstripBuilder`, one PNG strip per video in `~/.cache/pixelsaurr/filmstrips`, generated in the background).
- Edits are computed without touching the document (`PlanMove`, `PlanTrim`): the drag shows the preview and releasing it is a single undo step.
- Tests: 393 in total, all passing.

### Phase 5a — Audio decoding to PCM
- Media: `IMediaBackend.OpenAudio` and `IAudioDecoder` (`AudioBlock`): interleaved float32 PCM at 48 kHz stereo (D-022). `FFmpegAudioDecoder` with `libswresample`; sequential `ReadNext` and sample-exact `ReadAt` (goes back to the previous packet, decodes forward and trims or inserts silence if the PTS jumps; flushes the resampler at the end). `MediaError.NoAudioStream` for files without audio; `FormatInput.AudioInfo` shares the stream data with `Probe`.
- Tests: 11 new (`AudioDecodingTests`) with a 48 kHz f32 WAV pattern that identifies each sample, a 44.1 kHz WAV for resampling and the AAC of the video clip. Total: 404 passing.

### Phase 5c — Waveforms
- `Pixelsaurr.Media/Audio`: `Waveform` (min/max peaks per bucket, 50 per second, 32–4096 buckets) and `WaveformBuilder` (D-024): decodes in the background, saves the binary cache in `~/.cache/pixelsaurr/waveforms` keyed by path, size, date and buckets, reuses the cache if valid and returns null if the file is missing or has no audio.
- App: `TimelineCanvas` draws the waveform on the clips of audio tracks (including a video's linked audio) below the name; `VideoDocumentViewModel.WaveformOf` builds it in the background the first time and invalidates it when the media path changes (relink).
- Tests: 6 new (`WaveformTests` with synthetic PCM for exact peaks, cache and cancellation; `WaveformIntegrationTests` with the pattern WAV, the 44.1 kHz WAV and the video's AAC; a ViewModel test for background building, cache and invalidation on path change). Total: 428 passing.

### Phase 5d — OpenAL output engine and audio master clock
- `Pixelsaurr.Media/Audio`: `IAudioOutput` and `OpenAlAudioOutput` (Silk.NET.OpenAL, D-025) with a 48 kHz context, one source and fixed buffers; sends `AL_FORMAT_STEREO_FLOAT32` if `AL_EXT_float32` is there and otherwise converts to `STEREO16`; clips to [-1, 1] just before queueing. `AudioMixer.MixInto` writes into a reusable buffer and `AudioTimeline` exposes `Empty` and `HasAudio`.
- `Pixelsaurr.Media/Playback`: `AudioPlaybackClock` implements `IPlaybackClock` with a dedicated thread ("Pixelsaurr audio") and the constants `BufferFrames = 1024`, `BufferCount = 4` and `PollIntervalMilliseconds = 5`. It derives the position from `AL_SAMPLE_OFFSET` with exact ticks (14,700 per sample at 1×, 29,400 per frame at 2×); it sounds at 1× and 2× (integer decimation), and at other speeds uses `SystemPlaybackClock` with silent audio. Gaps are queued as silence; with no audio clips it does not open the device; if OpenAL fails it falls back to the system clock and logs it once. It counts and logs underruns, restarting from the last sample played; pause, seek, speed change and timeline change empty the queue without counting an underrun. The UI reads a snapshot without touching OpenAL.
- App: `MediaServices.CreateAudioClock` and `CreatePlayer(clock)`; `AppServices` passes `Settings.AudioOutputDevice`; `VideoDocumentViewModel` connects the timeline on opening, in `OnTimelineChanged` and when a media path changes, and releases the clock in `Close`.
- Tests: 12 new (`AudioPlaybackClockTests` with a fake output for the 1×/2× clock, buffer queue, clipping, gaps, underrun, pause/seek, speeds, no audio, open failure and timeline changes; `MixInto` in `AudioMixerTests`; `OpenAlAudioOutput` smoke test with silent buffers in `OpenALTests`). Total: 440 passing.

### Phase 5d audio fix (D-026)
- `FFmpegAudioDecoder`: cache of the last returned block to serve sequential requests in smaller blocks without discarding the remainder or forcing seeks; 1 s pre-roll in `Seek` (seeks before the target, decodes and discards) for AAC, MP3, Vorbis and Opus; PTS adjustment for `AV_PKT_DATA_SKIP_SAMPLES` so that the MP3 start matches ffmpeg.
- Compared against the ffmpeg reference: `ReadNext`, `ReadAt` 1024/2048 and `AudioMixer` 1024 give a maximum difference of **0** with the OBS AAC (10 s and 18 s); seeks to packet boundaries and between packets also match.
- Tests: 8 new (`AudioCompressedTests`) with real AAC and MP3 generated by the system `ffmpeg` and `f32le` reference: `ReadAt` 1024/2048 vs sequential and reference, `AudioMixer` 1024 vs reference and arbitrary seeks vs the reference from that position. Total: 448 passing.

### Phase 5b — Timeline mixing
- `Pixelsaurr.Media/Audio`: `AudioFormat` (48 kHz stereo float, D-022), `AudioTimeline` (immutable copy of the audio tracks: audible according to mute/solo, track volume and clips with path, source in point, volume and fades) and `AudioMixer` (D-023): `Mix(startSample, frameCount)` pure per sample, videos' linked audio through its clip on an audio track, mute/solo, volume per track and per clip, linear fades, sum without clipping, decoders per clip with LRU cache and closing; missing files or decoding errors give silence.
- Tests: 18 new (`AudioMixerTests` with synthetic PCM and `AudioMixerIntegrationTests` with the real test WAV). Total: 422 passing.

### Phase 5e — Audio controls in the UI
- Header of each **audio** track: mute (M), solo (S) and volume 0–200%. Video tracks have no controls because they do not sound (a video's audio lives in its clip on the audio track). The header went from 112 to 168 px and the audio track from 42 to 52 px.
- "Clip properties" panel (below the library): volume 0–200% and fade in and out in seconds (up to the clip duration). With a video clip selected, its linked audio is edited.
- Undo/redo everywhere: mute and solo are one step each (`ToggleCommand`); consecutive changes of the same volume or fade are merged into one (`SetPropertyCommand`). Texts in Spanish and English.
- During playback, level changes are applied without restarting the audio (D-027).
- Tests: 6 new (5 ViewModel and 1 audio clock). Total: 454 passing.

### Phase 3a — Vector scene, shapes, selection and arrangement
- Core (`Pixelsaurr.Core/Vector`):
  - `Matrix2D`, `Point2` and `Rect2`.
  - Immutable geometries: rounded-corner rectangle, ellipse, line, polygon/star, Bézier path, text and image.
  - Paints (solid, linear and radial gradient), stroke (color, width, dashes, cap, join) and opacity.
  - Nodes with their own matrix: moving, scaling and rotating never touch the geometry. There are groups and layers.
  - Scene commands: each drag is a single undo step.
  - `.lienzo` format v2: stores the whole editable scene and the images in `images/`.
- Vector:
  - Conversion to `SKPath` and back, keeping the curves.
  - Renderer to `SKPicture` and selection queries: the tolerance in screen pixels does not change with zoom, and the stroke and unfilled objects are respected.
  - Snapping to the grid and to objects, align and distribute.
- App:
  - `VectorCanvas` shares the zoom and pan base with the raster one (`ZoomPanCanvas`).
  - Tools V, M, L, U, Y.
  - Selection by click, marquee and with Shift; scale and rotate handles; Alt+drag duplicates; arrows move; Esc cancels the drag.
  - Object menu: group (Ctrl+G), ungroup, Z order with Ctrl+[ and Ctrl+], align/distribute and layers.
  - Properties panel and tree of layers and objects (rename, eye, lock).
- Fix: `KeyRouting.IsEditable` went into an infinite loop when typing in certain text fields, because it mixed the visual chain with the logical one. Now Ctrl+A, Ctrl+Z, Ctrl+Y and Del also stay in the text field.
- Tests: 278 in total, all passing.

### Phase 3b — Pen, pencil, text, booleans, import and export
- Core: `PathEditing` (move anchors and handles, smooth/corner, insert with de Casteljau, delete, nearest node) and `CurveFitting` (Schneider) for the pencil.
- Vector:
  - `BooleanOps`: union, subtract, intersect and exclude with `SKPath.Op`, keeping the curves.
  - Own `SvgImporter` and `SvgExporter` (D-019).
  - `VectorExport`: SVG, PDF (embedded fonts) and PNG (@1x, @2x or any scale, transparent background), all with the selection-only option. "Convert text to paths" option.
- App:
  - Tools: pen (P), direct selection (A), pencil (N) with smoothing and text (T, double click edits).
  - Object → Boolean operations and Convert to path.
  - File → Place file (SVG or image), Open SVG as image and Export with its dialog. Opening a `.svg` opens it as an editable illustration.
  - The options bar wraps to a second row when it does not fit.
  - The layer and object list is now virtualized: with 2000 objects, 166 MB of PSS instead of 535 MB (D-019).
  - Imported objects get localized names ("Rectangle 1"), and the text dialog shows pt in illustration.
- Tests: 323 in total, all passing.

### Audit before phase 6 (2026-12-22)
- **Recording meter:** the test that failed once showed a real fault: a pause of the audio driver was read as silence (`MicrophoneMeter`).
- **Losing work:** the "unsaved" mark could be wrong after undoing past a save; two saves at once could leave the older one; recovery deleted its copy before there was a new one; separating the sound of several clips and moving clips could overlap others; media paths saved on Windows did not open on Linux.
- **Media:** upright phone videos, HD colours, non-square pixels, sound that starts late or has holes, damaged packets and format changes in the middle of a file (`DifficultFilesTests`).
- **Long projects:** background work goes through limited queues (`WorkLane`), waveforms are read at the needed detail, and the playhead and the live take are drawn apart from the timeline (`TimelineOverlay`). The audio and recording threads have priority.
- **Failures:** one tile, picture or thread that fails no longer stops the rest.

### Phase 6 — Video export (D-041 to D-043)
- `Pixelsaurr.Media/Export`: `VideoExporter`, `EncoderProcess`, `VideoEncoders`, `UnfinishedExports`, `ExportSettings`. `FrameComposer` is shared with the viewer.
- App: Export button, File → Export and Ctrl+Shift+E; `ExportVideoWindow` with four presets and advanced options; progress bar with cancel; "Open it" and "Show the folder"; questions when closing.
- Tests compare exported MP4 and WebM with the preview frame by frame, and the sound sample by sample; also cancel, fallback, full failures, closing and saving during an export.

### Audit of the image and illustration editors (2026-12-22, D-046)
- **Images, no edit loses pixels:** undo or saving in the middle of a stroke, layers moved out of the image, locked layers, adjustments that change nothing, exporting over the original photo. Pictures as layers, system clipboard and a crop frame that can be adjusted (`RasterToolTests`, `RasterDocumentViewModelTests`).
- **Illustrations, no edit loses or spoils objects:** a path half drawn when saving or closing, resizing turned objects, stroke width and dashes when scaling, gradients when the colour changes, text and booleans that gave nothing, locked layers, pictures linked from an SVG; export in the background; copy, cut and paste (`VectorSafetyTests`).
- **Clarity:** shared bar with the frequent actions, messages next to the hint, next step for every state, zoom buttons, explained export formats (`CanvasGuidanceTests`, `HintTests`).
- **End to end** (`EndToEndTests`): one job in each editor with the buttons' commands: create, edit, save, close, open and export. Layers, objects and clips come back identical, and the files match what was on the screen (and, in video, what was heard).

### Phase 7 — Polish and packaging (D-044 and D-045)
- `ffmpeg` executable, OpenAL for Linux and the Visual C++ runtime inside the packages; licenses with their notices; icon; `pixelsaurr --check`; `package` command in both build scripts; installer for the current user on Linux.
- Large illustrations: the still part is kept painted (`SceneCache`).
- Checked on Windows: the zip, extracted to a folder with spaces and accents and run with an empty environment and without `ffmpeg` in the PATH, passes `--check`, exports included; no native file needs anything outside the package and Windows.

### After using it (2026-12-22, D-047 to D-049)
- The window and the panels open as they were left (`WindowPlacement`, `WindowMemory`, `PanelMemory`).
- One slider for the whole app (`ValueSlider`, `ValueText`): exact normal value, double click, arrow keys, typed number, one undo step per adjustment.
- Layers keep what is outside the canvas, also in the `.lienzo` (`LayerPiece`, `LayerPieces`).
- `tests/Pixelsaurr.Ui.Tests`: the real window, laid out and clicked in memory.

### New name: Pixelsaurr (2026-12-22, D-050)
- Everything is renamed. The repository is `lkzMini/pixelsaurr` and its folder on the Windows PC `D:\projects\Pixelsaurr`; nothing depends on their name.
- New projects are `.pixelsaurr`. The `.lienzo` ones open and are saved in their own file (`LienzoProjectTests`, with files written by Lienzo 0.1.0).
- The first start copies settings, recent files, autosaves and recordings from the folders of Lienzo and never touches those (`LienzoData`, `LienzoDataTests`, on both kinds of folders).
- New icon, and two spare ones, in `packaging/icons`.

### The image editor by goals (2026-12-22, D-051 to D-056)
- `docs/IMAGE_FEATURES.md` compares with GIMP, Krita and Photopea, and `docs/VIDEO_FEATURES.md` with Kdenlive (nothing from the second was implemented).
- New: magic wand, selection modes and soft edges, removing a background, removing a spot, copying one part over another, hiding without erasing, improve, color temperature, dark and bright areas, straighten, vignette, shadow and outline, the list of goals and "Before".
- After trying it, the mark of the background is adjusted live, with a tint, a bar and a first tolerance chosen for each photo (D-057).
- `Pixelsaurr.Shots` captures only the image editor with `<folder> <variant> image [photo]`, and `Pixelsaurr.Bench` takes `--only <word>` and says the peak of memory.
- 812 tests. `A_cancelled_export_leaves_nothing` failed twice, and `Closing_the_tab_while_recording_keeps_the_take_and_asks_to_save` once, when the tests ran together with other heavy work; both pass alone and in every run since. The wait of the tests went from 5 to 20 s. The cause is not proven.

24 MP photo on the Windows PC (`Pixelsaurr.Bench`, median; the memory is the peak above what was already in use):

| Operation | Time | Memory |
|---|---|---|
| Improve / color temperature / dark and bright areas / vignette | 119 / 55 / 169 / 51 ms | under 10 MB |
| Magic wand | 300–340 ms | 141 MB |
| Mark the background: first time / a click / bar moving / bar let go | 340 / 384 / 26 / 164 ms | 93 / 179 / 8 / 149 MB |
| Remove a spot of 40 / 200 / 600 px | 15 / 12 / 105 ms | up to 21 MB |
| Draw a layer with hidden parts | 125 ms | 116 MB |
| Draw a text with shadow and outline | 288 ms | 247 MB |
| Straighten | 132 ms | 80 MB |
| Keep the before: wait when opening / compress in the background | 52 ms / 1.2 s | 234 MB |

### Working layer by layer (2026-12-22, D-059 to D-062)
- Folders (`LayerTree`), several layers at once, Ctrl+G, thumbnails, and the folders of a PSD.
- `LiveView`: the opacity, and anything that is dragged, seen whole at each value.
- Crop, straighten, turn, flip, resize and adjust act on what is chosen or on the whole image; locked layers are respected, and a window asks before changing them.
- Move (V) chooses, moves, scales and turns on the canvas, with guides. `LayerSource` keeps the original.
- The size of the undo history was counted wrong and could go below zero: fixed.

Measured on the Windows PC with 20 layers of 24 MP (`Pixelsaurr.Bench -- --layers` and `--opacity`):

| | Time |
|---|---|
| Drag the opacity: first picture / next ones / with masks, shadow and folder | 371 / 4.5 / 14 ms |
| Drag a 6 MP drawing / a layer of 24 MP: next pictures | 9 / 21 ms |
| Let go after scaling: 6 MP / 24 MP | 53 / 77 ms |
| Let go after turning: 6 MP / 24 MP | 47 / 239 ms |

Memory: 1.7 GB with the 20 layers (they are not compressed), 2.2 GB while one is dragged and 2.5 GB after scaling and turning several.

### Release 0.1.0 (2026-12-23, D-063 and D-064)
- GitHub Actions builds and tests on Windows and Ubuntu, and a tag `v*` leaves a draft release with the installer, the zip and the `tar.gz`, tried and with their SHA-256.
- First build on Linux since the port: no errors or warnings, and 945 of 946 tests at once. The one that failed was a real error, the sound of a WebM a few milliseconds late with ffmpeg 6.1: fixed. The next run found two more, of both systems: the tooltip of a slider covered the picture during a drag, and tiles changed in batches when the live picture was slow to start. The first Linux package had two more: the license notices were not found, and ONNX Runtime could report its start to Microsoft (D-065).
- `install.sh` no longer deletes the folder of the program, where there could be a project.

## Exact next step

Mini looks at the draft of v0.1.0 in GitHub, tries it (`docs/TESTING.md`, "The release") and publishes it, or says what to fix. Pixelsaurr is licensed under the MIT License (`LICENSE`).

Then Mini tries the program by hand (`docs/TESTING.md`, "Working layer by layer", "The image editor by goals" and "New name") and decides about the AI model (D-051) and the ideas from Kdenlive and then, on Mint: `git pull`, `tools/fetch-ffmpeg.sh`, `./build.sh test`, `./build.sh package`, and the Linux part of phase 7 in `docs/TESTING.md`. Fix what comes up there and close "Re-check on Linux".

## Re-check on Linux (after D-028 and D-029)

- Building, the tests and the package are done by GitHub Actions on Ubuntu 24.04 since 2026-12-23 (D-063). What is below needs the laptop or a person.
- That the app loads the system `libopenal` when there is one, and the one in `openal/` when there is not (D-044). `libopenal.so` must only be in that folder.
- **New name (D-050):** the first start with an existing `~/.config/lienzo`, `~/.local/state/lienzo` and `~/.local/share/lienzo`; `install.sh` next to an installed Lienzo; the new icon in the menu. The copy was only tested on Windows, with folders laid out like the Linux ones.
- **Image editor (D-051 to D-056):** the whole of it, and `Pixelsaurr.Bench` on the V330: opening a photo waits for the copy of the before (52 ms on the PC), and a text with a shadow over a 24 MP photo is the heaviest thing to draw.
- **Layer by layer (D-059 to D-062):** the whole of it, and `Pixelsaurr.Bench -- --layers` on the V330: it needs about 2.5 GB free. The keys held while dragging (Alt may be taken by Cinnamon to move windows).
- **Phase 7:** `tools/fetch-ffmpeg.sh` (it now brings the executable and two more libraries); `./build.sh package`; `install.sh`, the menu entry and its icon; `app/pixelsaurr --check`; that the bundled `ffmpeg` finds its libraries (`LD_LIBRARY_PATH`, only tested by reading the code) and that its VAAPI failing on Mint only means going on with OpenH264; an AppImage with `appimagetool`. The `tar.gz` made on Windows has its permissions checked, but it was never extracted on Linux.
- **Large illustrations (D-045):** `dotnet run -c Release --project tools/Pixelsaurr.Bench -- --vector` on the V330, and dragging with the real mouse: the copy was only checked on software and on ANGLE (Windows).
- Images and illustrations: clipboard with other programs on X11, dropping files on the canvas from Nemo.
- **Window (D-047):** on X11 the position a window reports may not count its frame: open and close several times and check that it does not creep. `tests/Pixelsaurr.Ui.Tests` has only run on Windows.
- Tests touched by D-028: `AppPathsTests`, `SettingsStoreTests`, `LocalizationTests`, `FFmpegLibrariesTests`, `OpenALTests`, `VideoDocumentViewModelTests` and `AudioCompressedTests` (it now allows less than 1024 samples of tail padding).
- Playback looks the same: `PreviewPlayer` now uses `TimerResolution`, which does nothing outside Windows.
- The timecode and shortcuts panel font looks the same (`monospace` is still first).
- `git status` clean after the pull (`.gitattributes` was added).
- Visual design: run `dotnet run -c Release --project tools/Pixelsaurr.Shots -- shots/after` (needs ffmpeg in PATH) and look at the fonts, the monospaced timecode and the colour swatches; try the splitters on X11.
- Phase 5: capture and device list with PipeWire; that `alcSetThreadContext` is found in the system `libopenal` (with two video projects open both sound); unplugging headphones and the microphone; a disk-full take (`errno` 28 is what is recognised); `OpenALTests` still use the real default output with silent buffers.
- D-029: the publish has the `es/` satellite folder (no longer `en/`), the app starts in English without settings and switches to Spanish from Settings. The existing `~/.config/pixelsaurr/settings.json` probably says `"es"`.

- Phase 6: run the tests (they try VAAPI by themselves when there is a card), export on the V330 and read in the log which encoder was used; time it with `dotnet run -c Release --project tools/Pixelsaurr.Bench -- --export video.mp4 14`. "Open it" and "Show the folder" on Cinnamon.
- Audit: the changes in decoding, saving, recovery and thread priority (Linux ignores the priority without permissions).

## Pending

- **License of Pixelsaurr:** MIT, in `LICENSE`.
- **Goals on the reference hardware** (startup, memory, smoothness) with the phase 7 package: not measured, the laptop is needed.
- Trim the FFmpeg libraries (~180 MB unpacked) with an own build. The packages weigh about 140 MB.
- Compositing several raster layers on the GPU, to save the copy of the image (D-017).
- Signing the Windows program: without it Windows warns the first time.

## Build to try by hand (phase 4)

Self-contained Release publish of phase 4 in `publish/fase4/` (the earlier ones are still in `publish/fase3/` and `publish/fase2/`). Code does not use these folders for its builds.

```bash
publish/fase4/lienzo
```

A video, audio, image, `.svg` or `.lienzo` can be passed as an argument.

## Build to try by hand (phase 3)

Self-contained Release publish of phase 3 in `publish/fase3/` (the phase 2 one is still in `publish/fase2/`). Code does not use these folders for its builds.

```bash
publish/fase3/lienzo
```

A `.svg` or a `.lienzo` can be passed as an argument.

## Build to try by hand (phase 2)

Self-contained Release publish of phase 2, with the adjustments before phase 3 (keys in editable fields, focus to the canvas, D-017), in `publish/fase2/`. That folder is only for Mini to try it; Code does not use it for its builds. To launch it:

```bash
publish/fase2/lienzo
```

To open an image directly, pass the path as an argument: `publish/fase2/lienzo photo.jpg`.

## Metrics per phase

Measured with `tools/measure.sh` (published Release, 5 s at idle, median of 3 runs) on the reference hardware. Goals: startup < 2 s and RAM < 200 MB. **RAM is measured as PSS**, at idle, on the start screen and with no documents open; RSS is noted as a reference. Since phase 2 there is also a row "with a 24 MP photo open" (it does not count for the goal, it serves to follow the evolution).

| Phase | Build | Window | RSS | PSS | Anonymous | Heavy libraries loaded at startup |
|-------|-------|--------|-----|-----|-----------|-----------------------------------|
| 0 | Release without publishing (JIT) | ~1.35 s | 175 MB | 87 MB | 50 MB | GL only |
| 0 | publish with R2R (system runtime) | ~0.75 s | 168 MB | 80 MB | 36 MB | GL only |
| 1 | self-contained publish with R2R | ~0.83 s | 181 MB | 122 MB | 41 MB | GL only |
| 1 | publish with R2R (system runtime) | ~0.9 s | 180 MB | 96 MB | 41 MB | GL only |
| 2a | self-contained publish with R2R, isolated display with GPU | ~0.72 s | 185 MB | **121 MB** | 42 MB | GL only |
| 2a | same, **with a 24 MP photo open** | ~0.77 s | 397 MB | 331 MB | 242 MB | GL only (no Magick) |
| 2 | self-contained publish with R2R, isolated display with GPU | ~0.77 s | 187 MB | **123 MB** | 42 MB | GL only |
| 2 | same, **with a 24 MP photo open** | ~0.75 s | 408 MB | 342 MB | 250 MB | GL only (no Magick) |
| 2 (adjustment, D-017) | self-contained publish with R2R, isolated display with GPU | ~0.95 s | 183 MB | **120 MB** | 42 MB | GL only |
| 2 (adjustment, D-017) | same, **with a 24 MP photo open** (tiles shared with the layer) | ~1.0 s | 317 MB | 252 MB | 162 MB | GL only (no Magick) |
| 2 (adjustment, D-017) | same, **24 MP and 3 layers** (`.lienzo` from `Pixelsaurr.Bench --three-layers`) | ~1.0 s | 611 MB | 545 MB | 451 MB | GL only |

Phase 2 timings with 24 MP, on the reference hardware (median): 64 px brush, **3.1 ms per pointer move** including painting and recompositing the tiles (p95 3.4 ms, maximum 11 ms); soft 300 px brush, 3.8 ms per move; adjustments on the whole 24 MP layer: brightness/contrast 142 ms, hue/saturation 202 ms, levels 126 ms, Gaussian blur (radius 8) 114 ms and sharpen 100 ms. The live preview cancels the previous computation when the slider moves, so the UI does not wait for those times.

Timings with 24 MP in phase 2a (`dotnet run -c Release --project tools/Pixelsaurr.Bench`, median): opening a JPEG in 257 ms; compositing all the tiles in 22 ms; recompositing the area of a 64 px dab in 2.3 ms; rotating 90° in 164 ms; resizing to 50% with Lanczos in 2.5 s; exporting JPEG at q90 in 1.2 s.

Phase 3, same conditions: **120 MB of PSS at idle** (RSS 187 MB, window in ~0.74 s). With the 2000-object scene open (`Pixelsaurr.Bench --vector file.lienzo`), **166 MB of PSS** (RSS 236 MB); before virtualizing the object list it was 535 MB.

2000-object scene (`dotnet run -c Release --project tools/Pixelsaurr.Bench -- --vector`; 1366 × 768; medians):

| Operation | GPU (UHD 620, OpenGL) | CPU (software) |
|-----------|----------------------|----------------|
| Record the scene after an edit | 5 ms | 5 ms |
| Zoom/pan frame at 60% | 26 ms | 40 ms |
| Same at 100% | 25 ms | 56 ms |
| Same at 400% | 7 ms | 21 ms |
| Drag 1 object, per move | 35 ms | 53 ms |
| Drag 200 objects, per move | 35 ms | 53 ms |
| Selection click | 0.6 ms | — |
| Marquee over a quarter of the artboard | 17 ms | — |

Since D-045 panning and dragging copy the still part. On the Windows PC (RX 9070 XT, ANGLE and Direct3D 11, like the app; medians): panning at 60% **0.3 ms** (33 ms painting everything), at 100% 0.6 ms (32 ms); dragging 1 object 0.7 ms and 200 objects 7.6 ms per move. **Not measured on the reference laptop.** The table is from before.

With the whole scene in view it reached ~30-40 frames per second; zooming in (fewer visible objects), more than 100.

Note: since phase 2 `tools/measure.sh` measures on an isolated display (gamescope with the real GPU), not on Mini's session. The earlier rows were measured on the real session.

Phase 4, real-time playback of a 1080p H.264 at 30 fps (GOP 60, B-frames; generated with ffmpeg, 10 s per resolution, in software; `dotnet run -c Release --project tools/Pixelsaurr.Bench -- --playback video.mp4 10`). The CPU figure is for the whole process (decoding + converting to BGRA), without the UI drawing:

| Preview | Frames shown | Dropped | Decoding average / worst | CPU (% of one core) |
|---------|--------------|---------|--------------------------|---------------------|
| Full (1920×1080) | 294 | 6 (2.0%) | 10.3 ms / 104 ms | 77% |
| 1/2 (960×540) | 300 | 0 | 8.1 ms / 19 ms | 68% |
| 1/4 (480×270) | 300 | 0 | 5.1 ms / 9 ms | 71% |

The 6 frames dropped at full resolution are from playback start-up (the worst time, 104 ms). It is a synthetic video (`testsrc2`); with real phone videos the times may vary. Memory with phase 4 (`publish/fase4`, isolated display with GPU): **123 MB of PSS at idle** (RSS 186 MB, window in ~0.83 s); with the 1080p video open, 289 MB of PSS. The publish weighs 309 MB (140 MB are the FFmpeg libraries, D-002).

Phase 6, export of 14 s of a noisy 1080p30 video (`Pixelsaurr.Bench --export`), on the Windows PC (Ryzen 5 3600, RX 9070 XT); **not measured on the reference laptop**:

| Export | Speed (times real time) | Size |
|--------|-------------------------|------|
| MP4 1080p, graphics card (AMF) | 3.0 | 93 MB/min |
| MP4 1080p, processor (libx264) | 3.1 | 73 MB/min |
| MP4 720p, processor | 5.7 | 22 MB/min |
| WebM 1080p, processor | 2.9 | 76 MB/min |

Peak memory about 465 MB. The noise makes the files larger than those of a normal video. On this PC the card is not faster, because decoding and composing take most of the time.

## Windows: unverified

- The app tried by hand item by item: Mini reports that it works, but GPU, dialogs, drag and drop, audible audio and sync, microphones and `--render-info` (it is an executable without a console: try it with `| Out-String`) have not been confirmed one by one.
- Startup and memory (there is no `measure.sh` for Windows).
- `fetch-ffmpeg.ps1` and `build.ps1` with Windows PowerShell 5.1 (they were run with PowerShell 7).

## Blockers

_None._

## Open risks

- **Idle memory:** 121 MB of PSS (goal < 200 MB). The reference RSS is 185 MB, but ~40 MB are the Mesa driver's `libLLVM`, shared with other apps.
- **Memory with a large photo:** ~250 MB of PSS with 24 MP and one layer, and ~545 MB with 3 layers (breakdown in D-017). With several visible layers, the composition cache still costs a copy of the image; compositing on the GPU is pending. While an adjustment dialog is open a copy of the region is added (96 MB for 24 MP), freed on closing it; a brush stroke adds a mask of 1 byte per pixel (24 MB) while it lasts.
- **FFmpeg on other platforms:** decided (D-002: bundled LGPL 8.1 libraries). Fedora was not tried. The libraries add ~140 MB to the package.
- **Files in use on Windows:** while the project is open, media cannot be moved or deleted from Explorer (D-028). To "relink" the tab has to be closed first.
- **VAAPI in the preview:** not usable on Mint 22 with the bundled libraries (it needs libva ≥ 2.21, there is 2.20; D-020). The code path exists but is not verified.
- **Buffer copy when saving** large images (D-011).

## Unverified

- **Layer by layer** (2026-12-22): checked with tests and headless captures; not with a real mouse, nor on the laptop. The PSD with folders was built by the tests, not by Photoshop.
- **New name** (2026-12-22): the copy of the data was run on a copy of Mini's real folders, not on the real ones; the notice about what could not be copied and the icon on the real taskbar were not seen.
- **Phase 7** (2026-12-22): the Windows package on a computer that really has nothing installed (it was imitated with an empty environment, but this PC has the Visual C++ runtime in the system); the SmartScreen notice; everything on Linux ("Re-check on Linux"). The packaged window was not opened: only `--check`.
- **Window, sliders and layers outside** (2026-12-22): checked with the real window in memory. Not tried: two real monitors, a real change of scale, real maximizing, and the sliders with a real mouse or touchpad.
- **Images and illustrations** (2026-12-22): checked with tests and headless captures; not with a real mouse, the system clipboard, real drops or a tablet.
- **Export** (2026-12-22): checked by tests and headless captures. Not tried by hand: the system save dialog, "Open it", "Show the folder", the files on phones, TVs and social networks, long projects, and speed and temperature on the laptop. VAAPI has never run; AMF was used by the tests on this PC.
- **Audit fixes** (2026-12-22): covered by tests on Windows; long projects were not tried on the laptop.
- **Waveform of the processed sound** (2026-12-22, D-040): checked with tests and headless captures; dragging with a real mouse during real playback, and its speed with long recordings on the laptop, were not tried.
- **Zoom and scroll bar** (2026-12-22, D-039): the buttons and the bar were driven with simulated input in the headless tool; Ctrl + wheel, a touchpad and following during real playback were not tried by hand.
- **Recording view, voice improvement and timeline layout** (2026-12-22, D-036 to D-038): tested with fake devices, synthetic sound and headless screenshots. Not tried with a real microphone or real voice: meter thresholds, microphone volume, how much the noise reduction helps and whether it leaves artefacts, how each effect sounds, gapless playback while moving sliders, analysis time on long files and the CPU cost on the reference hardware. Right click on a clip, the row menus and the transition drag from the new tab were not driven with a real mouse. Not built on Linux.

- **Visual design** (2026-12-22): every screen, menu, list and popup was looked at, but only in headless renders (software, no window manager). Not seen for real: hover and focus, tooltip placement (headless puts forced tooltips in a corner), dragging the splitters, high-DPI scaling. Native file pickers are drawn by the system and are not styled.
- **Image editor by goals** (2026-12-22): tested with generated images and seen in headless captures. Not tried with real photos, a real mouse or a tablet.
- **After the phase 5 feedback** (2026-12-22): one-click recording with a real microphone, the guide, and transitions heard and seen in motion. Clicking "+", clicking and dragging the transition buttons and dragging a block's edge were driven with simulated mouse input in the headless tool, not with a real one. Blending speed on the reference hardware was not measured.
- **HEIC, real camera AVIF, RAW (DNG/CR2/NEF…) and Photoshop PSD:** there are no files in `samples/local/`. AVIF and PSD were tested with files generated by Magick/ffmpeg (tests), HEIC can only be read (there is no encoder to generate one) and RAW remains untested. To test it, put files in `samples/local/` (it is in .gitignore).
- The raster editor on the real GPU was only seen with `--render-info` and measurements. The UI captures are from Xvfb (software rendering).
- **Tools, checked by Code on Xvfb:** brush, rectangular selection with dashed outline, bucket inside the selection, crop with frame and Enter, rectangle, text with the dialog, Hue and saturation with live preview and Cancel restoring, and tool keys with the focus outside the canvas. **Not checked visually** (they have ViewModel or engine tests): elliptical and lasso selection on screen, move with preview, eyedropper, the `ColorPicker` dropdown, the rest of the adjustments and how smooth the brush feels with the real mouse (the measured number is 3 ms per move).
- The text and adjustment dialogs with a real window manager: on Xvfb there is none and the keyboard goes to the window under the pointer.

- **Drag and drop** from the file manager: it is implemented, but Code could not simulate a real drag. It did verify opening from the command line, which uses the same code path.
- **File picker for opening** (Ctrl+O): not tried live; the save one was, which is the same GTK portal.
- New illustration and new video project dialogs, "Discard all" in recovery, two instances open at once and the damaged-settings notice in the UI. All of that has ViewModel or Core tests, but was not tried visually.
- Fedora: nothing tried. Windows 11: see "Windows: unverified".
- Reading real RAW (DNG/CR2/NEF) and HEIC/AVIF files (phase 2).
- **Phase 5f/5g/5h:** **not checked by hand or with a real device:** OpenAL capture (`OpenAlAudioInput` has never opened a microphone), `ALC_EXT_disconnect` for capture and playback, latency and alignment of takes, the recording bar, the "R" button, the level meter, the timeline scroll bar and header alignment.

- **Phase 3a, checked by Code on Xvfb:**
  - Creating an illustration.
  - Drawing a rectangle, a line, a star and an ellipse.
  - Selecting, moving, scaling from a corner and rotating.
  - Ctrl+A and Ctrl+G, and renaming the group in the tree.
  - Recovering the illustration after a forced shutdown.

  **Not checked visually** (they have ViewModel tests): selection marquee, snapping to objects with guides, gradients in the panel, align and distribute from the bar, lock and eye in the tree.

- **Phase 3b, checked by Code on Xvfb:** pen with curve and Enter; pencil closing a circle; boolean subtract (keeps the curve, one undo step); direct selection moving a node; text with its dialog (keys do not switch tools); SVG/PNG export dialog; opening an SVG with CSS, gradient and text; recovering after a forced shutdown; the 2000-object list (expanding groups, click and Ctrl+click, following the canvas selection).

  **Not checked visually** (they have tests): converting nodes with Alt, inserting nodes with double click, Backspace in the pen, editing a text with double click, the other three booleans, Convert to path, Place file, the file picker when exporting and opening the exported files in Inkscape or a browser. The GPU timings are from the benchmark; with the real mouse in the app they were not measured (gamescope does not accept xdotool input).

- **Phase 4b, checked by Code on Xvfb:** splitting with S, dragging a clip with its audio, trimming an edge, Shift+Del, selection with yellow border and thumbnails on the clip. **Not checked visually** (they have ViewModel and Core tests): dragging between video tracks, snapping on screen, multiple selection, Ctrl+wheel zoom, "Detach audio" and the bar buttons with a narrow window.
- **Phase 5a:** decoding tested with WAV, AAC and MP3 generated with the system `ffmpeg`; **not checked** on Windows and Fedora or with exotic formats (FLAC, OGG, container audio with irregular PTS).
- **Phase 5b:** mixing tested with synthetic PCM, with the real test WAV and with real AAC/MP3 (D-026); **not checked** with real music/video audio in several formats or real listening on the laptop.
- **Phase 5c:** peaks and cache tested with synthetic PCM, pattern WAV, 44.1 kHz WAV and AAC; **not checked visually** the waveform drawing in `TimelineCanvas` (it has a ViewModel test and compiles, it was not captured on Xvfb) or the invalidation through the relink dialog (it was tested by changing the media path, which is what the dialog does).
- **Phase 5d:** engine and clock tested with a fake output and `OpenAlAudioOutput` passed a smoke test with OpenAL Soft (48 kHz context, silent buffers, `Play`, `SampleOffset` and queue); **not checked**: real listening, latency, audio/video sync and underruns with real audio on the laptop, device choice in Settings, or Windows/Fedora.
- **Phase 5e:** checked by Code on Xvfb (with `ALSOFT_DRIVERS=null`, no sound): aligned headers, clip panel, typing a fade, dragging both sliders, muting during playback and Ctrl+Z. **Not checked:** real listening to each control (about 85 ms latency expected), solo with several tracks on screen, the light theme, the English UI and the controls with more tracks than fit in the 260 px of the timeline (vertical scrolling was added in phase 5h).
- **Phase 4a, checked by Code on Xvfb:** opening an mp4 from the command line (project, library with thumbnail and data, video clip with its audio), click on the timeline moving the playhead and playback with Space (61 frames, 0 dropped in software). **Not checked visually** (they have ViewModel or engine tests): the relink dialog, importing images and audio, J/K/L, changing the preview resolution, drag and drop, and everything on Windows and Fedora. The viewer's statistics text is slightly cut off in narrow windows.

## Phase history

| Phase | Status | Commit | Notes |
|-------|--------|--------|-------|
| 0 — Environment and skeleton | done (2026-12-19) | see `git log --grep "phase 0"` | 29 tests; empty window in 1.55 s and about 180 MB |
| 1 — Foundation | done (2026-12-19) | see `git log --grep "phase 1"` | 127 tests; window in ~0.83 s; ~181 MB of RSS |
| 2 — Image editor | done (2026-12-19) | see `git log --grep "phase 2"` | 241 tests; 3 ms brush per move with 24 MP; 123 MB of PSS at idle |
| 3 — Vector illustration | done (2026-12-19) | see `git log --grep "phase 3"` | 323 tests; 2000 objects at ~35 ms per frame on the GPU; 120 MB of PSS at idle |
| 4a — Video: model, import, library and viewer | done (2026-12-19) | see `git log --grep "phase 4a"` | 384 tests; LGPL FFmpeg 8.1 bundled (D-002); VAAPI not usable on Mint 22 (D-020) |
| 4b — Video: timeline editing | done (2026-12-19) | see `git log --grep "phase 4:"` | 393 tests; move, trim, split, delete, detach audio, zoom and thumbnails |
| 5a — Audio: decoding to PCM | done (2026-12-20) | see `git log --grep "phase 5a"` | 404 tests; 48 kHz stereo float32 PCM with libswresample and sample-exact seek |
| 5b — Audio: timeline mixing | done (2026-12-20) | see `git log --grep "phase 5b"` | 422 tests; `AudioTimeline` + `AudioMixer` with mute/solo, volume and fades |
| 5c — Audio: waveforms and cache | done (2026-12-20) | see `git log --grep "phase 5c"` | 428 tests; `WaveformBuilder`, binary cache in `~/.cache/pixelsaurr/waveforms` and drawing on the timeline |
| 5d — Audio: OpenAL engine and master clock | done (2026-12-20) | see `git log --grep "phase 5d"` | 448 tests; `AudioPlaybackClock` + `OpenAlAudioOutput` with 1024×4 buffers, clock from `AL_SAMPLE_OFFSET`, underruns counted; `ReadAt`/seek fix (D-026) with real AAC/MP3 |
| 5e — Audio: controls in the UI | done (2026-12-21) | see `git log --grep "phase 5e"` | 454 tests; mute/solo/volume per track, volume and fades per clip |
| 5 — Video, part 2 (audio and voice-over) | done, not tested by hand (2026-12-22) | see `git log --grep "video:"` | D-030 to D-040 |
| 6 — Video export | done, not tested by hand (2026-12-22) | see `git log --grep "export"` | 598 tests; identical to the preview by construction (D-041) |
| 7 — Polish and packaging | done on Windows, not run on Linux (2026-12-22) | see `git log --grep "phase 7"` | 658 tests; packages for Windows and Linux (D-044) |
