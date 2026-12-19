# Progreso — Lienzo

> Este archivo tiene que estar siempre al día. Una sesión nueva de Claude Code arranca leyendo `CLAUDE.md` y después este archivo.

## Fase actual

**Fase 3 — Ilustración vectorial: en curso.** La parte 3a está cerrada (commit `phase 3a: ...`); sigue la 3b. Al cerrar la 3b, frenar con un resumen y **no empezar la fase 4 sin la confirmación de Mini**.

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

### Fase 2b — Herramientas y ajustes
- Core: `RasterSelection` (máscara de 8 bits con bordes suavizados + contorno SVG) y `SetSelectionCommand`; `PixelEditCommand.FromRegion` (undo de una región a partir de su copia previa, sin duplicarla).
- Imaging:
  - `Selections` (rectángulo, elipse y lazo; sumar, restar, intersecar, invertir y desplazar con las booleanas de `SKPath`).
  - `PaintStroke`: pincel, borrador, formas, texto y relleno sobre una máscara de trazo (máximo de los dabs, opacidad como tope). Lee el "antes" de los tiles del `PixelEditRecorder`, así que solo copia tiles tocados.
  - `RasterOps`: relleno por inundación (tolerancia y contiguo), cuentagotas sobre la composición, mover lo seleccionado y borrar la selección.
  - `Adjustments`: brillo/contraste, tono/saturación/luminosidad, exposición (+ gamma), niveles, escala de grises, invertir, desenfoque gaussiano y enfoque (máscara de enfoque), por franjas en paralelo, cancelables y respetando la selección.
- App:
  - Barra de herramientas a la izquierda (11 herramientas, con tecla cada una), barra de opciones arriba según la herramienta, colores frontal y de fondo con `ColorPicker` (X intercambia, D restablece).
  - Herramientas: mover (con vista previa en vivo de la capa; flechas 1 px, Shift 10 px), selecciones (Shift suma, Alt resta), pincel y borrador (tamaño, dureza y opacidad; `[` y `]` cambian el tamaño; Shift+clic traza una recta), bote, cuentagotas (clic derecho para el color de fondo), texto (diálogo con fuente, tamaño, negrita, cursiva y color), recorte (libre, original, 1:1, 4:3, 3:2 y 16:9; Enter o doble clic aplica y Esc cancela) y formas (rectángulo, elipse y línea; relleno o contorno; Shift para cuadrado o 45°).
  - Editar: seleccionar todo (Ctrl+A), deseleccionar (Ctrl+D), invertir selección (Ctrl+Shift+I) y borrar el contenido (Supr). Imagen → Ajustes con diálogo de sliders, vista previa en vivo que se recalcula en segundo plano, "Restablecer" y "Cancelar" que restaura.
  - Las teclas de herramienta también funcionan cuando el foco está en un panel (no en campos de texto).
  - Panel de atajos (F1) con un grupo nuevo de teclas del lienzo.
- Tests: 241 en total, todos en verde.

### Fase 3a — Escena vectorial, formas, selección y organización
- Core (`Lienzo.Core/Vector`):
  - `Matrix2D`, `Point2` y `Rect2`.
  - Geometrías inmutables: rectángulo con esquinas redondeadas, elipse, línea, polígono/estrella, trazado Bézier, texto e imagen.
  - Pinturas (sólida, degradado lineal y radial), trazo (color, grosor, guiones, extremo, unión) y opacidad.
  - Nodos con su propia matriz: mover, escalar y rotar nunca tocan la geometría. Hay grupos y capas.
  - Comandos de escena: cada arrastre es un solo paso de undo.
  - Formato `.lienzo` v2: guarda la escena editable completa y las imágenes en `images/`.
- Vector:
  - Conversión a `SKPath` y desde él, con las curvas conservadas.
  - Renderer a `SKPicture` y consultas de selección: la tolerancia en píxeles de pantalla no cambia con el zoom, y se respetan el trazo y los objetos sin relleno.
  - Ajuste a la grilla y a objetos, alinear y distribuir.
- App:
  - `VectorCanvas` comparte con el raster la base de zoom y desplazamiento (`ZoomPanCanvas`).
  - Herramientas V, M, L, U, Y.
  - Selección por clic, por marco y con Shift; tiradores de escalar y rotar; Alt+arrastrar duplica; flechas mueven; Esc cancela el arrastre.
  - Menú Objeto: agrupar (Ctrl+G), desagrupar, orden en Z con Ctrl+[ y Ctrl+], alinear/distribuir y capas.
  - Panel de propiedades y árbol de capas y objetos (renombrar, ojo, candado).
