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
- **Pendiente (fase 0):** anotar la versión exacta de FFmpeg detectada y la versión de FFmpeg.AutoGen elegida.

## D-003 — Audio con OpenAL Soft (Silk.NET.OpenAL)

- **Fecha:** 2026-12-19
- **Decisión:** OpenAL Soft para reproducir, mezclar y capturar el micrófono.
- **Por qué:** es multiplataforma, tiene captura de entrada y en Linux corre sobre PipeWire o PulseAudio.
- **Descartado (por ahora):** PortAudio, miniaudio y NAudio (este último solo para Windows). Si OpenAL da problemas reales con la latencia de captura o la sincronización, se propone el cambio acá antes de hacerlo.

## D-004 — Licencias

- **Fecha:** 2026-12-19
- **Estado:** a completar en la fase 0.
- **A documentar:**
  - Licencia de cada paquete NuGet.
  - FFmpeg: LGPL si se enlaza dinámicamente con una build LGPL. Las builds de las distros pueden ser GPL (por libx264 y otras), lo que importa si algún día se redistribuyen los binarios.
  - Magick.NET (Apache 2.0) y el ImageMagick que trae.

---

## Versiones de paquetes verificadas

_Completar en la fase 0 con las versiones reales consultadas en NuGet._

| Paquete | Versión | Licencia | Verificado el |
|---------|---------|----------|---------------|
| Avalonia | | | |
| CommunityToolkit.Mvvm | | | |
| SkiaSharp | | | |
| Magick.NET (variante Q8/Q16) | | | |
| Svg.Skia | | | |
| FFmpeg.AutoGen | | | |
| Silk.NET.OpenAL (+ OpenAL Soft) | | | |
| xUnit | | | |
