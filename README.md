# Pixelsaurr

A light desktop program to edit **images**, draw **illustrations** and put simple **videos** together. It is native, opens fast, works without an internet connection and explains itself: every button says what it does, and the program tells you what to do next.

For Windows and Linux, in English and Spanish.

![Editing a photo, with a title over it](docs/images/image.png)

| Illustration | Video |
|---|---|
| ![Drawing an illustration](docs/images/illustration.png) | ![Editing a video](docs/images/video.png) |

**[Download](#download)** · [Install](#install-update-and-remove) · [First steps](#first-steps) · [Formats](#formats) · [Build it yourself](#build-it-yourself) · [What changed](CHANGELOG.md)

## What it does

- **Images:** open photos, improve them with one slider, remove the background in one click (or blur it, or take its color away) with a model that runs on your computer, remove spots, crop, straighten, resize, change light and color, paint with eleven brushes, write with shadow and outline, and hide parts without erasing them. Work layer by layer or on the whole image, with folders, and move, scale and turn each layer with the mouse.
- **Illustrations:** shapes, Bézier pen, pencil, text, gradients, groups, alignment and combining shapes.
- **Videos:** cut, move and join clips, transitions, several video and audio tracks, volume and fades, waveforms, **voice-over recorded while the video plays**, voice improvement, cutting the silences, summaries, music that lowers under the voice, speed and color of clips, markers, freeze frame, and subtitles written on your computer.

Work is saved in `.pixelsaurr` files, and a copy is kept every few moments in case the computer shuts down.

Pixelsaurr used to be called **Lienzo**. Projects saved as `.lienzo` open as always, and the first start brings over the settings, recent files and recordings.

## Download

Everything is in [**Releases**](https://github.com/lkzMini/pixelsaurr/releases).

| Your computer | File | What it is |
|---|---|---|
| **Windows** | `Pixelsaurr-0.3.0-win-x64-setup.exe` | The installer. **If in doubt, this one** |
| Windows, without installing | `Pixelsaurr-0.3.0-win-x64.zip` | A folder that works from anywhere, a USB drive too |
| **Linux Mint, Ubuntu** | `Pixelsaurr-0.3.0-linux-x64.tar.gz` | The program with its own installer |

### What your computer needs

- **Windows 11**, 64-bit (Intel or AMD). Windows 10 from version 1809 should work, but nobody has tried it.
- **Linux Mint 22, Ubuntu 24.04** or newer, 64-bit (Intel or AMD). Other distributions have not been tried. Subtitles use the system library `libgomp1`, which these desktops normally have; if they do not work, install it with `sudo apt install libgomp1`.
- **About 500 MB of disk**, and room for your projects.
- **8 GB of memory** to be comfortable. Removing the background of a photo in one click needs 2 GB free for a few seconds; with less, it is done by color. Many layers of a large photo take a lot: twenty of 24 megapixels, about 2 GB.
- Nothing else: no other program, no graphics card, no account and no internet connection.

There are no versions for Mac, for phones or for ARM computers.

## Install, update and remove

Your **projects, voice recordings and settings are never deleted**, neither when updating nor when removing the program.

### Windows

**Install**

1. Download `Pixelsaurr-0.3.0-win-x64-setup.exe` and open it (it is in your *Downloads* folder).
2. Windows will probably show a blue window that says **"Windows protected your PC"**. It appears because the program is not signed, which costs money every year; it does not mean that something is wrong. Press **More info** and then **Run anyway**. To be sure that the file is the right one, [check it](#check-a-download).
3. Choose whether Pixelsaurr projects open with a double click, and press **Next** and **Install**. It does not ask for an administrator password: it is installed only for you.
4. Pixelsaurr is now in the **Start menu**.

**Update:** close Pixelsaurr, download the new installer and open it. There is no need to remove the old version first.

**Remove:** *Settings → Apps → Installed apps*, look for Pixelsaurr, press the three dots and choose **Uninstall**.

**Without installing (the zip)**

1. Right-click `Pixelsaurr-0.3.0-win-x64.zip`, choose **Extract All…** and pick a folder.
2. Open the `Pixelsaurr` folder and then `pixelsaurr.exe`. Keep all the files of the folder together. The blue window of Windows may appear here too.

To update, extract the new zip in another folder and delete the old one. To remove it, delete the folder. If you saved a project inside it, move it out first.

### Linux

**Install**

1. Download `Pixelsaurr-0.3.0-linux-x64.tar.gz`.
2. In the file manager, right-click it and choose **Extract Here**. A folder with the same name appears.
3. Open that folder, right-click an empty place and choose **Open in Terminal**.
4. Type this and press Enter:

   ```bash
   ./install.sh
   ```

   No password is needed: it is installed only for you. It ends with a list of checks that should all say `ok`.
5. Pixelsaurr is now in the **applications menu**. The folder and the file you downloaded can be deleted.

**Update:** close Pixelsaurr and do the same with the new file.

**Remove:** open a terminal, type this and press Enter:

```bash
~/.local/opt/pixelsaurr/uninstall.sh
```

### Where your things are

| | Windows | Linux |
|---|---|---|
| Projects | Where you saved them | Where you saved them |
| Recordings of projects never saved | `%LOCALAPPDATA%\Pixelsaurr\recordings` | `~/.local/share/pixelsaurr/recordings` |
| Settings | `%APPDATA%\Pixelsaurr` | `~/.config/pixelsaurr` |
| Copies in case the computer shuts down | `%LOCALAPPDATA%\Pixelsaurr\state` | `~/.local/state/pixelsaurr` |

They stay after removing the program. To erase them too, delete those folders by hand.

### Check a download

Each release has a file `SHA256SUMS.txt` with a long number for each package. If the one of your file is the same, it arrived whole and nobody changed it. On Windows, in PowerShell:

```powershell
Get-FileHash "$HOME\Downloads\Pixelsaurr-0.3.0-win-x64-setup.exe"
```

On Linux:

```bash
sha256sum ~/Downloads/Pixelsaurr-0.3.0-linux-x64.tar.gz
```

### If something does not work

`pixelsaurr --check` uses every part of the program without opening a window and says what fails. On Windows, in PowerShell:

```powershell
& "$env:LOCALAPPDATA\Programs\Pixelsaurr\pixelsaurr.exe" --check | Out-Host
```

On Linux:

```bash
~/.local/opt/pixelsaurr/pixelsaurr --check
```

## First steps

The start screen has three buttons: image, illustration and video. You can also drop a file on the window.

![The start screen](docs/images/start.png)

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
4. If you want, use **Cut silences**, **Summary** or **Subtitles**, under *Automatic* on the left.
5. Press **Export** and choose what it is for.

Made a mistake? **Ctrl+Z** undoes it, as many times as needed. **F1** shows every shortcut. The language is in *Edit → Settings*.

**Save or export?** *Save* keeps a Pixelsaurr project, to go on editing it later. *Export* makes the finished file, to share or print. Videos and sounds are not copied into a project, so keep the original files.

## Formats

| | Opens | Exports |
|---|---|---|
| **Images** | JPG, PNG, WebP, GIF (first picture), BMP, TIFF, HEIC, AVIF, ICO, PSD (with its layers and folders), camera RAW (DNG, CR2, CR3, NEF, ARW, ORF, RW2, RAF), SVG | PNG, JPG, WebP, AVIF, TIFF, BMP, ICO |
| **Illustrations** | SVG | SVG, PDF, PNG |
| **Video** | MP4, M4V, MKV, WebM, MOV, AVI | MP4 (H.264), WebM (VP9) |
| **Sound** | MP3, WAV, FLAC, OGG, M4A, Opus, AAC | MP3, WAV |
| **Projects** | `.pixelsaurr`, and `.lienzo` from before the program changed its name | `.pixelsaurr` |

HEIC, camera RAW and PSD have not been tried with files from many cameras and programs: if one does not open, a message says why.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). [docs/SETUP.md](docs/SETUP.md) has the details for each system.

Windows (the package also needs Visual Studio or its Build Tools, for the Visual C++ runtime it includes):

```powershell
.\tools\fetch-ffmpeg.ps1    # once: downloads the FFmpeg that goes with the app
.\tools\fetch-model.ps1     # once: downloads the model that finds the subject of a photo
.\build.ps1 run             # opens the app
.\build.ps1 test            # needs an ffmpeg with libx264 in the PATH
.\build.ps1 package         # dist\Pixelsaurr-<version>-win-x64.zip
.\build.ps1 installer       # the setup.exe, from that package; needs Inno Setup 6
```

Linux:

```bash
tools/fetch-ffmpeg.sh
tools/fetch-model.sh
./build.sh run
./build.sh test
./build.sh package          # dist/Pixelsaurr-<version>-linux-x64.tar.gz
```

GitHub builds and tests every change on both systems. A tag `v*` also makes the three packages, tries them and leaves a draft release ([.github/workflows/ci.yml](.github/workflows/ci.yml)).

It is written in C# with [Avalonia](https://avaloniaui.net), SkiaSharp, Magick.NET, FFmpeg, ONNX Runtime with BiRefNet lite, and OpenAL Soft. [docs/DECISIONS.md](docs/DECISIONS.md) explains why things are the way they are, and [docs/PROGRESS.md](docs/PROGRESS.md) what is done and what is pending.

## License

Pixelsaurr is licensed under the [MIT License](LICENSE).

Third-party components retain their own licenses, listed in [packaging/licenses/THIRD-PARTY.md](packaging/licenses/THIRD-PARTY.md) and included in every package. FFmpeg is an LGPL build, shipped as separate files that can be replaced.
