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
| VAAPI (Intel) | `vainfo` | ✅ VA-API 1.20, driver **iHD 24.1.0**. Decodifica MPEG2, H.264, HEVC/HEVC10, VP8, VP9, JPEG. Con el driver libre (`intel-media-va-driver`) codifica solo H.264 en modo LP y JPEG. Mini instaló después `intel-media-va-driver-non-free` (comprobado el 2026-12-19): ahora codifica también H.264 completo (`EncSlice`), HEVC/HEVC10, MPEG2 y VP8 |
| Fuentes | `fc-list \| wc -l` | ✅ 2708 (DejaVu, Liberation, Noto, Carlito, Caladea, Nimbus, etc.) |
| Librerías X11 que usa Avalonia | `ls /usr/lib/x86_64-linux-gnu/ \| grep -E '^lib(X11\|ICE\|SM\|fontconfig)'` | ✅ libX11.so.6, libICE.so.6, libSM.so.6, libfontconfig.so.1, libXrandr, libXi, libXcursor |
| ImageMagick del sistema | `which magick` | No instalado, y **no hace falta**: Magick.NET trae su propio ImageMagick nativo |

### Comandos para lo que falte

**No falta nada obligatorio.** Todo lo que pide la fase 0 ya está instalado.

Opcional y sin prioridad: `intel-media-va-driver-non-free` suma codificación HEVC por VAAPI, pero la spec no pide exportar en HEVC. Para la exportación H.264 alcanza con el driver libre (modo LP), y si VAAPI no está disponible se usa libx264. En la máquina de Mini ya está instalado.

### Compilar y correr

```bash
./build.sh                  # compila la solución (Debug)
./build.sh test             # corre todos los tests
./build.sh run              # abre la app
./build.sh build Release    # compila en Release
./build.sh publish          # publish self-contained con ReadyToRun en publish/linux-x64
```

Para medir el arranque y la memoria en reposo (necesita `wmctrl`, que ya está instalado):

```bash
./build.sh publish && tools/measure.sh
```

### Librerías de FFmpeg para la preview (obligatorio desde la fase 4)

Lienzo decodifica con librerías LGPL de **FFmpeg 8.1 incluidas con la app** (D-002); **no usa** las libav* del sistema (las 6.1 de Mint quedan sin uso). Para desarrollar hay que bajarlas una vez, con verificación de SHA-256 y sin tocar el sistema:

```bash
tools/fetch-ffmpeg.sh
```

Quedan en `third_party/ffmpeg/linux-x64` (ignorada por git) y el build las copia a `ffmpeg/` junto al ejecutable. Si no se bajaron, la app avisa con un mensaje claro y los tests de Media fallan.

El **ejecutable `ffmpeg` del sistema** se sigue usando para exportar (fase 6) y para generar los medios de prueba de los tests.

Los tests de entorno (`tests/*/EnvironmentTests.cs`, `FFmpegLibrariesTests`, `OpenALTests`) fallan si faltan las librerías de FFmpeg, OpenAL o un dispositivo de audio: son la forma rápida de comprobar una máquina nueva.

**VAAPI en la preview:** con estas librerías necesita libva ≥ 2.21 (Mint 22 trae 2.20), así que ahí se decodifica por software (D-020).

## Fedora KDE (Wayland)

_Sin probar todavía._ Como las librerías de FFmpeg van incluidas con la app (D-002), la versión de FFmpeg de Fedora no importa para la preview: alcanza con `tools/fetch-ffmpeg.sh`. Para exportar hace falta un `ffmpeg` con libx264 (RPM Fusion: `ffmpeg`), o apuntar a uno en Ajustes.

## Windows 11

_Sin probar todavía: los pasos de abajo son el plan, no están verificados en una máquina Windows (el script `fetch-ffmpeg.ps1` no se corrió)._

1. **SDK de .NET 10:** `winget install Microsoft.DotNet.SDK.10`.
2. **Librerías de FFmpeg para la preview:** `powershell -File tools\fetch-ffmpeg.ps1` baja la build LGPL shared 8.1 de BtbN (`win64`), verifica el SHA-256 y copia las DLL a `third_party\ffmpeg\win-x64`; el build las deja en `ffmpeg\` junto a `lienzo.exe`.
3. **Ejecutable `ffmpeg.exe` para exportar:** una build con libx264 (por ejemplo la "full" de gyan.dev o la GPL de BtbN), con la ruta en Ajustes. No se redistribuye con Lienzo (D-002).
4. **OpenAL Soft:** se va a incluir con el paquete NuGet `Silk.NET.OpenAL.Soft.Native` 1.23.1 (misma versión que la del sistema en Mint) cuando se implemente el motor de audio en la fase 5. No hay que instalar nada a mano.

```powershell
.\build.ps1                  # compila (Debug)
.\build.ps1 test             # corre los tests
.\build.ps1 run              # abre la app
.\build.ps1 publish          # publish self-contained en publish\win-x64
```
