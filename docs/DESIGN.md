# Visual design

Rules for every screen. References: DaVinci Resolve, CapCut and Kdenlive — dense, quiet chrome around the work, one accent colour, icons for tools.

## Where things go

| Zone | Content | Surface |
|---|---|---|
| Top bar | Menu and document tabs | `Chrome` |
| Options bar | Settings of the current tool, grouped, under the tabs | `Panel` |
| Tool rail | One column of 34 px icon buttons at the left (image, illustration); two when the window is too low for the image tools (class `low`) | `Panel` |
| Work area | Canvas or viewer. Never holds permanent controls | `Workspace` |
| Properties | Right panel: inspector on top, layers/objects under it. In images, what is being edited (name, thumbnail and "This layer / Whole image") goes first, then what the person wants to achieve. With several layers the goals scroll, so that the list of layers keeps its room | `Panel` |
| Media library | Left panel (video) | `Panel` |
| Timeline | At the bottom, without a toolbar; in video, right of the left column | `Panel` |
| Status bar | Zoom buttons, size, cursor, history | `Chrome` |

Panels are separated by a 4 px splitter that can be dragged; splitters never take keyboard focus. Sizes are not saved between sessions. Every editor must stay usable at the smallest window (800 × 500): toolbars wrap, panels scroll.

## Colour

Brushes live in `src/Pixelsaurr.App/Styles/Theme.axaml`, one set per theme. Views and custom controls use these keys and no literal colours (content colours, such as clips or the checkerboard, are the exception).

| Key | Dark | Light | Use |
|---|---|---|---|
| `Lz.Chrome` | #18191C | #E3E4E9 | Window frame: menu, tabs, status |
| `Lz.Panel` | #222327 | #F6F7F9 | Panels, toolbars, dialogs |
| `Lz.Raised` | #2D2E34 | #FFFFFF | Cards, inputs, track headers |
| `Lz.Hover` | #383A42 | #E8EAF0 | Hover |
| `Lz.Workspace` | #111215 | #CDD0D7 | Around the canvas and the viewer |
| `Lz.Border` | #34363D | #CDD0D7 | 1 px separators |
| `Lz.Text` | #E6E7EB | #1C1D22 | Text and icons |
| `Lz.TextMuted` | #9A9DA8 | #5B5F6B | Secondary text |
| `Lz.Accent` | #3D8BFD | #1668DC | Primary action, selection, active tool |
| `Lz.Danger` | #F0564A | #C93428 | Record, playhead |

The Fluent palette is set to the same values (`App.axaml`), so stock controls match.

## Type

Inter. Sizes: 28 (product name), 15 (dialog and start headings), 13 (controls and text), 12 (panel titles, toolbar labels), 11 (metadata, status). Panel titles are SemiBold; section headings are SemiBold and muted. Timecodes and shortcuts are monospaced.

## Space and shape

Steps of 4: 4 inside a group, 8 between controls, 12 inside panels, 16–24 between blocks. Corner radius 4 for controls, 8 for cards. Controls use Fluent's compact density.

## Icons

Own line icons on a 24 × 24 grid, stroke 1.7, drawn by `Controls/Icon.cs` in the current text colour. No icon font, no emoji, no extra package. Every icon-only button has a tooltip with its name (and shortcut where it has one).

## Grouping

Controls sit in groups by function. In the video editor they are in the left column, under the library, each group with a short title (D-071); in the illustration bar they are divided by a 1 px separator: snapping · arrange · align · contextual.

**Simplifying must not add clicks to frequent actions.** A frequent action (delete and close the gap, silence, listen alone or record on a row) keeps its own visible button; if the buttons do not fit, the panel gets wider, also at the smallest window. Only occasional actions go under a right-click menu or a row's "⋯" menu. The video editor has no "More" menu. In a narrow window a toolbar button may drop its name (`TextBlock.optional`), never itself.

Names are the ones a person who never edited would use ("delete and close the gap", "separate the sound"), and an effect is shown with one sentence saying what it does.

## States

- **Hover:** `Lz.Hover` background.
- **Active / checked:** accent background, white icon.
- **Focus:** Fluent's keyboard focus ring is kept.
- **Disabled:** 35 % opacity, no background change.
- **Empty:** a muted icon or line of text that says what to do (start page without recent files, empty media library, inspector without a selected clip).

## What this pass does not change

Behaviour, commands and keyboard shortcuts.

## Explaining the app

The person using Pixelsaurr may never have edited a picture or a video.

- Every control has a tooltip in plain language: what it does and its shortcut. Set it with `c:Hint.Tip`, never `ToolTip.Tip`; `HintTests` fails if one is missing.
- A control that can be disabled also has `c:Hint.Why`: why it is disabled and how to enable it.
- Each editor has a hint bar (`Border.hintbar`) with the next step for the current tool or selection (`NextStep` of the view model).
- In images and illustrations the hint bar (`CanvasHint`) also says what the last action did, or why it could not be done (`StatusMessage`), in semibold and in place of the hint until the next change. Never both: the canvas would change size under the pointer.
- The first row of each editor has the frequent actions, with **Export** in the accent colour at the right end. Images and illustrations share `CanvasActions` (add, undo, redo, cut, copy, paste) and `CanvasZoom`. Names in `TextBlock.optional` go away when the view has the class `narrow`; buttons never do.
- Sliders are always `ValueSlider` with its `Normal` value and `Unit`, and their number is a `ValueText` (or a number box in dialogs). The tooltip adds by itself how to use them (D-048).
- A choice of format says in one line what it is for (`ExportHelp_*`), and a button that opens another window says what comes next ("Choose where to save…").
- **Name things by what they achieve**, not by the tool: "Remove a spot", "Hide without erasing". The buttons of `Button.goal` start the tool or window that does it (D-056).
- A change that can be compared has a `HoldButton`: the before is seen while it is held.
- Prefer hiding to erasing, and say how to bring it back.
- Empty areas say what belongs there and how to put it there.
- Nothing pops up to teach: no dialog interrupts the work.

## Menus, popups and dialogs

- Menus, drop-down lists, flyouts and tooltips share one surface (`Lz.Raised` with a border); a menu entry that has a toolbar button carries the same icon.
- A dialog starts with one `TextBlock.intro` line saying what it does and ends with a `StackPanel.footer`: main action first, in accent.
- Settings are cards by topic, label on the left and control on the right.
- A choice for someone who never made it (exporting) is a set of cards that say what each one is for, with one marked; the technical settings go under "Advanced options", closed.
- Long work that does not block (exporting) shows a bar in its panel with progress, time left and Cancel, and says there how it ended.
- Choices that are rarely changed (recording options) go in a flyout, so a toolbar never needs more width than the window has.
- Every screen, menu and popup is captured by `tools/Pixelsaurr.Shots`; add the new ones there.
