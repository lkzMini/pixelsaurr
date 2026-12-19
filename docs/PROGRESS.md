# Progreso — Lienzo

> Este archivo tiene que estar siempre al día. Una sesión nueva de Claude Code arranca leyendo `CLAUDE.md` y después este archivo.

## Fase actual

**Fase 1 — Base: cerrada (2026-12-19).** Antes de empezar la Fase 2 hay que esperar la confirmación de Mini.

## Hecho

### Antes de la fase 1 (ajustes pedidos por Mini)
- CLAUDE.md: hardware de referencia actualizado (i5-8250U, UHD 620, 12 GB, Mint 22.3 X11).
- Memoria y arranque: medición en Release de RSS y PSS con `tools/measure.sh`; ReadyToRun al publicar; GC revisado. Detalle y números en `DECISIONS.md` D-009.
- `intel-media-va-driver-non-free`: Mini ya lo instaló y Code verificó que funciona. En SETUP.md queda como opcional y sin prioridad.
- D-002: hay que decidir cómo se distribuye FFmpeg en Fedora y Windows antes de la fase 4. Se evalúa primero una build LGPL "shared" de versión fija incluida con la app.
- `Lienzo.Media`: la decodificación quedó detrás de `IMediaBackend` / `IVideoDecoder`, con implementación FFmpeg en `Lienzo.Media/FFmpeg/`: análisis de archivos, decodificación a BGRA con escala y seek preciso, carga diferida de las librerías y errores con código. También se agregaron la detección y validación del ejecutable `ffmpeg` y la lista de dispositivos de audio de OpenAL (carga diferida).

### Fase 1
- **Core:** documentos raster, vector y video (`Document` con `UndoHistory`, estado de modificado y ruta); `PixelBuffer` propio; comandos de colección, de propiedad (fusionables) y compuestos; historial con límite de pasos y de memoria, y punto de guardado para guardar en segundo plano (D-010).
- **Formato `.lienzo` v1:** zip con `manifest.json` versionado, capas en PNG, grabaciones embebidas y medios externos por ruta (absoluta y relativa); guardado atómico en segundo plano; errores con código (D-011). Tests de ida y vuelta de los tres tipos de documento, de archivos inválidos y de guardado fallido.
- **Ajustes:** `settings.json` en `~/.config/lienzo` (idioma, tema, ffmpeg, caché, dispositivos de audio, límites de deshacer, intervalo de autoguardado y recientes), con valores fuera de rango corregidos y respaldo si el archivo está dañado.
- **Autoguardado y recuperación** con bloqueo por sesión (D-012), comprobado en vivo con `kill -9`.
- **Shell (Avalonia):** pantalla de inicio (crear, abrir, recientes, aviso de arrastrar y soltar), pestañas con cierre y marca de modificado, menús, diálogos de nuevo documento, ajustes, atajos (F1), recuperación y guardar cambios; arrastrar y soltar; apertura por línea de comandos; idioma ES/EN y tema oscuro/claro sin reiniciar; manejador global de errores con log (D-013).
- Los editores son marcadores de posición por ahora: imagen (capas), ilustración (capas) y video (pistas), con "agregar" para probar deshacer, guardar y recuperar.
- Tests: 127 en total, todos en verde (Core 60, Imaging 26, Media 15, Vector 1, App 25).

## Siguiente paso exacto

**Esperar la confirmación de Mini para empezar la Fase 2 (editor de imagen).** Después, en este orden:

1. `Lienzo.Imaging`: importar con Magick.NET a `PixelBuffer` (Magick se carga recién al abrir la primera imagen), con mensajes claros cuando falta un delegate. Probar con archivos reales de cada formato de la spec, RAW y HEIC incluidos.
2. Control de lienzo en `Lienzo.App` con `ICustomDrawOperation` y render por tiles o regiones sucias: zoom, desplazamiento, fondo de cuadros y reglas.
3. Composición de capas con modos de fusión, opacidad y visibilidad, y panel de capas completo (reemplaza el marcador actual).
4. Herramientas, ajustes con vista previa, operaciones de imagen y exportación, según CLAUDE.md.
5. Revisar el riesgo de la copia de buffers al guardar (D-011) con una imagen de 24 MP.

## Métricas por fase

Medidas con `tools/measure.sh` (Release publicado, 5 s en reposo, mediana de 3 corridas) en el hardware de referencia. Objetivos: arranque < 2 s y RAM en reposo < 200 MB.

| Fase | Build | Ventana | RSS | PSS | Anónima | Librerías pesadas cargadas al arrancar |
|------|-------|---------|-----|-----|---------|----------------------------------------|
| 0 | Release sin publicar (JIT) | ~1,35 s | 175 MB | 87 MB | 50 MB | solo GL |
| 0 | publish con R2R (runtime del sistema) | ~0,75 s | 168 MB | 80 MB | 36 MB | solo GL |
| 1 | publish self-contained con R2R | ~0,83 s | 181 MB | 122 MB | 41 MB | solo GL |
| 1 | publish con R2R (runtime del sistema) | ~0,9 s | 180 MB | 96 MB | 41 MB | solo GL |

## Bloqueos

_Ninguno._

## Riesgos abiertos

- **Memoria en reposo:** 181 MB de RSS deja solo ~20 MB de margen respecto de 200 MB, aunque el PSS (el costo real) es de 96 a 122 MB. Unos 40 MB del RSS son el `libLLVM` que carga el driver de GL de Mesa, compartido con otras apps. En la fase 7: evaluar recorte de ensamblados y revisar qué servicios de Avalonia se cargan al arrancar (AtSpi, DBus).
- **FFmpeg en otras plataformas:** pendiente de decidir antes de la fase 4 (D-002).
- **Copia de buffers al guardar** imágenes grandes (D-011).

## Sin verificar

- **Arrastrar y soltar** desde el gestor de archivos: está implementado, pero Code no pudo simular un arrastre real. Sí verificó la apertura por línea de comandos, que usa el mismo camino de código.
- **Selector de archivos para abrir** (Ctrl+O): no se probó en vivo; sí el de guardar, que es el mismo portal de GTK.
- Diálogos de nueva ilustración y nuevo proyecto de video, "Descartar todos" en la recuperación, dos instancias abiertas a la vez y el aviso de ajustes dañados en la UI. Todo eso tiene tests de ViewModel o de Core, pero no se probó visualmente.
- Windows 11 y Fedora: nada probado.
- La lectura real de RAW (DNG/CR2/NEF) y HEIC/AVIF con archivos reales (fase 2).
- La captura del micrófono con OpenAL (solo se listan los dispositivos; la grabación es de la fase 5).

## Historial de fases

| Fase | Estado | Commit | Notas |
|------|--------|--------|-------|
| 0 — Entorno y esqueleto | hecha (2026-12-19) | ver `git log --grep "phase 0"` | 29 tests; ventana vacía en 1,55 s y unos 180 MB |
| 1 — Base | hecha (2026-12-19) | ver `git log --grep "phase 1"` | 127 tests; ventana en ~0,83 s; ~181 MB de RSS |
| 2 — Editor de imagen | pendiente | — | |
| 3 — Ilustración vectorial | pendiente | — | |
| 4 — Video, parte 1 | pendiente | — | |
| 5 — Video, parte 2 (audio y voz en off) | pendiente | — | |
| 6 — Exportación de video | pendiente | — | |
| 7 — Pulido y empaquetado | pendiente | — | |