- Corrección: `KeyRouting.IsEditable` entraba en un bucle infinito al escribir en ciertos campos de texto, porque mezclaba la cadena visual con la lógica. Ahora Ctrl+A, Ctrl+Z, Ctrl+Y y Supr también quedan en el campo de texto.
- Tests: 278 en total, todos en verde.

## Siguiente paso exacto

**Fase 3b**, en este orden:
1. Pluma Bézier (P) y selección directa (A): agregar, mover y convertir nodos, y tiradores. Cada arrastre es un solo paso de undo.
2. Lápiz (N) con suavizado.
3. Texto (T). `TextGeometry` ya existe en el modelo y en el renderer.
4. Booleanas con `SKPath.Op` a través de `PathConversion`, con tests sobre curvas.
5. Importar SVG, abrir un `.svg` en el editor vectorial y colocar imágenes raster.
6. Exportar SVG, PDF y PNG, reemplazando el comando de exportar provisorio de `VectorDocumentViewModel`. Agregar los tests de ida y vuelta de SVG.
7. Benchmark con 2000 objetos, verificación de UI en el display aislado, documentación, commit `phase 3: vector illustration` y resumen.

## Build para probar a mano (fase 2)

Publish Release self-contained de la fase 2, con los ajustes previos a la fase 3 (teclas en campos editables, foco al lienzo, D-017), en `publish/fase2/`. Esa carpeta es solo para que Mini la pruebe; Code no la usa para sus builds. Para lanzarlo:

```bash
/home/notminis/proyectos/lienzo/publish/fase2/lienzo
```

Para abrir directamente una imagen, se le pasa la ruta como argumento: `publish/fase2/lienzo foto.jpg`.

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
| 2 | publish self-contained con R2R, display aislado con GPU | ~0,77 s | 187 MB | **123 MB** | 42 MB | solo GL |
| 2 | ídem, **con foto de 24 MP abierta** | ~0,75 s | 408 MB | 342 MB | 250 MB | solo GL (sin Magick) |
| 2 (ajuste, D-017) | publish self-contained con R2R, display aislado con GPU | ~0,95 s | 183 MB | **120 MB** | 42 MB | solo GL |
| 2 (ajuste, D-017) | ídem, **con foto de 24 MP abierta** (tiles compartidos con la capa) | ~1,0 s | 317 MB | 252 MB | 162 MB | solo GL (sin Magick) |
| 2 (ajuste, D-017) | ídem, **24 MP y 3 capas** (`.lienzo` de `Lienzo.Bench --three-layers`) | ~1,0 s | 611 MB | 545 MB | 451 MB | solo GL |

Tiempos de la fase 2 con 24 MP, en el hardware de referencia (mediana): pincel de 64 px, **3,1 ms por movimiento del puntero** incluyendo pintar y recomponer los tiles (p95 3,4 ms, máximo 11 ms); pincel suave de 300 px, 3,8 ms por movimiento; ajustes sobre toda la capa de 24 MP: brillo/contraste 142 ms, tono/saturación 202 ms, niveles 126 ms, desenfoque gaussiano (radio 8) 114 ms y enfoque 100 ms. La vista previa en vivo cancela el cálculo anterior cuando el slider se mueve, así que la UI no espera esos tiempos.

Tiempos con 24 MP en la fase 2a (`dotnet run -c Release --project tools/Lienzo.Bench`, mediana): abrir un JPEG en 257 ms; componer todos los tiles en 22 ms; recomponer el área de un dab de 64 px en 2,3 ms; rotar 90° en 164 ms; redimensionar al 50 % con Lanczos en 2,5 s; exportar JPEG con q90 en 1,2 s.

Nota: desde la fase 2 `tools/measure.sh` mide en un display aislado (gamescope con la GPU real), no en la sesión de Mini. Las filas anteriores se midieron en la sesión real.

## Bloqueos

_Ninguno._

## Riesgos abiertos

