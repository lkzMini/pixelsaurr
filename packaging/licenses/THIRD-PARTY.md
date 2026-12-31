# Third-party software in Pixelsaurr

Pixelsaurr uses the programs and libraries below. They belong to their authors and keep their own licenses. The full texts
are in this folder; the subfolders hold the notices that each package brings.

| Component | Copyright | License |
|---|---|---|
| .NET runtime (with Microsoft.DotNet.PlatformAbstractions and Microsoft.Extensions.DependencyModel) | .NET Foundation and Contributors | MIT |
| BiRefNet lite, the model that finds the subject of a photo (`models/birefnet-lite.onnx`) | 2024 ZhengPeng | MIT |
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
| Microsoft.Extensions.AI.Abstractions | .NET Foundation and Contributors | MIT |
| MicroCom.Runtime | 2021 Nikita Tsukanov | MIT |
| ONNX Runtime (Microsoft.ML.OnnxRuntime, Microsoft.ML.OnnxRuntime.Managed) | Microsoft Corporation | MIT; what is inside it, in `Microsoft.ML.OnnxRuntime/ThirdPartyNotices.txt` |
| System.Numerics.Tensors | .NET Foundation and Contributors | MIT |
| OpenAL Soft 1.23.1 (Silk.NET.OpenAL.Soft.Native) | the OpenAL Soft authors | LGPL-2.0-or-later |
| Silk.NET (Silk.NET.Core, Silk.NET.OpenAL) | .NET Foundation and Contributors | MIT |
| SkiaSharp (SkiaSharp.NativeAssets.Linux, SkiaSharp.NativeAssets.Win32) and Skia | Microsoft Corporation; Google LLC | MIT; BSD-3-Clause |
| Svg.Skia (Svg.Animation, Svg.Model, Svg.SceneGraph, Svg.Skia, ShimSkiaSharp) | 2026 Wiesław Šoltés | MIT |
| Svg.Custom | Wiesław Šoltés and the SVG.NET authors | MS-PL |
| Tmds.DBus.Protocol | Tom Deseyn | MIT |
| Whisper.net (Whisper.net, Whisper.net.Runtime, Whisper.net.Runtime.Metal) | Sandro Hanea | MIT |
| whisper.cpp and ggml, inside Whisper.net.Runtime | the ggml authors | MIT |
| Visual C++ runtime (`msvcp140.dll`, `msvcp140_1.dll`, `vcruntime140.dll`, `vcruntime140_1.dll`, `vcomp140.dll`; Windows only) | Microsoft Corporation | Microsoft Visual Studio license, distributable code |

## BiRefNet lite

Made by Peng Zheng and others (https://github.com/ZhengPeng7/BiRefNet; weights: https://huggingface.co/ZhengPeng7/BiRefNet_lite),
and turned into ONNX by https://huggingface.co/onnx-community/BiRefNet_lite-ONNX, revision `de15b22b`, file
`onnx/model_fp16.onnx`. Pixelsaurr changes how its deformable convolutions are written, not its weights
(`tools/Pixelsaurr.Model`). It runs on the computer: no photo is sent anywhere.

## Whisper models

The models that write the subtitles are not shipped. The first time one is used the app says how large it is and, if you
agree, downloads it from https://huggingface.co/ggerganov/whisper.cpp (revision `5359861c`, MIT): OpenAI's Whisper (MIT)
converted for whisper.cpp. It runs on the computer: no sound is sent anywhere.

## ImageMagick (LGPL parts)

`Magick.Native-Q8-x64.dll` (Windows) and `Magick.Native-Q8-x64.dll.so` (Linux) hold ImageMagick and the libraries it uses, some
under the LGPL: cairo (or MPL-1.1), libcroco, libde265, fribidi, gdk-pixbuf, glib, libheif, liblqr, pango, LibRaw and librsvg. The file is
the unmodified one of the NuGet package Magick.NET-Q8-AnyCPU 15.1.2, and may be replaced with another build of the same version.
`Magick.NET-Q8-AnyCPU/Notice.txt` gives the exact source of each library, and https://github.com/dlemstra/Magick.Native how it is built.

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
