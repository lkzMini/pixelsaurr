# Progreso — Lienzo

> Este archivo tiene que estar siempre al día. Una sesión nueva de Claude Code arranca leyendo `CLAUDE.md` y después este archivo.

## Fase actual

**Fase 0 — Entorno y esqueleto: cerrada (2026-12-19).** Antes de empezar la Fase 1 hay que esperar la confirmación de Mini.

## Hecho

- Commit inicial `chore: initial spec and docs` con CLAUDE.md, docs/, `.gitignore` y `.editorconfig`.
- Entorno verificado en el hardware de referencia (Mint 22.3, X11): .NET SDK 10.0.116, FFmpeg 6.1.1 (libavcodec 60), OpenAL Soft 1.23.1 sobre PipeWire, VAAPI iHD (codifica solo H.264), 2708 fuentes. Detalle en `docs/SETUP.md`.
- Versiones de NuGet verificadas y licencias documentadas en `docs/DECISIONS.md` (D-002, D-004 a D-008). SkiaSharp quedó fijado en 3.119.4 (el de Avalonia 12.2.2) y Svg.Skia en 5.1.1 por compatibilidad.
- `Lienzo.sln` con `src/Lienzo.{App,Core,Imaging,Vector,Media}` y `tests/Lienzo.{Core,Imaging,Vector,Media}.Tests`; `global.json`, `Directory.Build.props` (warnings como errores) y `Directory.Packages.props` (versiones centralizadas).
- `build.sh` y `build.ps1` con los comandos build, test, run, publish y clean.
- Ventana vacía de Avalonia en tema oscuro (`MainWindow` + `MainWindowViewModel` con CommunityToolkit.Mvvm). Code comprobó que abre: aparece en 1,55 s en Release y usa unos 180 MB de RSS.
- Código real mínimo: `Core/AppPaths` (carpetas XDG y de Windows para caché y configuración) y `Media/FFmpegLibraries` (localiza y carga las librerías de FFmpeg y lee su versión).
- 29 tests pasan: rutas de `AppPaths`, coincidencia de FFmpeg 6.1 con los bindings, apertura del dispositivo OpenAL, formatos de lectura y escritura de Magick.NET, PNG de Magick a Skia, y SVG con Svg.Skia.
- `./build.sh publish` genera un ejecutable self-contained (148 MB) que abre la ventana.

## Siguiente paso exacto

**Esperar la confirmación de Mini para empezar la Fase 1.** Después, en este orden:

1. En `Lienzo.Core`: el modelo base de documento (`IDocument` con tipo raster, vector o video), el patrón comando con `UndoStack` (límite de 100 pasos o 1 GB, configurable) y sus tests.
2. Formato `.lienzo`: zip con `manifest.json` versionado, lectura y escritura, y tests de ida y vuelta.
3. Settings en JSON dentro de `AppPaths.ConfigDirectory` (ruta de ffmpeg con detección automática, caché, dispositivos de audio, idioma, tema, límite de undo).
4. Shell en `Lienzo.App`: pantalla de inicio, pestañas de documentos, ajustes, recursos `.resx` en español e inglés, tema oscuro y claro, atajos y su panel, y autoguardado con recuperación.

## Bloqueos

_Ninguno._ No falta ningún paquete obligatorio del sistema. Opcional: `intel-media-va-driver-non-free` para sumar codificación HEVC por VAAPI (ver `docs/SETUP.md`).

## Riesgos abiertos

- **Memoria en reposo cerca del límite:** una ventana vacía ya ocupa unos 180 MB de RSS (el objetivo es menos de 200 MB). Hay que medir en cada fase y, en la fase 7, probar ReadyToRun, `TieredPGO` y recorte de ensamblados, y cargar Magick.NET y FFmpeg solo cuando se usen.
- **FFmpeg en otras plataformas:** los bindings 6.1 no coinciden con el FFmpeg de Fedora (7 o posterior), y en Windows ya no hay builds LGPL 6.1 publicadas. Hay que decidirlo antes de la fase 4 (ver D-002).

## Sin verificar

- Windows 11: `build.ps1`, los pasos de `SETUP.md` y la carga de las DLL de FFmpeg. No se probó en Windows.
- Fedora KDE (Wayland): nada probado.
- Que la ventana se vea y se comporte bien al redimensionarla y maximizarla: Code solo tomó una captura de la ventana recién abierta.
- La lectura real de RAW (DNG/CR2/NEF) y HEIC/AVIF: Magick.NET declara que los soporta, pero todavía no se probó con archivos reales.
- Grabación con OpenAL: solo se probó que abre el dispositivo de salida; la captura del micrófono queda para la fase 5.

## Historial de fases

| Fase | Estado | Commit | Notas |
|------|--------|--------|-------|
| 0 — Entorno y esqueleto | hecha (2026-12-19) | ver `git log --grep "phase 0"` | 29 tests; ventana vacía en 1,55 s y unos 180 MB |
| 1 — Base | pendiente | — | |
| 2 — Editor de imagen | pendiente | — | |
| 3 — Ilustración vectorial | pendiente | — | |
| 4 — Video, parte 1 | pendiente | — | |
| 5 — Video, parte 2 (audio y voz en off) | pendiente | — | |
| 6 — Exportación de video | pendiente | — | |
| 7 — Pulido y empaquetado | pendiente | — | |
