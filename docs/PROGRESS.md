# Progreso — Lienzo

> Este archivo tiene que estar siempre al día. Una sesión nueva de Claude Code arranca leyendo `CLAUDE.md` y después este archivo.

## Fase actual

**Fase 2 — Editor de imagen.** Parte **2a cerrada** (commit `phase 2a: ...`). Ahora sigue la **2b** (herramientas y ajustes con vista previa).

## Hecho

### Ajustes previos a la fase 2 (pedidos por Mini)
- Pruebas de UI en un display aislado: `tools/run-isolated.sh` (Xvfb + xdotool, o gamescope headless con GPU). HOME, XDG_* y D-Bus son temporales. El procedimiento está en `docs/TESTING.md` y en D-014. `tools/measure.sh` también mide ahora en un display aislado con GPU.
- GPU verificada: la app renderiza con `Mesa Intel(R) UHD Graphics 620 (KBL GT2)`, OpenGL 4.6 (no llvmpipe). Se ve en Ajustes → Render, con `lienzo --render-info` y en el log.
- Objetivo de memoria: se mide en **PSS**, en reposo, en la pantalla de inicio y sin documentos (CLAUDE.md y abajo).

### Fase 1 (ver git log `phase 1`)
Core, undo/redo, formato `.lienzo`, shell, idiomas, temas, atajos, ajustes y autoguardado.

### Fase 2a — Lienzo raster, capas, I/O y operaciones de imagen
- `Lienzo.Core/Raster`: `PixelRect`, `TileGrid`, `PixelCopy`, `PixelEditRecorder`/`PixelEditCommand` (undo por tiles), `ReplaceLayersCommand` y `Viewport` (zoom y desplazamiento).
- `Lienzo.Imaging`:
  - `Compositor` (6 modos de fusión con Skia y alfa premultiplicado).
  - `CompositeTileCache` (composición de tiles en segundo plano).
  - `ImageImporter` (Skia para los formatos comunes, Magick para el resto, PSD por capas y SVG rasterizado; errores claros) y `MetadataReader`.
  - `ImageExporter` (PNG, JPEG, WebP, AVIF, TIFF, BMP e ICO; metadatos sí o no).
  - `RasterTransforms` (rotar, voltear, cambiar el lienzo y redimensionar con 4 métodos).
- App:
  - Editor raster con `RasterCanvas` (GPU, zoom con la rueda en el cursor, desplazamiento con Espacio+arrastrar o botón del medio, Shift+rueda horizontal, fondo de cuadros) y reglas (Ctrl+R).
  - Panel de capas: crear, duplicar (Ctrl+J), borrar, subir y bajar, ojo y candado, nombre, opacidad, modo de fusión, combinar hacia abajo (Ctrl+E) y aplanar.
  - Menús Imagen (tamaño de imagen Ctrl+Alt+I, tamaño de lienzo Ctrl+Alt+C, rotar 90° y 180°, voltear) y Capa. Archivo → Exportar (Ctrl+Shift+E). Ver → zoom (Ctrl+=, Ctrl+-, Ctrl+0 ajustar, Ctrl+1 al 100 %).
  - Apertura de imágenes en segundo plano con superposición cancelable.
- El EXIF y el XMP de origen se guardan en el `.lienzo` (campos opcionales del manifest, sin cambio de versión).
- Tests: 202 en total, todos en verde.

## Siguiente paso exacto

