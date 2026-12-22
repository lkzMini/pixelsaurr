# Image editor: what others have, what we have, what is worth it

Compared on 2026-12-22 with the public manuals of **GIMP** (3.0, and 2.10 where the 3.0 page does not exist), **Krita** (5.3) and **Photopea**. They were used only to know which functions exist: no code, icon or text was taken from them. The measure is one person who never edited a photo, not a professional.

- **G / K / P:** the function was seen in the manual of GIMP, Krita or Photopea. A blank means that it was not found in the pages read, not that the program lacks it.
- **Have it:** `Yes`, `This round` (being added now, in the order asked) or `No`.
- **Worth it:** for the person above. `Later` is a good idea for another round.

## Choosing what to change

| Function | In plain words | G | K | P | Have it | Worth it |
|---|---|:-:|:-:|:-:|---|---|
| Rectangle, ellipse and lasso selection | Mark an area so that only it changes | ● | ● | ● | Yes | Yes |
| Magic wand | One click marks everything of a similar colour | ● | ● | ● | This round | Yes: first step to remove a background |
| Same colour in the whole picture | Mark that colour also where it does not touch | ● | ● | ● | This round (a box of the wand) | Yes |
| Add, subtract, intersect | Correct what was marked without starting again | ● | ● | ● | This round as buttons (it was only on Shift and Alt) | Yes |
| Soft edges (feather) | The change fades out instead of ending in a cut | ● | | ● | This round | Yes |
| Bigger or smaller selection | Move the edge a few pixels, to lose a halo | ● | | | This round (inside "Remove the background") | Yes, only there |
| Invert, all, none | Mark the opposite, all or nothing | ● | ● | ● | Yes | Yes |
| Selection brush | Paint over what you want to mark | | | ● | No | Later: easier than the lasso |
| Magnetic lasso | The outline sticks to the edges | ● | ● | ● | No | Later |
| Foreground extraction, refine hair edges | Cut out hair or fur | ● | | ● | No | Not by hand: an AI model does it better (below) |
| Selection by channel, saved selections | Reuse a selection | ● | ● | | No | No: expert work |

## Repairing

| Function | In plain words | G | K | P | Have it | Worth it |
|---|---|:-:|:-:|:-:|---|---|
| Spot removal | Paint over a pimple, a wire or a speck and it goes | | ● | ● | This round | Yes: the most asked retouch |
| Clone | Copy one part of the photo over another | ● | ● | ● | This round | Yes |
| Heal from a chosen place | Clone that matches light and colour | ● | ● | ● | This round (it is how spot removal works, choosing the place by itself) | Yes, without another tool |
| Red eyes | Take the red out of flash photos | ● | | | No | Later: phones avoid it now |
| Lighten or darken with a brush | Light up a face | ● | ● | ● | No | Later: shadows and lights covers most cases |
| Smudge, local blur and sharpen | Rub the paint with a finger | ● | | ● | No | No |
| Perspective clone, patch | Clone on a tilted surface; move a patch | ● | | ● | No | No |

## Hiding without erasing

| Function | In plain words | G | K | P | Have it | Worth it |
|---|---|:-:|:-:|:-:|---|---|
| Layer mask | Hide parts of a layer and bring them back at any time | ● | ● | ● | This round, called "Hide without erasing" | Yes |
| Paint on the mask | Hide or bring back with a brush | ● | ● | ● | This round, as the choice "Hide / Bring back" and not as black and white | Yes |
| Turn a mask off, delete it, apply it | See the whole layer, or make it final | ● | | ● | This round | Yes |
| Vector masks, clipping masks, masks for filters | Masks made of shapes or of other layers | | ● | ● | No | No: one kind of mask is enough |

## Light and colour

| Function | In plain words | G | K | P | Have it | Worth it |
|---|---|:-:|:-:|:-:|---|---|
| Automatic improvement | One click corrects light and colour | ● | ● | | This round | Yes: the first thing to try |
| Colour temperature | Warmer (orange) or colder (blue) | ● | | | This round | Yes |
| Shadows and lights | See what is in the dark or in a burnt sky | ● | | | This round | Yes |
| Brightness, contrast, exposure, hue, saturation | The usual sliders | ● | ● | ● | Yes | Yes |
| Levels | Choose which tone is black and which is white | ● | ● | ● | Yes | Kept under "More adjustments" |
| Black and white, invert | One click | ● | ● | ● | Yes | Yes |
| Blur and sharpen | Soften or bring out detail | ● | ● | | Yes | Yes |
| Noise reduction | Clean the grain of night photos | ● | ● | | No | Later |
| Curves, colour balance, channel mixer | Finer versions of the above | ● | ● | ● | No | No: hard to use well |
| Adjustment layers | Adjustments that can be changed later | | ● | ● | No | Later: useful, but each one costs speed on the laptop |
| Ready-made looks | A style with one click | | | | No | Later |

