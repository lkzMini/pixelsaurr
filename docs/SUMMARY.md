# Summary — Pixelsaurr

State on 2026-12-22, at the end of phase 7 and with the new name (the app was called Lienzo, D-050). Details are in `PROGRESS.md`; the reasons, in `DECISIONS.md`.

## 1. What was done

- **Core:** documents, undo with a limit by steps and memory, `.pixelsaurr` format (and the older `.lienzo`), settings, autosave and recovery, and the copy of the data Lienzo kept.
- **Shell:** start screen, tabs, English and Spanish, dark and light themes, shortcuts and their panel, a first steps guide, drag and drop.
- **Images:** layers and folders with blend modes, each one cropped, turned, scaled and adjusted on its own or all at once, handles and guides on the canvas, selections by shape and by color, removing a background with a model that runs on the computer (or by its color), changing only the background or the subject, removing spots, copying one part over another, hiding without erasing, brush, eraser, fill, text, crop, straighten, shapes, shadow and outline, twelve adjustments with live preview, a list of goals, the before while a button is held, resize and rotate, system clipboard, pictures as layers. Opens what ImageMagick reads; exports seven formats.
- **Illustrations:** shapes, pen, pencil, text, gradients, strokes, groups, alignment, snapping, booleans, object tree, clipboard. Opens SVG; exports SVG, PDF and PNG.
- **Video:** import, library, several tracks, cut, trim, ripple delete, transitions, titles, mixing, waveforms of what will be heard, voice-over recording with a meter, noise reduction, tone and level. Exports MP4, WebM, MP3 and WAV exactly as previewed.
- **Packages:** Windows installer and zip, and Linux `tar.gz` with installer, all with `ffmpeg` and their licenses; `pixelsaurr --check` tests them. GitHub Actions builds and tests every change on both systems, and makes each release as a draft (D-063, D-064).

Added on 2026-12-31: cut silences and summaries, music that goes down under a voice, clip speed and color, markers and freeze frame, subtitles written on the computer, and eleven brushes (CHANGELOG.md, D-067 to D-070). Unverified: everything by hand, the reference laptop, a tablet, and the package with the speech library on a clean computer.

## 2. How to build and run it

`README.md` has the commands and `SETUP.md` the details. In short, on Windows `tools\fetch-ffmpeg.ps1` and `tools\fetch-model.ps1`, then `.\build.ps1 run`, `test` or `package`; on Linux `tools/fetch-ffmpeg.sh` and `tools/fetch-model.sh`, then the same with `./build.sh`.

## 3. What is missing with respect to CLAUDE.md

- The goals on the reference laptop (startup, memory, smoothness) were not measured with the current version.
- The AppImage is prepared in `build.sh`, but was never made.
- VAAPI export exists, but has never run. VAAPI in the preview cannot work on Mint 22 with the bundled libraries (D-020).

## 4. Known problems

- Titles use the fonts of the computer and have no fallback for characters the chosen font lacks, such as emoji.
- While a video project is open on Windows, its files cannot be moved or deleted.
- Several full-size layers use a lot of memory (about 545 MB with three layers of 24 MP, 1.7 GB with twenty, and up to 2.5 GB while they are changed).
- Finding the subject of a photo needs 2 GB of free memory and several seconds, on the processor. With less memory it goes by color, and hair has to be corrected by hand (D-058).
- An older version of the app opens a project with hidden parts or effects without them (D-053).
- The Windows program is not signed, so Windows warns the first time.
- The Windows package weighs 225 MB, mostly FFmpeg and the model.

## 5. What remains unverified

- **Linux with a person in front:** GitHub Actions builds it, runs every test, opens the window without a screen, and installs, updates and removes the package. Nobody has used it on Mint since the Windows port, and VAAPI and a real microphone have never been tried there.
- On Linux, bringing the data of an existing Lienzo.
- Working layer by layer with a real mouse, a PSD with folders made by Photoshop (only one built by the tests was opened), and 20 layers of 24 MP on the reference laptop.
- The Windows package on a computer that really has nothing installed.
- The new image tools with real photos, and their speed on the reference laptop, above all the model that finds the subject.
- ONNX Runtime and `tools/fetch-model.sh` on Linux (the script ran on Windows, only when the model was already there).
- Video titles by hand, on either system (D-066).
- Real use by hand of recording, export, and the new bars of images and illustrations.
- Opening the window with two real monitors, another scale, or maximized.
- HEIC, camera RAW and Photoshop files made by real programs.

## 6. Main decisions

- FFmpeg libraries of a fixed version inside the app, LGPL, so both systems behave the same (D-002, D-044).
- The app makes every frame and sound of an export and `ffmpeg` only compresses, so the file matches the preview (D-041).
- An `ffmpeg` installed on the computer goes before the bundled one, because it usually compresses better (D-044).
- The image editor asks what the person wants to achieve, and hides instead of erasing (D-053, D-056).
- Every action says whether it changes one layer or the whole image, and a layer keeps its original while it is scaled or turned (D-061, D-062).
- The model that finds the subject ships with the app, runs only on the processor and is loaded only while it works (D-058).
- Hints, reasons and next steps are part of the screen, not of a manual (D-031, D-046).

## 7. Next steps

1. Decide what to take from Kdenlive (`VIDEO_FEATURES.md`).
2. Try the Windows package on another computer.
3. On Mint: install the package of the release, use it, and measure.
4. Publish the repository under the MIT license (`LICENSE`).
5. Go through the pending checklists in `TESTING.md` for phases 5, 6 and 7.
6. A smaller FFmpeg build, and signing the Windows program.
