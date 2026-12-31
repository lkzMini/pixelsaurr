# Manual tests — Pixelsaurr

Each phase adds its checklist of manual tests here (mostly UI, which the automated tests do not cover). Mini goes through it and marks each item.

Legend: `[ ]` not tried · `[x]` works · `[!]` fails (write the detail underneath)

UI labels quoted below are the English ones, the default language.

Reference hardware: Lenovo V330-15IKB, Intel Core i5-8250U, Intel UHD 620, 12 GB of RAM, Linux Mint 22.3 (X11).

## How Code tests the UI (isolated display)

Code **never** drives Mini's real session (not their mouse, keyboard or `:0` display). For every interactive test it uses `tools/run-isolated.sh`:

```bash
tools/run-isolated.sh start               # Xvfb on a free DISPLAY (:90, :91, …), 1366×768, software rendering
tools/run-isolated.sh xdo mousemove 220 300 click 1
tools/run-isolated.sh xdo key ctrl+n
tools/run-isolated.sh type "text"
tools/run-isolated.sh shot /temporary/path/capture.png
tools/run-isolated.sh stop
tools/run-isolated.sh gpu-check           # which render backend the app really uses
tools/run-isolated.sh start --gpu         # headless gamescope: Xwayland on the real GPU, no visible window
```

- `HOME`, `XDG_CONFIG_HOME`, `XDG_STATE_HOME`, `XDG_CACHE_HOME` and `XDG_RUNTIME_DIR` point to a temporary folder (`$PIXELSAURR_UI_DIR`, `/tmp/pixelsaurr-ui` by default). The app runs with a private session D-Bus (`dbus-run-session`), so file dialogs, the portal and the keyring open on that isolated display and never on Mini's desktop.
- Xvfb has no GPU: Avalonia draws in software there. It is good for checking behavior and taking captures. To measure performance or check the GPU, `--gpu` is used (gamescope with the headless backend), which does not allow captures.
- Test files are created only inside the project or temporary folders.
- To see the backend on the real session, Mini can open Settings → "Rendering" or run `pixelsaurr --render-info` (prints the backend of the first frame and exits).

---

## Phase 0 — Environment and skeleton

Automated (Code ran it on 2026-12-19 on the reference hardware): builds in Debug and Release with 0 warnings and 0 errors; 29/29 tests pass.

- [ ] `./build.sh` builds without errors or warnings.
- [ ] `./build.sh test` ends with `failed: 0` (includes the environment tests: FFmpeg 6.1, OpenAL, Magick.NET, Svg.Skia).
- [ ] `./build.sh run` opens a window titled "Pixelsaurr" (1240×680 since phase 1), centered on the screen.
- [ ] The window uses the dark theme (dark background, gray "Pixelsaurr" text in the center).
- [ ] The window can be moved, resized (not below 800×500), maximized and closed with the X; on closing, the process ends (the terminal returns to the prompt).
- [ ] Startup: with `./build.sh build Release` and then `src/Pixelsaurr.App/bin/Release/net10.0/pixelsaurr`, the window appears in under 2 s. (Code measured 1.55 s.)
- [ ] Idle memory: `ps -o rss= -C pixelsaurr` shows less than 200 MB. (Code measured about 180 MB: it is close to the limit, see PROGRESS.md.)
- [ ] `./build.sh publish` produces `publish/linux-x64/pixelsaurr` and that executable opens the window.
- [ ] Windows 11: see the "Windows 11" checklist at the end.

---

## Phase 1 — Foundation (shell, documents, undo, format, settings, autosave)

Automated (Code ran it on 2026-12-19 on the reference hardware): builds in Debug and Release with 0 warnings; 127/127 tests pass (Core 60, Imaging 26, Media 15, Vector 1, App 25). Code already tried the items marked with ✔︎ live, driving the app with XTest (real clicks and keys over X11), with temporary XDG folders. It is still worth going over them.

To avoid mixing with your real configuration, you can test with temporary folders:

```bash
XDG_CONFIG_HOME=/tmp/lz/c XDG_STATE_HOME=/tmp/lz/s XDG_CACHE_HOME=/tmp/lz/k ./build.sh run
```

**Start screen and tabs**
- [ ] ✔︎ Starts in English, with the dark theme and the "Start" tab (no close button).
- [ ] ✔︎ "New image…" opens the dialog (name, width, height, background); Enter creates the document in a new tab.
- [ ] "New illustration…": choose each preset (A4, Letter, 1080 × 1080, Full HD) and "Custom" (width and height appear).
- [ ] "New video project…": 1080p or 720p and the fps; it is created with "Video 1" and "Audio 1".
- [ ] With several tabs: Ctrl+PageDown / Ctrl+PageUp cycle through them; each tab's ✕ closes it.

**Undo and redo**
- [ ] ✔︎ "Add layer" adds a layer, the tab shows "•" and so does the window title.
- [ ] ✔︎ Ctrl+Z undoes; the Edit menu shows "Undo: Add layer" and "Redo: Add layer".
- [ ] Ctrl+Y and Ctrl+Shift+Z redo.
- [ ] Going back with Ctrl+Z to the saved state removes the "•".
- [ ] In Settings, set "Undo steps" to 3, add 5 layers and check that Ctrl+Z undoes only 3.

**Save and open**
- [ ] ✔︎ Ctrl+S on a new document opens "Save as"; on saving, the tab takes the file name and the "•" disappears.
- [ ] ✔︎ The `.pixelsaurr` is a zip with `manifest.json` and one PNG per layer (`unzip -l file.pixelsaurr`).
- [ ] Ctrl+Shift+S saves a copy under another name.
- [ ] Close the tab, open the file with Ctrl+O: the same layers come back.
- [ ] ✔︎ The file shows up under "Recent" (on the start screen and in File → Open recent); if you delete it from disk, it appears as "(not found)" and disabled.
- [ ] Opening a file that is already open just switches to its tab.
- [ ] Opening a damaged `.pixelsaurr` (for example, a renamed `.txt`) shows "is not a valid Pixelsaurr project" and the app keeps working.
- [ ] ✔︎ Opening an image, an SVG or a video shows a message saying in which phase it arrives, without crashing.

