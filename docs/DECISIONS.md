# Decisiones — Lienzo

Formato de cada entrada: qué se decidió, por qué, qué alternativas se descartaron y la fecha. Las entradas no se borran; si una decisión cambia, se agrega una nueva que reemplaza a la anterior y se marca la vieja como "Reemplazada por D-XXX".

---

## D-001 — Stack nativo con .NET 10 y Avalonia

- **Fecha:** 2026-12-19 (antes de empezar el código)
- **Decisión:** .NET 10 (LTS) con C#, UI en Avalonia y MVVM con CommunityToolkit.Mvvm. Render con SkiaSharp.
- **Por qué:** es multiplataforma (Linux X11/Wayland y Windows) con un solo código, es nativo, no usa web y Mini ya trabaja en C#. Avalonia usa Skia internamente, así que los lienzos propios comparten el mismo motor de render.
- **Descartado:**
  - Electron, Tauri, WebView y cualquier UI web, por la filosofía del proyecto.
  - WinUI 3, que solo corre en Windows.
  - Qt/C++, por la curva de aprendizaje y porque el resto del ecosistema de Mini es C#.
  - GTK# o Gir.Core, que tienen soporte flojo en Windows.
  - ReactiveUI: CommunityToolkit.Mvvm es más simple y suficiente.

## D-002 — Dos vías para FFmpeg: librerías para preview, ejecutable para exportar

- **Fecha:** 2026-12-19
- **Decisión:** la preview usa las librerías de FFmpeg vía FFmpeg.AutoGen, con bindings que coincidan con la versión instalada. La exportación lanza el ejecutable `ffmpeg` con un `filter_complex` generado desde el timeline.
- **Por qué:** la preview necesita acceso cuadro a cuadro con poca latencia. Para exportar, el CLI es lo más robusto en cuanto a códecs y aceleración por hardware (VAAPI), y separa los fallos del proceso de la app.
- **Descartado:**
  - LibVLCSharp: sirve para reproducir, pero da mal control cuadro a cuadro.
  - GStreamer: es pesado en Windows.
  - Exportar con las librerías: es mucho más código y tiene más fallas posibles.
- **Versión detectada (fase 0, 2026-12-19):** Mint 22.3 trae FFmpeg **6.1.1** (libavcodec 60, libavformat 60, libavutil 58). Se elige **FFmpeg.AutoGen 6.1.0.1**, la última de la serie 6.1. Lo verifica el test `FFmpegLibrariesTests`, que carga las `.so` del sistema y compara la versión mayor con `ffmpeg.LIBAVCODEC_VERSION_MAJOR`.
- **Pendiente para Fedora y Windows (decidir antes de la fase 4):** FFmpeg.AutoGen ata el código a una sola versión mayor de FFmpeg. Fedora trae FFmpeg 7 o posterior, y en Windows las builds LGPL actuales son 8.1 y 9.1 (BtbN ya no publica 6.1). Opciones a evaluar: (a) aislar el uso de FFmpeg.AutoGen detrás de una interfaz pequeña en `Lienzo.Media` y compilar un backend por versión mayor; (b) en Windows llevar nuestras propias DLL 6.1 (compiladas como LGPL); (c) subir todo a una versión nueva y en Mint usar un FFmpeg distinto del sistema. Por ahora se aplica (a) en lo posible: todo el acceso a FFmpeg queda concentrado en `Lienzo.Media`.

## D-003 — Audio con OpenAL Soft (Silk.NET.OpenAL)

- **Fecha:** 2026-12-19
- **Decisión:** OpenAL Soft para reproducir, mezclar y capturar el micrófono.
- **Por qué:** es multiplataforma, tiene captura de entrada y en Linux corre sobre PipeWire o PulseAudio.
- **Descartado (por ahora):** PortAudio, miniaudio y NAudio (este último solo para Windows). Si OpenAL da problemas reales con la latencia de captura o la sincronización, se propone el cambio acá antes de hacerlo.

## D-004 — Licencias

- **Fecha:** 2026-12-19 (completada en la fase 0)
- **Decisión:** todas las dependencias son MIT, Apache 2.0, BSD o LGPL enlazada dinámicamente. Ninguna obliga a abrir el código de Lienzo mientras no se redistribuyan binarios GPL junto con la app.
- **Detalle por dependencia:**
  - Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent: **MIT**. Avalonia.Fonts.Inter incluye la fuente Inter (**SIL OFL 1.1**: se puede redistribuir, no se puede vender sola).
  - CommunityToolkit.Mvvm: **MIT**.
  - SkiaSharp: **MIT**; el Skia nativo es **BSD-3**.
  - Svg.Skia: **MIT**.
  - Magick.NET-Q8-AnyCPU: **Apache 2.0**. Trae ImageMagick nativo (licencia ImageMagick, compatible con Apache 2.0) con sus delegates compilados adentro (libheif, libraw, libjxl, libwebp, etc., cada uno con su licencia: varias LGPL). Antes de publicar un paquete hay que copiar el aviso de licencias de Magick.Native a `docs/` o al instalador.
  - FFmpeg.AutoGen: **LGPL 3.0**. Es un ensamblado aparte que se usa sin modificar, así que la app puede tener otra licencia.
  - FFmpeg del sistema (Mint): la build de Ubuntu es **GPL** (`--enable-gpl`, libx264, libx265). Usarla en la máquina del usuario no tiene problema: no la redistribuimos. El ejecutable `ffmpeg` se lanza como proceso aparte (no es enlace). **Si algún día se redistribuyen las DLL o `.so` de FFmpeg** (Windows, AppImage), tienen que ser una build **LGPL** (sin libx264/libx265); el ffmpeg GPL se puede ofrecer como descarga separada o usar el que tenga instalado el usuario.
  - Silk.NET.OpenAL: **MIT**. OpenAL Soft (sistema en Linux; `Silk.NET.OpenAL.Soft.Native` 1.23.1 en Windows, fase 5): **LGPL 2.0 o posterior**, enlazado dinámicamente.
  - xUnit v3: **Apache 2.0**, solo para los tests (no se distribuye).

