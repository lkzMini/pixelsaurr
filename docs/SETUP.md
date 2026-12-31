# Environment setup — Pixelsaurr

> Claude Code fills in this file in phase 0, after checking what is installed. Code **does not use `sudo`**: commands that need administrator rights are run by Mini by hand.

## Linux Mint 22 (Ubuntu 24.04 base)

### Detected state

Checked on 2026-12-19 on the development machine, which is the reference hardware itself (Lenovo V330-15IKB, Core i5-8250U, UHD 620, 12 GB), with **Linux Mint 22.3 "Zena"**, kernel 7.0.0-44, X11 session (Cinnamon).

| Component | Check command | Result |
|-----------|---------------|--------|
| .NET 10 SDK | `dotnet --list-sdks` | ✅ SDK **10.0.116** (Ubuntu package, in `/usr/lib/dotnet`); runtime Microsoft.NETCore.App 10.0.16 |
| FFmpeg (CLI) | `ffmpeg -version` | ✅ **6.1.1-3ubuntu5** at `/usr/bin/ffmpeg`. **GPL** build (`--enable-gpl`, libx264, libx265). Encoders present: libx264, h264_vaapi, hevc_vaapi, vp9_vaapi, libvpx-vp9, aac, libopus, libmp3lame, pcm_s16le |
| libav* libraries | `ls /usr/lib/x86_64-linux-gnu/ \| grep -E 'libav(codec\|format\|util\|filter\|device)\|libsw(scale\|resample)'` | ✅ libavcodec.so.**60**.31.102, libavformat.so.60.16.100, libavutil.so.**58**.29.100, libavfilter.so.9.12.100, libavdevice.so.60.3.100, libswscale.so.7.5.100, libswresample.so.4.12.100 |
| OpenAL Soft | `ls /usr/lib/x86_64-linux-gnu/ \| grep libopenal` | ✅ libopenal.so.1.**23.1**. Audio: PulseAudio on **PipeWire 1.0.5**, 48 kHz float, with analog default output and input (microphone) |
| VAAPI (Intel) | `vainfo` | ✅ VA-API 1.20, driver **iHD 24.1.0**. Decodes MPEG2, H.264, HEVC/HEVC10, VP8, VP9, JPEG. With the free driver (`intel-media-va-driver`) it encodes only H.264 in LP mode and JPEG. Mini later installed `intel-media-va-driver-non-free` (checked on 2026-12-19): it now also encodes full H.264 (`EncSlice`), HEVC/HEVC10, MPEG2 and VP8 |
| Fonts | `fc-list \| wc -l` | ✅ 2708 (DejaVu, Liberation, Noto, Carlito, Caladea, Nimbus, etc.) |
| X11 libraries used by Avalonia | `ls /usr/lib/x86_64-linux-gnu/ \| grep -E '^lib(X11\|ICE\|SM\|fontconfig)'` | ✅ libX11.so.6, libICE.so.6, libSM.so.6, libfontconfig.so.1, libXrandr, libXi, libXcursor |
| System ImageMagick | `which magick` | Not installed, and **not needed**: Magick.NET ships its own native ImageMagick |

### Speech library (subtitles)

whisper.cpp comes with the NuGet packages; it needs `libgomp1` (GNU OpenMP), which Mint and Ubuntu already have. The speech
models are downloaded by the app, after asking, to `~/.local/share/pixelsaurr/models` (`%LOCALAPPDATA%\Pixelsaurr\models` on
Windows).

### Commands for what is missing

**Nothing required is missing.** Everything phase 0 asks for is already installed.

Optional and low priority: `intel-media-va-driver-non-free` adds HEVC encoding through VAAPI, but the spec does not ask for HEVC export. For H.264 export the free driver is enough (LP mode), and if VAAPI is not available libx264 is used. It is already installed on Mini's machine.

### Build and run

```bash
./build.sh                  # builds the solution (Debug)
./build.sh test             # runs all tests
./build.sh run              # opens the app
./build.sh build Release    # builds in Release
./build.sh publish          # self-contained publish with ReadyToRun into publish/linux-x64
./build.sh package          # dist/Pixelsaurr-<version>-linux-x64.tar.gz, ready for another computer
```

To measure startup and idle memory (needs `wmctrl`, already installed):

```bash
./build.sh publish && tools/measure.sh
```

### FFmpeg libraries for the preview (required since phase 4)

