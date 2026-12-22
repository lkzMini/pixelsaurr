# Summary — Pixelsaurr

State on 2026-12-22, at the end of phase 7 and with the new name (the app was called Lienzo, D-050). Details are in `PROGRESS.md`; the reasons, in `DECISIONS.md`.

## 1. What was done

- **Core:** documents, undo with a limit by steps and memory, `.pixelsaurr` format (and the older `.lienzo`), settings, autosave and recovery, and the copy of the data Lienzo kept.
- **Shell:** start screen, tabs, English and Spanish, dark and light themes, shortcuts and their panel, a first steps guide, drag and drop.
- **Images:** layers with blend modes, selections by shape and by color, removing a background, removing spots, copying one part over another, hiding without erasing, brush, eraser, fill, text, crop, straighten, shapes, shadow and outline, twelve adjustments with live preview, a list of goals, the before while a button is held, resize and rotate, system clipboard, pictures as layers. Opens what ImageMagick reads; exports seven formats.
- **Illustrations:** shapes, pen, pencil, text, gradients, strokes, groups, alignment, snapping, booleans, object tree, clipboard. Opens SVG; exports SVG, PDF and PNG.
- **Video:** import, library, several tracks, cut, trim, ripple delete, transitions, mixing, waveforms of what will be heard, voice-over recording with a meter, noise reduction, tone and level. Exports MP4, WebM, MP3 and WAV exactly as previewed.
- **Packages:** Windows zip and Linux `tar.gz` with installer, both with `ffmpeg` and their licenses; `pixelsaurr --check` tests them.

## 2. How to build and run it

`README.md` has the commands and `SETUP.md` the details. In short, on Windows `tools\fetch-ffmpeg.ps1`, then `.\build.ps1 run`, `test` or `package`; on Linux `tools/fetch-ffmpeg.sh`, then the same with `./build.sh`.

## 3. What is missing with respect to CLAUDE.md

- The goals on the reference laptop (startup, memory, smoothness) were not measured with the current version.
- The AppImage is prepared in `build.sh`, but was never made.
- VAAPI export exists, but has never run. VAAPI in the preview cannot work on Mint 22 with the bundled libraries (D-020).

## 4. Known problems

- While a video project is open on Windows, its files cannot be moved or deleted.
- Several full-size layers use a lot of memory (about 545 MB with three layers of 24 MP).
- Removing a background goes by color: hair, or a background full of things, has to be corrected by hand (D-051).
- An older version of the app opens a project with hidden parts or effects without them (D-053).
- The Windows program is not signed, so Windows warns the first time.
- The packages weigh about 140 MB, mostly FFmpeg.

## 5. What remains unverified

- **Everything on Linux since the Windows port:** build, tests, package and installer.
- On Linux, bringing the data of an existing Lienzo.
- The Windows package on a computer that really has nothing installed.
- The new image tools with real photos, and their speed on the reference laptop.
- Real use by hand of recording, export, and the new bars of images and illustrations.
- Opening the window with two real monitors, another scale, or maximized.
- HEIC, camera RAW and Photoshop files made by real programs.

## 6. Main decisions

- FFmpeg libraries of a fixed version inside the app, LGPL, so both systems behave the same (D-002, D-044).
- The app makes every frame and sound of an export and `ffmpeg` only compresses, so the file matches the preview (D-041).
- An `ffmpeg` installed on the computer goes before the bundled one, because it usually compresses better (D-044).
- The image editor asks what the person wants to achieve, and hides instead of erasing (D-053, D-056).
- Hints, reasons and next steps are part of the screen, not of a manual (D-031, D-046).

## 7. Next steps

1. Decide whether to add a local AI model to remove backgrounds (D-051), and what to take from Kdenlive (`VIDEO_FEATURES.md`).
2. Try the Windows package on another computer.
3. On Mint: build, test, package, install, and measure.
4. Choose a license for Pixelsaurr before publishing it.
5. Go through the pending checklists in `TESTING.md` for phases 5, 6 and 7.
6. A smaller FFmpeg build, and signing the Windows program.