---

## Versiones de paquetes verificadas

Consultadas en nuget.org el **2026-12-19** (`api.nuget.org/v3-flatcontainer/<paquete>/index.json`). Las versiones se fijan una sola vez en `Directory.Packages.props` (gestión central de paquetes).

| Paquete | Versión | Licencia | Verificado el |
|---------|---------|----------|---------------|
| Avalonia (+ Desktop, Themes.Fluent, Fonts.Inter) | 12.2.2 | MIT (Inter: OFL 1.1) | 2026-12-19 |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | 2026-12-19 |
| SkiaSharp (+ NativeAssets.Linux) | **3.119.4** (la última es 4.159.0; ver D-005) | MIT | 2026-12-19 |
| Magick.NET (variante **Q8**, AnyCPU) | 15.1.2 | Apache 2.0 | 2026-12-19 |
| Svg.Skia | **5.1.1** (la última es 5.2.5; ver D-005) | MIT | 2026-12-19 |
| FFmpeg.AutoGen | **6.1.0.1** (coincide con FFmpeg 6.1.1 del sistema) | LGPL 3.0 | 2026-12-19 |
| Silk.NET.OpenAL (+ OpenAL Soft 1.23.1 del sistema) | 2.23.0 | MIT (OpenAL Soft: LGPL 2.0+) | 2026-12-19 |
| xUnit (xunit.v3) | 4.0.4 | Apache 2.0 | 2026-12-19 |

## D-005 — SkiaSharp fijado en la versión de Avalonia (3.119.4) y Svg.Skia 5.1.1

- **Fecha:** 2026-12-19
- **Decisión:** SkiaSharp queda fijado en **3.119.4**, la versión de la que depende `Avalonia.Skia` 12.2.2, con fijación transitiva activada. Svg.Skia se usa en la versión **5.1.1**, la última que depende de SkiaSharp 3.x (5.2.0 en adelante pide SkiaSharp 4.x).
- **Por qué:** CLAUDE.md pide usar el mismo Skia que Avalonia, y SkiaSharp 4 cambia el binario nativo y la API. Mezclar versiones forzaría a Avalonia a correr con un SkiaSharp con el que no fue compilado. El test `Vector.Tests/EnvironmentTests` comprueba que Svg.Skia 5.1.1 renderiza con 3.119.4.
- **Descartado:** SkiaSharp 4.159.0 con Svg.Skia 5.2.5 (rompe la compatibilidad con Avalonia 12.2.2).
- **Revisar:** cuando salga una Avalonia que dependa de SkiaSharp 4, subir las dos juntas.

## D-006 — Magick.NET en variante Q8

- **Fecha:** 2026-12-19
- **Decisión:** `Magick.NET-Q8-AnyCPU`.
- **Por qué:** internamente se trabaja con `SKBitmap` de 8 bits por canal, así que la profundidad Q16 no se aprovecha. Q8 usa la mitad de memoria por píxel en Magick: con una foto de 24 MP y 12 GB de RAM, importa.
- **Descartado:** Q16 y Q16-HDRI (el doble de memoria, sin beneficio con el pipeline de 8 bits). Si más adelante se quiere edición en 16 bits, habría que revisar esto junto con el formato interno.
- **Comprobado:** Magick.NET lee HEIC pero **no lo escribe** (la spec tampoco pide exportar HEIC). Declara lectura de DNG, CR2 y NEF.

## D-007 — Tests con xUnit v3 sobre Microsoft.Testing.Platform

- **Fecha:** 2026-12-19
- **Decisión:** xunit.v3 4.0.4, con el runner Microsoft.Testing.Platform activado en `global.json` (`"test": { "runner": "Microsoft.Testing.Platform" }`). Se corre con `dotnet test --solution Lienzo.sln` (o `./build.sh test`).
- **Por qué:** el SDK de .NET 10 ya no permite el modo VSTest con los paquetes actuales de xUnit v3 (`dotnet test` falla con "Testing with VSTest target is no longer supported"). Con MTP no hacen falta `Microsoft.NET.Test.Sdk` ni `xunit.runner.visualstudio`.
- **Descartado:** xUnit 2.9.3 (en mantenimiento, la línea nueva es v3).

## D-008 — Configuración común de compilación

- **Fecha:** 2026-12-19
- **Decisión:** `Directory.Build.props` fija net10.0, `Nullable`, analizadores `latest-recommended`, estilo de código en la compilación y **warnings como errores**. `Directory.Packages.props` centraliza las versiones de NuGet. `global.json` fija el SDK 10.0.1xx con `rollForward: latestFeature`.
- **Por qué:** arrancar con cero warnings es mucho más barato que limpiarlos después, y las versiones en un solo lugar evitan mezclas como la de D-005.