**Drag and drop**
- [ ] Dragging a `.pixelsaurr` from the file manager (Nemo) onto the window opens it.
- [ ] Dragging several files at once opens all of them (and warns about the ones not supported yet).

**Closing with changes**
- [ ] ✔︎ Ctrl+Q with unsaved changes asks "Save / Don't save / Cancel"; "Save" saves and exits.
- [ ] "Cancel" leaves the app open; "Don't save" exits without saving.
- [ ] The same when closing the window with the X and when closing a tab with changes.

**Autosave and recovery**
- [ ] ✔︎ With a modified document, wait a minute, kill the app (`pkill -9 pixelsaurr`) and open it again: "Recover documents" appears with the title, time and path.
- [ ] ✔︎ "Recover selected" opens the document with its changes and marked as modified ("•").
- [ ] "Discard all" deletes the autosaves (they do not come back on the next start).
- [ ] Closing the recovery dialog with the X or Esc deletes nothing: it appears again on the next start.
- [ ] With two Pixelsaurr windows open at once, neither offers to recover the other's documents.
- [ ] A normal exit leaves nothing in `~/.local/state/pixelsaurr/autosave/`.

**Settings (Ctrl+,)**
- [ ] ✔︎ Change the language to Español and save: the whole UI switches to Spanish immediately, menus included. Switch back to English the same way.
- [ ] ✔︎ Change the theme to Light: it applies immediately. Also from View → Dark theme / Light theme.
- [ ] ✔︎ Audio: the output list shows "System default" and your sound card. Also check the input (microphone) list.
- [ ] "Detect" for ffmpeg shows "Works: /usr/bin/ffmpeg (ffmpeg version 6.1.1…)". An invalid path shows the not-found notice.
- [ ] Settings persist across restarts (`~/.config/pixelsaurr/settings.json`).
- [ ] If `settings.json` is damaged (write garbage into it), on start it warns and renames it to `settings.json.corrupt`.

**Shortcuts**
- [ ] ✔︎ F1 opens the shortcuts panel; Esc or F1 closes it.
- [ ] Try each shortcut in the list.

**Performance (reference hardware)**
- [ ] `./build.sh publish` and then `tools/measure.sh`: the window appears in under 2 s (Code measured ~0.83 s) and idle RSS stays below 200 MB (Code measured ~181 MB RSS and ~122 MB PSS). Magick, libav and OpenAL do not appear in the "heavy libs" column.

---

> **2026-12-19, Mini's manual test (real session, with GPU) of the phase 2 and 3 builds:** brush, zoom, phone photos, adjustments, pen, pencil, booleans and exports work. The items in those areas are marked `[x]`; the rest of each checklist is still untried.

## Phase 2a — Raster canvas, layers, open/export and image operations

Automated (Code ran it on 2026-12-19): builds with 0 warnings and 202 tests pass (including blend modes against hand-computed values, tile-based undo with 24 MP, opening and exporting every format that can be generated, and rotate, flip, canvas and resize). Code tried the items with ✔︎ on an isolated display (Xvfb, software rendering).

**Open**
- [ ] ✔︎ Open a large JPEG (File → Open, or `pixelsaurr photo.jpg`): an "Opening…" overlay appears and then the image fitted to the window.
- [x] Try real photos of yours: phone JPG (must come out upright, not rotated), PNG with transparency, WebP, animated GIF (warns that it opened the first frame), BMP, TIFF, ICO.
- [ ] HEIC/HEIF and AVIF from a phone. A camera RAW (DNG, CR2, NEF…), if you have one. A PSD with layers: the layers should show with their names.
- [ ] SVG: asks for the size (keeping proportion) and opens it rasterized.
- [ ] A damaged file (for example, a `.jpg` that is really text) shows a clear message, without crashing.
- [ ] "Cancel" on the overlay while a very large image opens: nothing is opened.

**Canvas**
- [x] Mouse wheel: zoom centered on the cursor; the status bar shows the % and the position in pixels.
- [x] Middle button and drag pans. So does Space + drag with the left button.
- [ ] Shift + wheel pans horizontally and Ctrl + wheel vertically.
- [ ] Ctrl+0 fits to screen, Ctrl+1 goes to 100%, Ctrl+= and Ctrl+- zoom in and out.
- [ ] ✔︎ Rulers at the top and left, with the numbers of the current zoom; Ctrl+R hides them.
- [ ] An image with transparency shows the checkerboard background.
- [ ] At high zoom (800% or more) pixels look sharp; zoomed out, the image looks smooth, without jagged edges.
- [x] With a 24 MP photo, zoom and panning feel smooth on your laptop.

**Layers**
- [ ] ✔︎ "+" adds a layer above the selected one; Ctrl+J duplicates it ("… copy").
- [ ] ↑ and ↓ change the order; "✕" deletes it (the last one cannot be deleted).
- [ ] The eye hides and shows; the lock locks (in phase 2b the tools do not paint on locked layers).
- [ ] Change the name from the text box.
- [ ] Opacity: dragging the slider updates the image live; one Ctrl+Z undoes the whole drag at once.
- [ ] Blend modes: with a color layer over a photo, try Multiply, Screen, Overlay, Darken and Lighten.
- [ ] Merge down (Ctrl+E) and Layer → Flatten image; both are undone with Ctrl+Z.

