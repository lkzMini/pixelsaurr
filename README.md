# Pixelsaurr

A light desktop program to edit **images**, draw **illustrations** and put simple **videos** together. It is native, opens fast, works without an internet connection and explains itself: every button says what it does, and a bar at the bottom says what to do next.

Windows 11 and Linux Mint 22 / Ubuntu 24.04. In English and Spanish.

![Editing a photo](docs/images/image.png)

| Illustration | Video |
|---|---|
| ![Drawing an illustration](docs/images/illustration.png) | ![Editing a video](docs/images/video.png) |

## What it does

- **Images:** open photos (JPG, PNG, WebP, HEIC, TIFF, PSD, camera RAW…), improve them with one slider, remove the background in one click (or blur it, or take its color away) with a model that runs on your computer, remove spots, crop, straighten, resize, change light and color, paint, write with shadow and outline, and hide parts without erasing them. Export to PNG, JPG, WebP, AVIF, TIFF, BMP or ICO.
- **Illustrations:** shapes, Bézier pen, pencil, text, gradients, groups, alignment and combining shapes. Opens SVG. Exports SVG, PDF and PNG.
- **Videos:** cut, move and join clips, transitions, several video and audio tracks, volume and fades, waveforms, **voice-over recorded while the video plays**, and voice improvement. Exports MP4, WebM, MP3 or WAV.

Work is saved in `.pixelsaurr` files, and a copy is kept every few moments in case the computer shuts down.

Pixelsaurr used to be called **Lienzo**. Projects saved as `.lienzo` open as always, and the first start brings over the settings, recent files and recordings.

## Install

Nothing else has to be installed: the packages bring everything, `ffmpeg` included. There are no published downloads yet; [make a package](#build-it-yourself) first.

### Windows

1. Extract `Pixelsaurr-<version>-win-x64.zip` wherever you like.
2. Open `pixelsaurr.exe` in the `Pixelsaurr` folder. Keep the files of the folder together.

The program is not signed, so the first time Windows may say that it protected your PC: choose **More info** and then **Run anyway**. To remove Pixelsaurr, delete the folder.

### Linux

```bash
tar -xf Pixelsaurr-<version>-linux-x64.tar.gz
cd Pixelsaurr-<version>-linux-x64
./install.sh
```

It is installed for your user, without administrator rights, and appears in the applications menu. `./install.sh --uninstall` removes it. The Linux package has not been tried on a real computer yet.

### If something does not work

`pixelsaurr --check` uses every part of the program without opening a window and says what fails. On Windows, in PowerShell:

```powershell
.\pixelsaurr.exe --check | Out-Host
```

## First steps

The start screen has three buttons: image, illustration and video. You can also drop a file on the window.

**Improve a photo**

1. Open it, or drop it on the start screen.
2. On the right, under *What do you want to do?*, press **Improve the photo** and move the slider.
3. Press **Crop**, drag the edges of the frame inwards and press Enter.
4. Hold **Before** to see how it was.
5. Press **Export**. PNG or JPG are the usual choice.

**Make a poster**

1. Press *New illustration* and choose a size.
2. Pick a shape on the left and drag on the page. Its colors are on the right.
3. **Add picture** puts a photo in; the text tool (T) writes.
4. **Export** as PNG to share it, or as PDF to print it.

**Put a video together**

1. Drop your videos on the start screen.
2. Move the playhead and press **S** to cut; select what is left over and press Delete.
3. Press the record button to tell the story with your voice while the video plays.
4. Press **Export** and choose what it is for.

Made a mistake? **Ctrl+Z** undoes it, as many times as needed. **F1** shows every shortcut. The language is in *Edit → Settings*.

**Save or export?** *Save* keeps a Pixelsaurr project, to go on editing it later. *Export* makes the finished file, to share or print. Videos and sounds are not copied into a project, so keep the original files.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). [docs/SETUP.md](docs/SETUP.md) has the details for each system.

Windows (the package also needs Visual Studio or its Build Tools, for the Visual C++ runtime it includes):

```powershell
.\tools\fetch-ffmpeg.ps1    # once: downloads the FFmpeg that goes with the app
.\tools\fetch-model.ps1     # once: downloads the model that finds the subject of a photo
.\build.ps1 run             # opens the app
.\build.ps1 test            # needs an ffmpeg with libx264 in the PATH
.\build.ps1 package         # dist\Pixelsaurr-<version>-win-x64.zip
```

Linux:

```bash
tools/fetch-ffmpeg.sh
tools/fetch-model.sh
./build.sh run
./build.sh test
./build.sh package          # dist/Pixelsaurr-<version>-linux-x64.tar.gz
```

It is written in C# with [Avalonia](https://avaloniaui.net), SkiaSharp, Magick.NET, FFmpeg, ONNX Runtime with BiRefNet lite, and OpenAL Soft. [docs/DECISIONS.md](docs/DECISIONS.md) explains why things are the way they are, and [docs/PROGRESS.md](docs/PROGRESS.md) what is done and what is pending.

## Licenses

The programs and libraries inside Pixelsaurr keep their own licenses, listed in [packaging/licenses/THIRD-PARTY.md](packaging/licenses/THIRD-PARTY.md) and included in every package. FFmpeg is an LGPL build, shipped as separate files that can be replaced. Pixelsaurr itself does not have a license yet.