**Fase 2b**, en este orden:
1. Arquitectura de herramientas: `IRasterTool` en la App que recibe `CanvasPointer` (ya llega a `RasterDocumentViewModel` como `IRasterInputHandler`) y dibuja su overlay (`ICanvasOverlay`). Barra de herramientas a la izquierda del lienzo y opciones de la herramienta arriba.
2. Selección (`RasterSelection` en Core: máscara de 8 bits + contorno): rectangular, elíptica y lazo, con Shift para sumar, Alt para restar, Ctrl+A, Ctrl+D y Supr (borra el contenido).
3. Pincel y borrador (tamaño, dureza, opacidad) con estampado de dabs con Skia sobre la capa, `PixelEditRecorder` por trazo e invalidación del rectángulo del dab. Medir la latencia por dab con `tools/Lienzo.Bench` (agregar el caso del pincel).
4. Mover (capa o selección), bote de pintura (tolerancia, relleno por inundación en la capa), cuentagotas, texto (fuente, tamaño y color, rasterizado al confirmar), recorte (libre o con proporción, `ReplaceLayersCommand`) y formas (rectángulo, elipse y línea).
5. Ajustes con vista previa en vivo (brillo/contraste, tono/saturación, exposición, niveles, escala de grises, invertir, desenfoque gaussiano y enfoque): procesado en segundo plano y cancelable sobre una copia, vista previa en la capa con `PixelEditRecorder.Revert()` si se cancela.
6. Cerrar la fase: checklist en TESTING.md, métricas y commit `phase 2: image editor`.

## Métricas por fase

Medidas con `tools/measure.sh` (Release publicado, 5 s en reposo, mediana de 3 corridas) en el hardware de referencia. Objetivos: arranque < 2 s y RAM < 200 MB. **La RAM se mide en PSS**, en reposo, con la pantalla de inicio y sin documentos abiertos; el RSS se anota como referencia. Desde la fase 2 hay además una fila "con foto de 24 MP abierta" (no cuenta para el objetivo, sirve para seguir la evolución).

| Fase | Build | Ventana | RSS | PSS | Anónima | Librerías pesadas cargadas al arrancar |
|------|-------|---------|-----|-----|---------|----------------------------------------|
| 0 | Release sin publicar (JIT) | ~1,35 s | 175 MB | 87 MB | 50 MB | solo GL |
| 0 | publish con R2R (runtime del sistema) | ~0,75 s | 168 MB | 80 MB | 36 MB | solo GL |
| 1 | publish self-contained con R2R | ~0,83 s | 181 MB | 122 MB | 41 MB | solo GL |
| 1 | publish con R2R (runtime del sistema) | ~0,9 s | 180 MB | 96 MB | 41 MB | solo GL |
| 2a | publish self-contained con R2R, display aislado con GPU | ~0,72 s | 185 MB | **121 MB** | 42 MB | solo GL |
| 2a | ídem, **con foto de 24 MP abierta** | ~0,77 s | 397 MB | 331 MB | 242 MB | solo GL (sin Magick) |

Tiempos con 24 MP en la fase 2a (`dotnet run -c Release --project tools/Lienzo.Bench`, mediana): abrir un JPEG en 257 ms; componer todos los tiles en 22 ms; recomponer el área de un dab de 64 px en 2,3 ms; rotar 90° en 164 ms; redimensionar al 50 % con Lanczos en 2,5 s; exportar JPEG con q90 en 1,2 s.

Nota: desde la fase 2 `tools/measure.sh` mide en un display aislado (gamescope con la GPU real), no en la sesión de Mini. Las filas anteriores se midieron en la sesión real.

## Bloqueos

_Ninguno._

## Riesgos abiertos

- **Memoria en reposo:** 121 MB de PSS (objetivo < 200 MB). El RSS de referencia es de 185 MB, pero ~40 MB son el `libLLVM` del driver de Mesa compartido con otras apps.
- **Memoria con una foto grande:** ~330 MB de PSS con 24 MP (capa + caché de pantalla). Optimización posible: tiles como texturas (D-015).
- **FFmpeg en otras plataformas:** pendiente de decidir antes de la fase 4 (D-002).
- **Copia de buffers al guardar** imágenes grandes (D-011).

## Sin verificar

- **HEIC, AVIF real de cámara, RAW (DNG/CR2/NEF…) y PSD de Photoshop:** no hay archivos en `samples/local/`. AVIF y PSD se probaron con archivos generados por Magick/ffmpeg (tests), HEIC solo se puede leer (no hay codificador para generar uno) y RAW queda sin probar. Para probarlo, poner archivos en `samples/local/` (está en .gitignore).
- El editor raster en la GPU real se vio solo con `--render-info` y mediciones. Las capturas de la UI son de Xvfb (render por software).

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