**Image**
- [ ] ✔︎ Rotate 90° clockwise and Ctrl+Z.
- [ ] Rotate 90° counter-clockwise, 180°, and flip horizontally and vertically.
- [ ] Image size (Ctrl+Alt+I): with "Keep aspect ratio" the height follows the width; try the 4 methods (nearest neighbour on a small image to see sharp pixels).
- [ ] Canvas size (Ctrl+Alt+C): enlarge with the position in a corner and a white fill; shrinking crops.

**Export (Ctrl+Shift+E)**
- [x] Export to PNG, JPEG (at low quality the difference shows), WebP lossy and lossless, AVIF, TIFF, BMP and ICO, and open each file in another viewer.
- [x] JPEG of an image with transparency: the dialog warns and the result has a white background.
- [x] Phone photo with "Keep metadata": the exported file keeps date, camera, etc. (for example with `exiftool` or the file properties). Without the option it has no EXIF.
- [ ] The status bar shows "Exported to …".

**Save**
- [ ] Save as `.pixelsaurr` a photo with several layers, opacities and modes; close and reopen: everything stays the same.

---

## Phase 2b — Tools and adjustments

Automated (Code ran it on 2026-12-19): builds with 0 warnings and 241 tests pass. Code tried the items with ✔︎ on an isolated display (Xvfb, software rendering).

**Tools** (bar on the left; the key in parentheses selects them)
- [x] Brush (B): paint with the mouse; change size, hardness and opacity at the top. `[` and `]` shrink and enlarge. At 50% opacity, going over the same spot within one stroke does not darken it further. Shift+click draws a straight line from the end of the previous stroke.
- [x] **Smoothness:** with a 24 MP photo and a 50–300 px brush, the stroke follows the mouse with no visible lag.
- [ ] Eraser (E): leaves transparency (the checkerboard shows).
- [ ] ✔︎ Rectangular selection (M): the dashed outline appears. Also try elliptical (O) and lasso (L). Shift at the start adds, Alt subtracts.
- [ ] Clicking without dragging with a selection tool deselects. Ctrl+A, Ctrl+D and Ctrl+Shift+I (invert) from the keyboard and from the Edit menu.
- [ ] With an active selection, the brush, eraser, bucket and adjustments only affect what is selected. Del clears the selected content.
- [ ] Move (V): dragging moves the layer live; with a selection, it moves the selected pixels and the outline. Arrows move 1 px (Shift: 10 px).
- [ ] ✔︎ Bucket (G): fills the area similar to the clicked point; try tolerance 0 and 100, and "Contiguous" turned off.
- [ ] Eyedropper (I): click takes the foreground color; right click, the background one.
- [ ] ✔︎ Text (T): click on the image, type, choose font, size, bold and color, and OK. Ctrl+Z removes it.
- [ ] ✔︎ Crop (C): drag a frame (the outside darkens); Enter or "Crop" applies, Esc or "Cancel" discards it. Try the 1:1 and 16:9 ratios (dragging taller than wide flips the ratio).
- [ ] ✔︎ Shapes (U): rectangle, ellipse and line; with and without "Filled"; Shift makes a square/circle or a line at 45°.
- [ ] Colors: open the foreground and background color pickers; X swaps them and D goes back to black and white.
- [ ] A locked or hidden layer is not painted and the status bar says why.
- [ ] Tool letters work after closing a dialog or clicking in the layers panel, but not while typing the layer name.

**Adjustments** (Image → Adjustments)
- [x] Hue and saturation: moving a slider changes the image live; "Cancel" leaves it as it was.
- [x] Brightness and contrast, Exposure, Levels, Gaussian blur and Sharpen: live preview, "Reset" and "OK" (one Ctrl+Z undoes it).
- [x] Grayscale and Invert apply directly.
- [x] With a 24 MP photo, moving the sliders does not freeze the window.
- [x] Unchecking "Preview" shows the original image; checking it shows the adjustment again.

**Shortcuts**
- [ ] F1 shows the new "Image tools" group with each tool's letter.

## Phase 3a — Illustration: shapes, selection and arrangement

Code already checked the items with ✔︎ on the isolated display (Xvfb). It is still worth repeating them with the real mouse.

**Draw and select**
- [ ] ✔︎ New illustration → A4: the artboard shows with a shadow.
- [ ] ✔︎ Rectangle (M), ellipse (L), line (U) and polygon/star (Y): dragging creates the shape and leaves it selected. Shift makes equal proportions.
- [ ] ✔︎ With the arrow (V): a click selects and dragging moves. A single Ctrl+Z undoes the whole drag.
- [ ] ✔︎ A corner handle scales; outside a corner, it rotates. The shape does not distort when rotating and scaling.
- [ ] A marquee from an empty spot selects what it touches. Shift adds or removes.
- [ ] A thin line can be picked by clicking near it, also at 10% and 800% zoom.
- [ ] An ellipse with no fill is picked only by its edge.
- [ ] Esc during a drag cancels it. Arrows move 1 pt and with Shift 10 pt. Alt+drag duplicates.