## Shape of the photo

| Function | In plain words | G | K | P | Have it | Worth it |
|---|---|:-:|:-:|:-:|---|---|
| Crop with proportions, resize, canvas size, turn, flip | The usual | ● | ● | ● | Yes | Yes |
| Straighten | Level the horizon, without empty corners | ● | | | This round | Yes |
| Turn and scale a layer by hand | Handles around a pasted picture | ● | ● | ● | Only its size, in a window | Later: the first one of the next round |
| Perspective | Straighten a leaning building or a document | ● | ● | ● | No | Later |
| Liquify, warp, cage | Deform with the finger | ● | ● | ● | No | No |

## Painting, text and decoration

| Function | In plain words | G | K | P | Have it | Worth it |
|---|---|:-:|:-:|:-:|---|---|
| Brush, eraser, bucket, eyedropper, shapes | The usual | ● | ● | ● | Yes | Yes |
| Text | Write on the photo | ● | ● | ● | Yes; it cannot be edited afterwards | Editing it later: next round |
| Shadow of a layer | Text that reads well over any photo | ● | | ● | This round | Yes |
| Outline of a layer | A border around letters or a cut-out | ● | | ● | This round | Yes |
| Vignette | Darken the corners so the eye goes to the centre | ● | | | This round | Yes |
| Gradients, patterns | Fill with two colours | ● | ● | ● | Only in illustrations | Later |
| Glow, bevel, other styles | More decoration | ● | | ● | No | No |
| Artistic filters | Oil paint, halftone, lens flares | ● | ● | | No | No |

## Working

| Function | In plain words | G | K | P | Have it | Worth it |
|---|---|:-:|:-:|:-:|---|---|
| Undo | Go back | ● | ● | ● | Yes | Yes |
| Before and after | Compare with how it was | | | | This round | Yes: it is how one learns |
| Actions by goal | "Remove a spot", not "healing brush" | | | | This round | Yes |
| History list | Go back to any step | ● | | | No | Later |
| Macros, scripts, batch | Repeat on many photos | ● | | ● | No | No |
| Channels, colour spaces, 16 bits | Printing and professional work | ● | ● | ● | No | No |

## Removing the background with a local AI model (not added)

The simple version works by colour: it is good with plain backgrounds (a wall, the sky, a product on a table) and bad with hair, or with a background that looks like the person. A model that runs on the computer, without internet, would solve those cases. Sizes and licences read on 2026-12-22 from the pages of each project.

| Model | Size | Licence | Result |
|---|---|---|---|
| U²-Net small (`u2netp`) | 4.6 MB | Apache 2.0 | Quick, rough edges |
| `silueta` (reduced U²-Net) | 44 MB | derived from U²-Net (Apache 2.0); its own not confirmed | Medium |
| IS-Net (general use) | 179 MB | Apache 2.0 in the original project; one conversion found is AGPL | Good |
| **BiRefNet lite** | **114 MB** (224 MB at full precision) | **MIT** | Very good, also with hair |
| RMBG 2.0 | 234–1024 MB | Not for commercial use without a contract | Very good; **ruled out by its licence** |

All of them also need **ONNX Runtime** (Microsoft, MIT). Its NuGet package is 184 MB because it holds every system; each package of the app would carry only its own part.

Recommended, if it is wanted: BiRefNet lite, downloaded the first time it is used, so the app does not grow for those who never use it. In favour: one click, hair, any background, private and without internet. Against: the download, about 1 GB of memory while it works and several seconds per photo on the reference laptop (**both are estimates: nothing was run**), and one more dependency to keep up to date.

## Pages read

- GIMP: `docs.gimp.org/3.0/en/` (selection, paint, transform and other tools, fuzzy select, rotate) and `docs.gimp.org/2.10/en/` (index, foreground select, heal, clone, measure, shadows-highlights, color temperature, white balance, vignette, drop shadow). The items of the Colors, Select and Filters menus that are not in this list were seen only as names in the index.
- Krita: `docs.krita.org/en/` (tools, selections, filters and their groups, layers and masks, layer styles, smart patch, crop, transform, clone engine).
- Photopea: `www.photopea.com/learn/` (selections, advanced selecting, refine edge, masks, brush tools, adjustments and filters, layer styles, other layers, free transform, text).