Pixelsaurr decodes with LGPL **FFmpeg 8.1 libraries bundled with the app** (D-002); it **does not use** the system libav* (Mint's 6.1 ones stay unused). For development they have to be downloaded once, with SHA-256 verification and without touching the system:

```bash
tools/fetch-ffmpeg.sh
tools/fetch-model.sh       # BiRefNet lite: needs the .NET SDK to prepare it (D-058)
```

They end up in `third_party/ffmpeg/linux-x64` (ignored by git) and the build copies them to `ffmpeg/` next to the executable. If they were not downloaded, the app shows a clear message and the Media tests fail.

The script also brings the `ffmpeg` executable that ships with the app (D-044). The **system one** is used first when there is one, and the tests need it, with libx264, to generate their media.

The environment tests (`tests/*/EnvironmentTests.cs`, `FFmpegLibrariesTests`, `OpenALTests`) fail if the FFmpeg libraries, OpenAL or an audio device are missing: they are the quick way to check a new machine.

**VAAPI in the preview:** with these libraries it needs libva ≥ 2.21 (Mint 22 ships 2.20), so there decoding is in software (D-020).

### AppImage (optional)

`./build.sh package` also makes an AppImage when `appimagetool` is in the PATH. It is one file from https://github.com/AppImage/appimagetool/releases (not installed; not tried yet).

## Fedora KDE (Wayland)

_Not tested yet._ Since the FFmpeg libraries are bundled with the app (D-002), Fedora's FFmpeg version does not matter for the preview: `tools/fetch-ffmpeg.sh` is enough. Exporting works with the bundled `ffmpeg`; one with libx264 (RPM Fusion: `ffmpeg`) compresses better.

## Windows 11

Tested on 2026-12-21 on Windows 11 Pro (build 26300): builds with 0 warnings and all 454 tests pass.

### What is needed

| Component | Check command | On the development PC |
|-----------|---------------|-----------------------|
| .NET 10 SDK | `dotnet --list-sdks` | 10.0.405 (installed with winget) |
| `ffmpeg.exe` on the PATH, with libx264 and libmp3lame (only for the tests; the app has its own) | `ffmpeg -version` | BtbN GPL build installed with winget |
| LGPL FFmpeg 8.1, libraries and executable | `tools\fetch-ffmpeg.ps1` | in `third_party\ffmpeg\win-x64` |
| BiRefNet lite, the model that finds the subject of a photo | `tools\fetch-model.ps1` | in `third_party\birefnet`, 92 MB, the same file for both systems |
| OpenAL Soft | nothing: it comes from NuGet (D-028) | 1.23.1 |
| Visual C++ runtime to ship (only for `package`) | comes with Visual Studio or its Build Tools | 14.52 |

### Installation

```powershell
winget install Microsoft.DotNet.SDK.10
```

```powershell
winget install Gyan.FFmpeg
```

The second one only if there is no `ffmpeg.exe` with libx264 on the PATH already (this package was not tried here). Open a new terminal after installing.

```powershell
pwsh -File tools\fetch-ffmpeg.ps1
```

```powershell
pwsh -File tools\fetch-model.ps1
```

The second one downloads 115 MB from Hugging Face, checks the SHA-256, prepares the model and checks the SHA-256 of the result. Without it the app works and removes backgrounds by their color; `package` refuses to go on, and the tests of the model fail.

Without PowerShell 7: `powershell -ExecutionPolicy Bypass -File tools\fetch-ffmpeg.ps1` (not tried with Windows PowerShell 5.1).

### Build and run

```powershell
.\build.ps1                  # builds (Debug)
.\build.ps1 test             # runs the tests, without opening the real audio output
.\build.ps1 run              # opens the app
.\build.ps1 build Release
.\build.ps1 publish          # self-contained publish into publish\win-x64
.\build.ps1 package          # dist\Pixelsaurr-<version>-win-x64.zip, ready for another computer
```

The installer is made by GitHub Actions, with the Inno Setup 6 that is already there. With it installed, `.\build.ps1 installer` makes it from the last package.

The Linux package can also be made on Windows:

```powershell
pwsh -File tools\fetch-ffmpeg.ps1 -Platform linux-x64
```

```powershell
.\build.ps1 package -Platform linux-x64
```

### Where things are stored

| What | Folder |
|------|--------|
| Settings | `%APPDATA%\Pixelsaurr\settings.json` |
| Cache | `%LOCALAPPDATA%\Pixelsaurr\cache` |
| Autosave and logs | `%LOCALAPPDATA%\Pixelsaurr\state` (`logs\pixelsaurr.log`) |
| Recordings of projects never saved | `%LOCALAPPDATA%\Pixelsaurr\recordings` |

The folders called `Lienzo` in the same places are from before the app changed its name. The first start copies what they have and leaves them there; `state\copied-from-lienzo.txt` notes what was copied. Once everything is in Pixelsaurr they can be deleted by hand.