**Arrange**
- [ ] ✔︎ Ctrl+A and Ctrl+G group. Ctrl+Shift+G ungroups.
- [ ] Ctrl+] and Ctrl+[ change the order; with Shift it goes to the front or back.
- [ ] The align and distribute buttons on the bar work with 3 objects.
- [ ] Snap to objects shows guides while moving. Snap to grid with 10 pt catches.

**Properties and tree**
- [ ] Solid fill, linear and radial gradient (change the angle and colors). No fill.
- [ ] Stroke: color, width, dashes ("4 2"), cap, join and opacity.
- [ ] X, Y, width, height and rotation from the panel. Corner radius and number of star points.
- [ ] ✔︎ Rename in the tree: Ctrl+A and Del delete the field's text, not the selection.
- [ ] The eye hides and the lock prevents selecting. Layers can be added and deleted.

**File**
- [ ] Save as `.pixelsaurr`, close and open: the scene comes back editable (groups, gradients, rotations).
- [ ] ✔︎ Forced shutdown: recovery restores the illustration.

## Phase 3b — Pen, pencil, text, booleans, import and export

Code already checked the items with ✔︎ on Xvfb.

**Pen and nodes**
- [x] Pen (P): a click adds a corner, dragging pulls handles, Enter finishes. A click on the first node closes the shape.
- [x] Backspace deletes the last node; Esc or double click finish.
- [x] Direct selection (A): clicking a shape shows its nodes; dragging a node moves it and one Ctrl+Z undoes it.
- [x] Alt+click on a node turns it from corner to smooth; Alt+dragging a handle breaks the symmetry.
- [x] Double click on a segment adds a node; "Delete nodes" and Del remove them.
- [x] A rotated rectangle can be edited by nodes (it becomes a path without moving).

**Pencil and text**
- [x] Pencil (N): a stroke that ends near its start stays closed. More smoothing gives fewer nodes.
- [ ] ✔︎ Text (T): click, type and OK. The size is in pt.
- [ ] Double click on a text edits it. Font, size, bold, italic and alignment from the panel.

**Booleans**
- [x] Ellipse + rectangle → Subtract front: the curve is preserved.
- [x] Union, intersect and exclude. Convert to path a rotated star.

**Import and export**
- [ ] ✔︎ Open an `.svg`: it opens as an editable illustration, with names in the UI language.
- [ ] An SVG with filters or masks warns about what was skipped.
- [ ] Place file: an SVG comes in as a group; a PNG or JPG as an image.
- [x] Export (Ctrl+Shift+E): the dialog shows options according to the format and the size in px.
- [x] Export SVG and open it in Firefox or Inkscape. With "Convert text to paths" the text stays as outlines.
- [x] Export PDF and check in the viewer that the text can be selected (embedded font).
- [x] Export PNG @2x and with a transparent background. "Export the selection only" crops to the object.

**Large scene**
- [ ] ✔︎ Open the 2000-object scene: the layer list responds; expand a group, click and Ctrl+click.
- [x] Zoom and panning with the real mouse: they feel smooth.


## Phase 4a — Video: model, import, library and viewer

Before testing: `tools/fetch-ffmpeg.sh` and build. To check with your own videos, put them in `samples/local/`.

**Import and library**
- [ ] ✔︎ File → Import media (Ctrl+I) with an mp4: it appears in the library with thumbnail, duration and data (resolution, codec, fps, audio).
- [ ] Import mkv, webm, mov, avi, mp3, wav, flac, ogg and m4a: they all come in (audio ones without a video thumbnail).
- [ ] Import an image: it becomes a 5 s still clip.
- [ ] Open a video from the start screen, with Open or by dragging it onto the window: it creates a project with the video's size and fps and the clip on the timeline.
- [ ] A file that is not media, or is corrupt, shows a clear message and does not close the app.
- [ ] The second time the same file is imported, the thumbnail appears instantly (cache in `~/.cache/pixelsaurr/library`).
- [ ] Double click on a media item, or "Add to timeline": it comes in with its linked audio on the audio track.

**Viewer**
- [ ] ✔︎ Space plays and pauses; the playhead advances and the time matches the video.
- [ ] ✔︎ Click and drag on the ruler or the tracks moves the playhead; the picture follows without stalling.
- [ ] ←/→ step one frame; Shift+←/→, 10 frames; Home and End jump to the ends.
- [ ] L plays; L several times goes up to 2× and 4×. J plays backwards (slow with a long GOP, expected). K pauses.
- [ ] 1/2 and 1/4 preview: the picture drops in resolution and playback stays smooth. With 1080p, look at "dropped" frames in the status line.
- [ ] A video with a long GOP or variable rate: dragging the playhead always lands on the requested frame.
- [ ] Audio **does not play** yet (phase 5).

**Project**
- [ ] Save and reopen the `.pixelsaurr`: the timeline comes back the same.
- [ ] Rename or move a video and reopen the project: "Relink media" appears with the list of missing files; "Locate…" picks one, "Search a folder…" resolves several.
- [ ] Cancelling the dialog leaves the clips on the timeline, without picture, and warns.

**Tracks**
- [ ] Add video and audio tracks with the buttons.

## Phase 4b — Timeline editing

Test with `publish/fase4/pixelsaurr a_video.mp4`. Everything can be undone with Ctrl+Z.

**Selection and movement**
- [ ] ✔︎ Clicking a clip selects it (yellow border); Shift or Ctrl+click adds or removes. Clicking empty space deselects and moves the playhead.
- [ ] ✔︎ Dragging a clip moves it; its linked audio goes with it. It does not overlap its neighbors.
- [ ] Drag a video clip to another video track (add one with "Add video track"); it does not go into an audio track.
- [ ] Snapping: bringing the clip edge within 8 px of the playhead, another clip or 0 makes it stick.
- [ ] Several selected clips move together.

**Trim and split**
- [ ] ✔︎ Dragging a clip's left or right edge trims it (the cursor changes); it does not go past the media length or the neighbors. The linked audio is trimmed the same way.
- [ ] ✔︎ S splits at the playhead (or the "Split (S)" button); with clips selected, only those. Repeating it many times does not move the cuts (they land on exact frames).
- [ ] With no clip under the playhead, S warns and does nothing.

**Delete**
- [ ] ✔︎ Del deletes the selected clips (and their linked partner) and leaves the gap.
- [ ] ✔︎ Shift+Del, or "Ripple delete", shifts what follows to the left.
- [ ] "Detach audio": afterwards the video can be deleted or moved without the audio (and vice versa).

**Zoom and thumbnails**
- [ ] Ctrl+wheel zooms in and out at the cursor; the − and + buttons and "Fit" do too; the wheel alone scrolls.
- [ ] ✔︎ Video clips show thumbnails that change with the content; zooming in shows more. The second time you open the project they appear instantly (cache `~/.cache/pixelsaurr/filmstrips`).
- [ ] Ctrl+Z / Ctrl+Y undo and redo each operation (move, trim, split, delete) in a single step.
- [ ] Saving and reopening keeps the exact cuts and positions.
- [ ] With your own 1080p video: play with 1/2 and 1/4 preview without skips; look at "dropped" in the viewer bar.

---

## Phase 5e — Audio controls

Automated (Code, 2026-12-21): 454/454 tests passing. To test by hand: `./build.sh run`, with a video with sound and a music file.

- [ ] Open the video, import the music and add it to the timeline on a second audio track ("Add audio track", then drag the clip).
- [ ] Play and move a track's volume: it changes right away, without cuts or clicks.
- [ ] M mutes the track and S leaves only the marked ones playing, also during playback.
- [ ] Click the video clip: the volume under "Clip properties" affects its sound.
- [ ] Set 2 s of fade in and 2 s of fade out: the sound rises at the start and falls at the end.
- [ ] Ctrl+Z and Ctrl+Y undo and redo each change, and the controls move on their own.
- [ ] Save, close and reopen: the values are kept.

---

## Phase 5 — Voice-over recording, timeline scrolling and review

Needs a microphone. Use headphones, so that the speakers do not bleed into the take.

Arming and saving
- [ ] In a new video project, press "R" on the audio track: the level meter appears and moves when you speak. Press it again: the meter goes away (and the system stops showing the microphone as in use).
- [ ] Press "● Record" with no track armed: a message asks to arm one.
- [ ] Arm and record in a project that was never saved: the save dialog appears; cancelling it records nothing.

Recording
- [ ] Import a video, save the project, place the playhead in the middle, arm and record with a 3 s countdown: the countdown shows, the video plays, "■ Stop" ends it and a clip appears from the starting point with its waveform. The WAV is next to the project.
- [ ] Space and K stop the recording; seeking, J and L do nothing while recording.
- [ ] Listen to the take against the video. Clap on a visible event: if the sound is late, raise "Latency (ms)" and record again. Note the value that lines up.
- [ ] Record again over the first take: the first one is untouched and the new one goes to another track.
- [ ] Ctrl+Z removes the take (clip, library entry, new track) in one step; Ctrl+Y brings it back.
- [ ] "Mute other tracks": while recording only the armed track is heard; afterwards everything is heard again.
- [ ] Record past the end of the timeline: the time keeps counting and the whole take is kept.
- [ ] Countdown "0 s" starts at once; pressing the button during a countdown cancels it and creates no file.
- [ ] Choose another microphone in the list, with a track armed: the meter follows the new one and the choice is remembered.

Failures
- [ ] Unplug the microphone while recording: a message appears and the take up to that moment is on the timeline.
- [ ] With no microphone (or microphone access disabled in Windows settings), arming shows a message and nothing else happens.
- [ ] Close the tab while recording: it asks to save, and after saving and reopening the take is there.
- [ ] Unplug or switch off the headphones during playback: the playhead keeps moving; pause and play again brings the sound back on the new device.

Timeline and several projects
- [ ] Add audio tracks until they do not fit: a scroll bar appears; the wheel over the track headers scrolls; headers and rows stay aligned; the ruler stays put; the wheel over the tracks still scrolls in time.
- [ ] Drag a clip to the bottom edge: the tracks scroll.
- [ ] With two video projects open, play one, then the other, close one and play the remaining one: both have sound.
- [ ] Add a long audio file to an empty project, then add a video: the video and its audio go after the audio, without overlapping.
- [ ] The recording bar in Spanish, and in the light theme.

## Visual design (docs/DESIGN.md)

In both themes and both languages:
- [ ] Menus, drop-downs and tooltips are readable; hovering an icon button shows a highlight and its tooltip.
- [ ] Tab through a dialog and a panel: the focus ring is visible.
- [ ] Every icon-only button does what its tooltip says (layers, illustration toolbar, timeline toolbar, transport).
- [ ] Drag each splitter (layers, properties and tree, library, inspector, timeline): the panels resize and the canvas follows.
- [ ] After dragging a splitter, the keyboard shortcuts still work (Space, S, tool letters).
- [ ] The two colour swatches of the image editor open the colour picker.
- [ ] At the smallest window size nothing is unreachable.
- [ ] Record a take: the button turns into Stop, the level meter and the countdown show.

## Windows 11 (port, D-028)

Automated (Code ran it on 2026-12-21): `.\build.ps1 test` passes all 454 tests, `build Release` and `publish` without warnings. Code **did not open the app**: there is no isolated display on Windows. Mini opened it on Windows and reported that it works (2026-12-21); the items below have not been marked one by one.

- [ ] `.\publish\win-x64\pixelsaurr.exe` opens the start screen without a console window.
- [ ] Settings: "Detect" finds `ffmpeg.exe`; output devices and microphones appear; "Rendering" says GPU.
- [ ] Open a photo, paint with the brush, undo, save `.pixelsaurr` and export PNG and JPG.
- [ ] Illustration: rectangle, pen, text, and export SVG and PDF.
- [ ] Video: import an mp4 and an mp3, see thumbnails and waveforms, play with Space. Sound plays and stays in sync.
- [ ] Play a 60 fps video: the viewer's dropped-frame counter stays close to 0.
- [ ] The phase 5e checklist (audio controls).
- [ ] Choose another output device in Settings and play.
- [ ] Drag and drop a file from Explorer; open one passing the path as an argument.
- [ ] Paths with spaces, accents and "ñ" (open, save, thumbnails).
- [ ] Kill the app with unsaved changes (Task Manager) and recover on reopening.
- [ ] The viewer's timecode does not jitter during playback (monospace font).

## Default language (D-029)

- [ ] With no `settings.json`, the app starts in English.
- [ ] Settings → Language → Español switches everything to Spanish, and it is still Spanish after restarting.
- [ ] A `settings.json` that already says `"language": "es"` still starts in Spanish.

## After the phase 5 feedback (D-031, D-035)

One-click recording, on a new video project that was never saved:
- [ ] Press Record: the countdown runs and it records, without any dialog; a voice track appears once.
- [ ] Record again over part of the take: only the overlapped stretch is replaced; Ctrl+Z brings it back.
- [ ] Press the microphone button of another row and record: the take goes there.
- [ ] Save: the WAV files are now next to the project; reopen it and everything plays.
- [ ] Record without saving, close the app: the WAV stays in `%LOCALAPPDATA%\Pixelsaurr\recordings`.

Explaining the app:
- [ ] The guide appears the first time, can be skipped, and Help → the guide opens it again.
- [ ] Every button has a tooltip; a disabled one says why.
- [ ] The line above the timeline, canvas or artboard says what to do next.

Design:
- [ ] Menus, lists, tooltips, Settings and every dialog look alike, in both themes and languages.
- [ ] Make the window narrow and record: nothing in the bar is cut off.

Transitions (two clips touching):
- [ ] Click the "+" on the cut: a dissolve appears; play across it and listen to the sound.
- [ ] Drag "Through black" onto a cut and "Through white" onto the start of the first clip.
- [ ] Drag a block's end, type a duration in the panel, change the type, Delete it, Ctrl+Z each time.
- [ ] Ask for a very long duration: it is limited and the panel says why.
- [ ] Put two whole files one after the other and dissolve: the panel explains the still picture.
- [ ] Drag "Dissolve" to a place with no cut: the hint line explains why it cannot go there.
- [ ] Save, reopen: the transitions are still there.

## After trying recording (D-036 to D-038)

Recording, with the microphone and speakers you normally use:
- [ ] Press Microphone without recording: speak and watch the meter; move "Microphone volume" until it says "Good level"; press again to turn it off.
- [ ] Press Record, stay quiet one second, then talk: a red clip appears at once on the voice row and grows with your voice.
- [ ] Move the microphone volume while recording; shout once and whisper once: the meter says too loud and too quiet.
- [ ] Press Stop: the take stays where the red clip was.

Improve voice:
- [ ] Press "Improve voice" (toolbar), then the blue button on the right; play.
- [ ] While playing, turn "Hear it without changes" on and off: no cut in the sound.
- [ ] Switch each effect and move its slider while playing; try the ready-made tones.
- [ ] Ctrl+Z and Ctrl+Y; save, close and reopen: the settings are there.
- [ ] Record with a fan on, without the quiet second: the panel explains why noise cannot be removed.

Timeline area:
- [ ] "Delete and close the gap" on the toolbar; "More": separate the sound, add rows. Right click a clip for the clip actions.
- [ ] Each sound row shows silence, listen alone and record buttons, clearly marked while on, also in a narrow window; "⋯" improves its sound.
- [ ] The three transition buttons on the toolbar: click one, and drag one onto a cut.
- [ ] Make the window narrow: nothing is cut off. Repeat in Spanish and in the light theme.

## Timeline zoom, scroll bar and effect names (D-039)

- [ ] + and −: each press doubles or halves, around the red line. Ctrl + wheel zooms where the mouse is.
- [ ] Zoom in until the ruler counts frames; zoom out past the whole project; "fit" shows all of it.
- [ ] The bar under the tracks appears only when something is off screen; drag it and click on it.
- [ ] Zoomed in, press Space: the view follows the red line.
- [ ] The sound panel names noise reduction, equalizer, compression and normalize, in both languages.

## Waveform that shows what will be heard (D-040)

- [ ] Drag the row volume and the clip volume and fades: the drawing follows at once, also while playing, without cuts.
- [ ] Mute or solo a row: flat line with "Silenced".
- [ ] "Improve voice", then drag each control: the drawing changes; the value and its sentence are next to it.
- [ ] Raise clip and row volume until red shows: the message explains what to do. Undo removes it.
- [ ] "Hear it without changes": original drawing plus yellow outline.
- [ ] A long recording (10 min or more) on the laptop: controls stay responsive while the drawing catches up.

## Phase 6 — Exporting a video (D-041 to D-043)

Use a project with two cuts, a transition, a fade, a take with "Improve voice" and a muted row.
- [ ] Press Export (blue button under the viewer), leave the marked card and choose where to save. Go on editing meanwhile.
- [ ] When it ends, press "Open it": it looks and sounds like the preview (transition, fade, voice, muted row).
- [ ] Export again as the light MP4, as WebM and as only the sound; open each one. Send the light one to a phone.
- [ ] Open "Advanced options": change size and quality; the line under the cards says what will come out.
- [ ] Cancel halfway: no file appears in the folder. Repeat over an existing file: the old one is still there and plays.
- [ ] Close the tab, and then the app, while exporting: it asks first; "Keep exporting" goes on.
- [ ] The message at the end says whether the graphics card or the processor made it. Turn the graphics card off in the advanced options and compare.
- [ ] A long project (10 min or more) on the laptop: progress moves, the time left makes sense and the app still responds.
- [ ] Linux: the same, and the message says "graphics card" (VAAPI) on the V330.

## Images and illustrations, made clear (D-046)

- [ ] Open a photo: the bar under it says where to start. Crop with the button: the frame's edges can be dragged, and Enter crops.
- [ ] "Light and color" → Brightness: the photo changes while the slider moves; Cancel leaves it as it was.
- [ ] Drop a second photo on the canvas: it comes in as a layer that can be moved. Drop another on the tabs: it opens apart.
- [ ] Copy in Pixelsaurr and paste in another program, and the other way round.
- [ ] Lock a layer and paint: the message says why nothing happens.
- [ ] Illustration: draw two shapes, select both and align them; copy, paste, group. Double-click a text to change it.
- [ ] Save: the message explains the difference with exporting. Close, open again: everything is there.
- [ ] Export both: the dialogs say what each format is for.
- [ ] With 100 or more objects, drag one and move around with the middle button: it is smooth and sharp.

## Window, sliders and layers outside the canvas (D-047 to D-049)

- [ ] Resize and move the window, change the width of the panels, close and open: everything is the same. Again maximized: it opens maximized, and restoring it gives back the previous size.
- [ ] With two monitors: close it on the second one, unplug it and open: the whole window is on the first. The same after changing the scale in Windows.
- [ ] Drag the volume of a row to 100 %: it stops there. Double-click the bar, use the arrow keys, click the number and type 85.
- [ ] Undo after two drags of the same bar: one step for each.
- [ ] Move a photo partly out of the canvas, save, close, open and move it back: it is whole.

## The image editor by goals (D-051 to D-056)

Use photos of your own. All of it was tested with generated images, and seen only in headless captures.

- [ ] Open a photo of 12 MP or more and press "Improve the photo": it looks better and still natural. Hold "Hold to see the before" and let go.
- [ ] "Remove the background" with something in front of a plain wall or sky: click what is missing, Alt+click what has to stay, "Remove what is marked". Bring back a piece with "Hide without erasing". Export as PNG and open it in another program: the background is transparent.
- [ ] While the background is marked: move the tolerance, "Soft edge", "Trim the edge" and "Only the connected area". The red area follows at once, and what was added or taken away by clicking stays. Try it with a photo of 24 MP: the bar does not stick.
- [ ] Ctrl+Z after removing: the mark comes back and can still be adjusted. Ctrl+Z again: there is no mark, with a single step.
- [ ] "Remove a spot" on skin, a wall and the sky: it cannot be noticed. On something large it may repeat what is near.
- [ ] "Copy a part": click on what to copy, then paint in another place.
- [ ] Straighten a photo with a horizon by drawing over it; Enter applies.
- [ ] Write a text over a photo and give it a shadow and an outline. Save, close, open: they can still be changed.
- [ ] Hold "Before" after several changes: it shows the photo as it was opened. In a new, empty image the button is disabled and its tooltip says why.
- [ ] Make the window small: the tools go in two columns and the list of goals folds.
- [ ] Ctrl+Z goes back one step for each action.

## The subject of a photo (D-058)

Tested with a made-up picture and seen in headless captures with a photo of curly hair. Use your own photos.

- [ ] "Remove the background" with a person with loose hair, an animal and a group: a bar moves while it looks, the window answers, and what goes is tinted red. Then "Remove what is marked".
- [ ] Cancel half way: nothing changes, and the memory goes down in a few seconds (Task Manager).
- [ ] Correct the mark with clicks, and with the brush: paint adds, Alt + paint takes away. Change "Find it" to "By its color" and back: what was corrected stays.
- [ ] "Background and subject": blur the background, black and white, brighten only the subject, and move the subject to a new layer. Each is one Ctrl+Z, and the second one does not wait again.
- [ ] From the mark, "Instead of removing it…" uses the mark as it was corrected.
- [ ] With less than 2 GB free: it marks by color and says why.
- [ ] Without internet everything works the same.
- [ ] On the reference laptop: how long it takes and whether the window stays smooth.

## Working layer by layer (D-059 to D-062)

Tested by code and seen in headless captures. Use a locked photo with a drawing and a picture over it.

- [ ] Click on the drawing: the panel shows its name and thumbnail. Crop it by dragging a corner, "Crop": the photo is as it was. "Bring it all back" in "Hide without erasing": the drawing is whole.
- [ ] Rotate, flip, resize, straighten and improve with "This layer": only the drawing changes. Choose the photo and try again: nothing changes and a message says it is locked.
- [ ] With "Whole image", crop: a window says the photo is locked. Cancel leaves everything the same.
- [ ] Add a picture and change tools several times: the chosen layer stays the same.
- [ ] With Move (V): drag a layer, its corners, its sides and the round handle. Try Shift, Alt and Ctrl. The pink lines appear at the middle, the edges and other layers.
- [ ] Make a picture tiny, let go, save, close, open and make it large again: it is as sharp as at the start.
- [ ] Choose several layers with Ctrl and Shift, Ctrl+G. Move, turn, hide, lock and duplicate the folder; change its opacity and blend. Rename it, fold it, drag layers in and out, and put a folder in another.
- [ ] Open a PSD made with Photoshop that has folders: they are there, with their names.
- [ ] Drag the opacity slowly and fast, over a large photo: the whole layer changes at once, without blocks.
- [ ] Open projects saved before this: they look the same.
- [ ] On the reference laptop, 20 layers of 24 MP: how smooth it is to drag and how much memory it takes.

## New name (D-050)

- [ ] First start of Pixelsaurr with data of Lienzo: same language, theme, window and recent files. `%LOCALAPPDATA%\Pixelsaurr\recordings` has the recordings, and the `Lienzo` folders are still there.
- [ ] Open a `.lienzo`, change it and save: the same file changes and no other appears. "Save as" suggests `.pixelsaurr` and leaves the old one as it was.
- [ ] The dinosaur in the taskbar, the title bar and the file explorer.
- [ ] After renaming the folder of the repository: `.\build.ps1 test` passes.

## The release (D-063 and D-064)

GitHub Actions installs, updates and removes each package. What is left is what only a person sees.

- [ ] Windows: open the setup.exe downloaded from the draft. The blue window appears, "More info" and "Run anyway" work, it does not ask for an administrator, and it is in the language of Windows.
- [ ] Pixelsaurr is in the Start menu with its icon. A `.pixelsaurr` and a `.lienzo` open with a double click.
- [ ] With Pixelsaurr open, open the installer again: it asks to close it.
- [ ] Uninstall it from Settings: projects, recordings and settings are still there. Install it again: it remembers the language and the recent files.
- [ ] Linux Mint: follow the README as if it were the first time. The menu entry, its icon, and a double click on a project.
- [ ] Linux Mint: `~/.local/opt/pixelsaurr/uninstall.sh` leaves projects, recordings and settings.

## Phase 7 — Packages (D-044)

Windows:

- [ ] Copy `dist\Pixelsaurr-0.1.0-win-x64.zip` to a computer without .NET, ffmpeg or Visual Studio, extract it and open `pixelsaurr.exe`.
- [ ] There: play a video **with sound**, record a voice take and export an MP4.
- [ ] `.\pixelsaurr.exe --check | Out-Host` ends with "Everything works."

Linux Mint:

- [ ] Extract `Pixelsaurr-0.1.0-linux-x64.tar.gz` and run `./install.sh`: the check ends with "Everything works." and Pixelsaurr is in the menu with its icon.
- [ ] Open a photo with right click → Open with → Pixelsaurr.
- [ ] Export a video with the system `ffmpeg`, and again after writing the path of the bundled one (`~/.local/opt/pixelsaurr/ffmpeg/ffmpeg`) in Settings.
- [ ] `./install.sh --uninstall` removes it and leaves projects and settings.
- [ ] `./build.sh package` makes the same package there.

## Video titles (D-066)

Windows and Linux Mint:

- [ ] New video project, "Add title" first, then add a video from the library: the title is on "Video 2" and the video starts at 0, under it.
- [ ] Type two lines with accents and "ñ". S and Delete inside the text box edit the text, not the timeline.
- [ ] Change font, size, colors (also a half transparent shadow), shadow, outline and position: the viewer follows at once. Each change is one step of undo, and dragging a slider is one step.
- [ ] Fade in and out of 1 s: play it, with preview quality 1, 1/2 and 1/4. It stays smooth on the laptop.
- [ ] Move, trim both ends, cut with S, delete, undo. A transition button with a title selected only says there is no room.
- [ ] Export MP4 1080p and 720p, and WebM: place, size and fades are those of the viewer.
- [ ] Project of 1920 × 1080 exported at a custom square size: the title stays inside the picture, not on the black bars.
- [ ] Save, close and open: the title is the same. A project saved before this opens as it was.
- [ ] Open a project with a title made on the other system: it shows with a similar font.
- [ ] The properties panel in a small window: it scrolls down to the fades. Both languages.

## Silences, summary, music, speed, color, markers, subtitles (D-067 to D-069)

Windows and Linux Mint. Use a real recording of your voice with pauses, and a song.

- [ ] "Cut silences": red areas over the pauses; move sensitivity and minimum length and they follow. Nothing of a word is inside them. "Cut", then Ctrl+Z.
- [ ] With the song on another row, the pauses are the same as without it.
- [ ] "Summary": a new tab, a file "… - summary" next to yours. Play the joins: no click and no jump of sound. Titles show at the right words. Yours is unchanged. Press it again: "summary 2".
- [ ] "Music under voice": the song goes down when you speak and comes back, without pumping between words. Export and compare.
- [ ] Speed 0.5, 1.5 and 2 on a clip with voice: same pitch, no metallic sound, picture in step. The clips after it move along. Play on the laptop.
- [ ] Brightness, contrast, saturation and warmth: viewer and exported file look the same. "As filmed" resets.
- [ ] M puts a marker; "," and "." jump; rename two in a row from the list without clicking elsewhere; save and open.
- [ ] "Freeze frame": 2 s still, the rest moves, music keeps playing. Stretch the still.
- [ ] "Subtitles", Spanish, "Fast": it states the size, downloads with a progress bar, writes. Check words and times. Time it on the laptop. Try "Better", and an English recording. Cancel in the middle once. Without internet, the second time works.
- [ ] Correct two lines one after the other; change the look of one and "Use this look for all subtitles"; export and compare.
- [ ] A project saved with 0.2.0 opens as it was.
- [ ] At the size of the laptop screen, the video toolbar (two rows) and the timeline are comfortable.
- [ ] Windows, on a computer without Visual Studio: `.\pixelsaurr.exe --check | Out-Host` says "ok Subtitles".

## Brushes (D-070)

- [ ] Each of the eleven looks like its sample and is different from the others. Sizes 4, 40 and 400 px have no lag on the laptop (charcoal, watercolor, oil and smudge are the heaviest).
- [ ] Smudge over two colors; undo. With a selection, nothing changes outside it.
- [ ] Shift+click draws a straight line. The eraser is as before.
- [ ] With a tablet pen, if there is one: pressing harder changes the stroke (Windows and Mint).

## Video layout, tabs and summary (D-071)

Seen only in renders without a window, at 1366×697 and 1920×1009 (a maximized window on those screens), both themes and
languages: `dotnet run -c Release --project tools/Pixelsaurr.Shots -- <folder> dark-es editor`.

- [ ] Between the picture and the timeline there are only the playback controls and the next step. The picture is bigger
      than before.
- [ ] Every tool is in the left column and does what it did. On the small screen the column scrolls and Export stays.
- [ ] "Microphone" and "Cut silences" open their settings under the button, and the column shows them.
- [ ] Drag a transition from the column onto a cut.
- [ ] Drag the splitter above the timeline both ways, and the one beside the column. Close and open: they stay.
- [ ] Make the window as small as it goes: nothing is cut off at the right.
- [ ] The open tab is obvious, in the dark and the light theme.
- [ ] Open a file: a short notice says it opened in a new tab; a click closes it.
- [ ] "Summary" on a saved project: no question; "… - summary" (or "… - resumen") appears beside it and the notice says
      name and folder. Again: "summary 2". The original is unchanged.
- [ ] "Summary" on a project never saved: no question; the file is in the folder of the video.
- [ ] Record a take in a project never saved, make a summary, then save the original: both still play the take.