- **Memoria en reposo:** 121 MB de PSS (objetivo < 200 MB). El RSS de referencia es de 185 MB, pero ~40 MB son el `libLLVM` del driver de Mesa compartido con otras apps.
- **Memoria con una foto grande:** ~250 MB de PSS con 24 MP y una capa, y ~545 MB con 3 capas (desglose en D-017). Con varias capas visibles, la caché de composición sigue costando una copia de la imagen; componer en la GPU queda para la fase 7. Mientras un diálogo de ajuste está abierto se suma una copia de la región (96 MB para 24 MP), que se libera al cerrarlo; un trazo de pincel suma una máscara de 1 byte por píxel (24 MB) mientras dura.
- **FFmpeg en otras plataformas:** pendiente de decidir antes de la fase 4 (D-002).
- **Copia de buffers al guardar** imágenes grandes (D-011).

## Sin verificar

- **HEIC, AVIF real de cámara, RAW (DNG/CR2/NEF…) y PSD de Photoshop:** no hay archivos en `samples/local/`. AVIF y PSD se probaron con archivos generados por Magick/ffmpeg (tests), HEIC solo se puede leer (no hay codificador para generar uno) y RAW queda sin probar. Para probarlo, poner archivos en `samples/local/` (está en .gitignore).
- El editor raster en la GPU real se vio solo con `--render-info` y mediciones. Las capturas de la UI son de Xvfb (render por software).
- **Herramientas, comprobadas por Code en Xvfb:** pincel, selección rectangular con contorno punteado, bote dentro de la selección, recorte con marco y Enter, rectángulo, texto con el diálogo, Tono y saturación con vista previa en vivo y Cancelar que restaura, y las teclas de herramienta con el foco fuera del lienzo. **Sin verificar visualmente** (tienen tests de ViewModel o de motor): selección elíptica y lazo en pantalla, mover con vista previa, cuentagotas, el desplegable del `ColorPicker`, el resto de los ajustes y la sensación de fluidez del pincel con el mouse real (el número medido es de 3 ms por movimiento).
- El diálogo de texto y los de ajustes, con un gestor de ventanas real: en Xvfb no hay gestor y el teclado va a la ventana que está bajo el puntero.

- **Arrastrar y soltar** desde el gestor de archivos: está implementado, pero Code no pudo simular un arrastre real. Sí verificó la apertura por línea de comandos, que usa el mismo camino de código.
- **Selector de archivos para abrir** (Ctrl+O): no se probó en vivo; sí el de guardar, que es el mismo portal de GTK.
- Diálogos de nueva ilustración y nuevo proyecto de video, "Descartar todos" en la recuperación, dos instancias abiertas a la vez y el aviso de ajustes dañados en la UI. Todo eso tiene tests de ViewModel o de Core, pero no se probó visualmente.
- Windows 11 y Fedora: nada probado.
- La lectura real de RAW (DNG/CR2/NEF) y HEIC/AVIF con archivos reales (fase 2).
- La captura del micrófono con OpenAL (solo se listan los dispositivos; la grabación es de la fase 5).

- **Fase 3a, comprobado por Code en Xvfb:**
  - Crear una ilustración.
  - Dibujar un rectángulo, una línea, una estrella y una elipse.
  - Seleccionar, mover, escalar desde una esquina y rotar.
  - Ctrl+A y Ctrl+G, y renombrar el grupo en el árbol.
  - Recuperar la ilustración después de un cierre forzado.

  **Sin verificar visualmente** (tienen tests de ViewModel): marco de selección, ajuste a objetos con guías, degradados en el panel, alinear y distribuir desde la barra, candado y ojo del árbol.

## Historial de fases

| Fase | Estado | Commit | Notas |
|------|--------|--------|-------|
| 0 — Entorno y esqueleto | hecha (2026-12-19) | ver `git log --grep "phase 0"` | 29 tests; ventana vacía en 1,55 s y unos 180 MB |
| 1 — Base | hecha (2026-12-19) | ver `git log --grep "phase 1"` | 127 tests; ventana en ~0,83 s; ~181 MB de RSS |
| 2 — Editor de imagen | hecha (2026-12-19) | ver `git log --grep "phase 2"` | 241 tests; pincel de 3 ms por movimiento con 24 MP; 123 MB de PSS en reposo |
| 3 — Ilustración vectorial | 3a hecha (2026-12-19) | ver `git log --grep "phase 3a"` | 278 tests |
| 4 — Video, parte 1 | pendiente | — | |
| 5 — Video, parte 2 (audio y voz en off) | pendiente | — | |
| 6 — Exportación de video | pendiente | — | |
| 7 — Pulido y empaquetado | pendiente | — | |
