# Third-party software in Pixelsaurr

Pixelsaurr uses the programs and libraries below. They belong to their authors and keep their own licenses. The full texts
are in this folder; the subfolders hold the notices that each package brings.

| Component | Copyright | License |
|---|---|---|
| .NET runtime (with Microsoft.DotNet.PlatformAbstractions and Microsoft.Extensions.DependencyModel) | .NET Foundation and Contributors | MIT |
| Avalonia (Avalonia, Avalonia.Controls.ColorPicker, Avalonia.Desktop, Avalonia.Fonts.Inter, Avalonia.FreeDesktop, Avalonia.FreeDesktop.AtSpi, Avalonia.HarfBuzz, Avalonia.Native, Avalonia.Remote.Protocol, Avalonia.Skia, Avalonia.Themes.Fluent, Avalonia.Win32, Avalonia.X11) | 2013-2026 The AvaloniaUI Project | MIT |
| ANGLE (Avalonia.Angle.Windows.Natives) | The ANGLE Project Authors | BSD-3-Clause |
| Inter font | The Inter Project Authors (https://github.com/rsms/inter) | OFL-1.1 |
| CommunityToolkit.Mvvm | .NET Foundation and Contributors | MIT |
| ExCSS | Tyler Brinks | MIT |
| FFmpeg.AutoGen | 2025 Ruslan Balanukhin (Rationale One) | MIT |
| FFmpeg 8.1 (folder `ffmpeg`) | 2000-2026 the FFmpeg developers | LGPL-3.0 |
| HarfBuzzSharp (HarfBuzzSharp.NativeAssets.Linux, HarfBuzzSharp.NativeAssets.Win32) and HarfBuzz | Microsoft Corporation; the HarfBuzz authors | MIT |
| Magick.NET (Magick.NET-Q8-AnyCPU, Magick.NET.Core) | 2013-2026 Dirk Lemstra | Apache-2.0 |
| ImageMagick and the libraries inside Magick.Native | see `Magick.NET-Q8-AnyCPU/Notice.txt` | ImageMagick; several, some LGPL |
| MicroCom.Runtime | 2021 Nikita Tsukanov | MIT |
| OpenAL Soft 1.23.1 (Silk.NET.OpenAL.Soft.Native) | the OpenAL Soft authors | LGPL-2.0-or-later |
| Silk.NET (Silk.NET.Core, Silk.NET.OpenAL) | .NET Foundation and Contributors | MIT |
| SkiaSharp (SkiaSharp.NativeAssets.Linux, SkiaSharp.NativeAssets.Win32) and Skia | Microsoft Corporation; Google LLC | MIT; BSD-3-Clause |
| Svg.Skia (Svg.Animation, Svg.Model, Svg.SceneGraph, Svg.Skia, ShimSkiaSharp) | 2026 Wiesław Šoltés | MIT |
| Svg.Custom | Wiesław Šoltés and the SVG.NET authors | MS-PL |
| Tmds.DBus.Protocol | Tom Deseyn | MIT |
| Visual C++ runtime (`msvcp140.dll`, `vcruntime140.dll`, `vcruntime140_1.dll`; Windows only) | Microsoft Corporation | Microsoft Visual Studio license, distributable code |

## FFmpeg and OpenAL Soft (LGPL)

They are separate files, unmodified, that Pixelsaurr loads or runs. You may replace them with your own build of the same
version: the files in the folder `ffmpeg`, and `soft_oal.dll` (Windows) or `openal/libopenal.so.1` (Linux).

- **FFmpeg** is the "lgpl-shared" build `ffmpeg-n8.1.3-1018-g945159fc5b`, made by https://github.com/BtbN/FFmpeg-Builds
  (release `autobuild-2026-11-30-12-45`, which has the build scripts). It contains no GPL parts (`--disable-libx264`,
  `--disable-libx265`). Source code: https://github.com/FFmpeg/FFmpeg, commit `945159fc5b`. `ffmpeg -version`, run in
  that folder, lists the libraries inside it, each with its own license: among them dav1d, libvpx, libaom, SVT-AV1,
  Opus, Vorbis, OpenH264 (BSD) and LAME (LGPL).
- **OpenAL Soft** 1.23.1. Source code: https://github.com/kcat/openal-soft, tag `1.23.1`.

H.264 and AAC are covered by patents in some countries. That is separate from these licenses, and matters to whoever
distributes the program commercially.
