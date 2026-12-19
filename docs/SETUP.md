# Preparación del entorno — Lienzo

> Claude Code completa este archivo en la fase 0, después de comprobar qué hay instalado. Code **no usa `sudo`**: los comandos que requieran permisos de administrador los corre Mini a mano.

## Linux Mint 22 (base Ubuntu 24.04) — plataforma principal

### Estado detectado

Comprobado el 2026-12-19 en la máquina de desarrollo, que es el propio hardware de referencia (Lenovo V330-15IKB, Core i5-8250U, UHD 620, 12 GB), con **Linux Mint 22.3 "Zena"**, kernel 7.0.0-44, sesión X11 (Cinnamon).

| Componente | Comando de verificación | Resultado |
|------------|------------------------|-----------|
| .NET 10 SDK | `dotnet --list-sdks` | ✅ SDK **10.0.116** (paquete de Ubuntu, en `/usr/lib/dotnet`); runtime Microsoft.NETCore.App 10.0.16 |
| FFmpeg (CLI) | `ffmpeg -version` | ✅ **6.1.1-3ubuntu5** en `/usr/bin/ffmpeg`. Build **GPL** (`--enable-gpl`, libx264, libx265). Encoders presentes: libx264, h264_vaapi, hevc_vaapi, vp9_vaapi, libvpx-vp9, aac, libopus, libmp3lame, pcm_s16le |
| Librerías libav* | `ls /usr/lib/x86_64-linux-gnu/ \| grep -E 'libav(codec\|format\|util\|filter\|device)\|libsw(scale\|resample)'` | ✅ libavcodec.so.**60**.31.102, libavformat.so.60.16.100, libavutil.so.**58**.29.100, libavfilter.so.9.12.100, libavdevice.so.60.3.100, libswscale.so.7.5.100, libswresample.so.4.12.100 |
| OpenAL Soft | `ls /usr/lib/x86_64-linux-gnu/ \| grep libopenal` | ✅ libopenal.so.1.**23.1**. Audio: PulseAudio sobre **PipeWire 1.0.5**, 48 kHz float, con salida y entrada (micrófono) analógicas por defecto |
| VAAPI (Intel) | `vainfo` | ✅ VA-API 1.20, driver **iHD 24.1.0** (`intel-media-va-driver`, libre). Decodifica MPEG2, H.264, HEVC/HEVC10, VP8, VP9, JPEG. **Codifica solo H.264** (`EncSliceLP`) y JPEG |
| Fuentes | `fc-list \| wc -l` | ✅ 2708 (DejaVu, Liberation, Noto, Carlito, Caladea, Nimbus, etc.) |
| Librerías X11 que usa Avalonia | `ls /usr/lib/x86_64-linux-gnu/ \| grep -E '^lib(X11\|ICE\|SM\|fontconfig)'` | ✅ libX11.so.6, libICE.so.6, libSM.so.6, libfontconfig.so.1, libXrandr, libXi, libXcursor |
| ImageMagick del sistema | `which magick` | No instalado, y **no hace falta**: Magick.NET trae su propio ImageMagick nativo |

### Comandos para lo que falte

**No falta nada obligatorio.** Todo lo que pide la fase 0 ya está instalado.

Opcional, para tener más codificación por hardware: el driver libre `intel-media-va-driver` solo expone la codificación H.264 en modo "low power". La variante no libre (repositorio *multiverse* de Ubuntu, habilitado por defecto en Mint) suma la codificación HEVC y el modo H.264 completo. La app funciona igual sin ella: si VAAPI no codifica, usa libx264.

```bash
sudo apt install intel-media-va-driver-non-free
```

Después, `vainfo | grep Enc` debería mostrar también `VAProfileHEVCMain : VAEntrypointEncSlice`.

### Compilar y correr

```bash
./build.sh                  # compila la solución (Debug)
./build.sh test             # corre todos los tests
./build.sh run              # abre la app
./build.sh build Release    # compila en Release
./build.sh publish          # publish self-contained en publish/linux-x64
```

Los tests de entorno (`tests/*/EnvironmentTests.cs`, `FFmpegLibrariesTests`, `OpenALTests`) fallan si falta FFmpeg 6.x, OpenAL o un dispositivo de audio: son la forma rápida de comprobar una máquina nueva.

## Fedora KDE (Wayland)

_Sin probar todavía._ Ojo: Fedora trae un FFmpeg más nuevo que Mint (7.x o posterior, `libavcodec.so.61` o más), así que los bindings de FFmpeg.AutoGen 6.1 **no** van a coincidir. El FFmpeg completo viene de RPM Fusion. Ver el riesgo anotado en `DECISIONS.md` (D-002, "Pendiente para Fedora").

## Windows 11

_Sin probar todavía: los pasos de abajo son el plan, no están verificados en una máquina Windows._

1. **SDK de .NET 10:** `winget install Microsoft.DotNet.SDK.10`.
2. **Librerías de FFmpeg para la preview:** tienen que ser de la **misma versión mayor que los bindings (FFmpeg 6.1, `avcodec-60.dll`)**. Comprobado el 2026-12-19: las autobuilds de BtbN ya **no** publican 6.1 (solo 8.1, 9.1 y master); una build 6.1 compartida que sigue publicada es `ffmpeg-6.1.1-full_build-shared.zip` de gyan.dev (github.com/GyanD/codexffmpeg, release `6.1.1`), que es **GPL**. Sirve para desarrollar: copiar los `.dll` de su carpeta `bin/` (avcodec-60, avformat-60, avutil-58, swscale-7, swresample-4, avfilter-9, avdevice-60, postproc-57) junto a `lienzo.exe`; `FFmpegLibraries` las busca en la carpeta del ejecutable. Para **redistribuir** en Windows hace falta una build LGPL, y eso está abierto en D-002/D-004 de `DECISIONS.md`.
3. **Ejecutable `ffmpeg.exe` para exportar:** puede ser el de ese mismo zip, o una build GPL (por ejemplo la "full" de gyan.dev) si se quiere libx264. La ruta se configura en Ajustes (fase 1).
4. **OpenAL Soft:** se va a incluir con el paquete NuGet `Silk.NET.OpenAL.Soft.Native` 1.23.1 (misma versión que la del sistema en Mint) cuando se implemente el motor de audio en la fase 5. No hay que instalar nada a mano.

```powershell
.\build.ps1                  # compila (Debug)
.\build.ps1 test             # corre los tests
.\build.ps1 run              # abre la app
.\build.ps1 publish          # publish self-contained en publish\win-x64
```
