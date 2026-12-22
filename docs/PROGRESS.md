# Progreso — Lienzo

> Este archivo tiene que estar siempre al día. Una sesión nueva de Claude Code arranca leyendo `CLAUDE.md` y después este archivo.

## Fase actual

**Fase 5 — Video, parte 2 (audio y voz en off): en curso (5a, 5b, 5c, 5d y 5e hechas).** La fase 4 está confirmada por Mini (2026-12-20). Siguiente: 5f (grabación de voz en off). La 5e está pendiente de que Mini la pruebe a mano.

**Adaptación a Windows 11 hecha (2026-12-21, D-028):** compila sin warnings y pasan los 454 tests en Windows; la app todavía no se probó a mano ahí. Los cambios no se volvieron a compilar en Linux.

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

### Fase 4a — Video: modelo, importación, biblioteca y visor
- Core (`Lienzo.Core/Timeline`): `MediaTime` (ticks enteros, 705 600 000 por segundo) y `FrameRate` racional (D-021). Modelo `VideoDocument` con pistas de video y de audio y `Clip` inmutables (fuente, entrada, duración y posición). `TimelineEditor` con las operaciones puras (agregar, dividir, mover, recortar, borrar con y sin ripple, separar audio, puntos de imán) y `TimelineEditCommand` (undo exacto).
- `.lienzo` versión 3: la línea de tiempo completa en ticks, medios por ruta con sus propiedades. Los v1 y v2 abren (los clips viejos en segundos se descartan).
- Media: FFmpeg 8.1 LGPL incluido con la app (D-002, `tools/fetch-ffmpeg.sh`); decodificador con seek preciso (keyframe anterior + decodificar hacia adelante) probado con GOP largo y VFR; `PreviewPlayer` en su propio hilo (último seek gana, cuadros atrasados descartados y contados, caché de 160 MB), con reloj abstracto; `MediaAnalyzer` con miniaturas y datos en `~/.cache/lienzo/library`. VAAPI implementado pero no usable en Mint 22 (D-020).
- App: editor de video con biblioteca, visor (play/pausa, cuadro a cuadro, J/K/L, Inicio/Fin, resolución completa/1/2/1/4, estadísticas), importación de todo lo que decodifica FFmpeg (e imágenes como clips fijos), diálogo de volver a vincular.

### Fase 4b — Edición en la línea de tiempo
- Selección de clips (clic, Shift/Ctrl), arrastre con imán (8 px) entre pistas del mismo tipo, recorte desde los bordes con imán, dividir con S, Supr y Shift+Supr (ripple), "Separar audio", zoom (Ctrl+rueda, botones, ajustar) y miniaturas en los clips de video (`FilmstripBuilder`, una tira PNG por video en `~/.cache/lienzo/filmstrips`, generada en segundo plano).
- Las ediciones se calculan sin tocar el documento (`PlanMove`, `PlanTrim`): el arrastre muestra la vista previa y al soltar es un solo paso de undo.
- Tests: 393 en total, todos en verde.

### Fase 5a — Decodificación de audio a PCM
- Media: `IMediaBackend.OpenAudio` e `IAudioDecoder` (`AudioBlock`): PCM float32 entrelazado a 48 kHz estéreo (D-022). `FFmpegAudioDecoder` con `libswresample`; `ReadNext` secuencial y `ReadAt` exacto por muestra (retrocede al paquete anterior, decodifica hacia adelante y recorta o inserta silencio si el PTS salta; vacía el remuestreador al final). `MediaError.NoAudioStream` para archivos sin audio; `FormatInput.AudioInfo` comparte los datos del stream con `Probe`.
- Tests: 11 nuevos (`AudioDecodingTests`) con un patrón WAV f32 48 kHz que identifica cada muestra, un WAV 44,1 kHz para remuestreo y el AAC del clip de video. Total: 404 en verde.

### Fase 5c — Formas de onda
- `Lienzo.Media/Audio`: `Waveform` (picos mín/máx por bucket, 50 por segundo, 32–4096 buckets) y `WaveformBuilder` (D-024): decodifica en segundo plano, guarda la caché binaria en `~/.cache/lienzo/waveforms` con clave de ruta, tamaño, fecha y buckets, reutiliza la caché si es válida y devuelve null si el archivo falta o no tiene audio.
- App: `TimelineCanvas` dibuja la forma de onda en los clips de las pistas de audio (incluido el audio vinculado de un video) debajo del nombre; `VideoDocumentViewModel.WaveformOf` la construye en segundo plano la primera vez y la invalida al cambiar la ruta del medio (volver a vincular).
- Tests: 6 nuevos (`WaveformTests` con PCM sintético para picos exactos, caché y cancelación; `WaveformIntegrationTests` con el WAV de patrón, el WAV 44,1 kHz y el AAC del video; test de ViewModel para construcción en segundo plano, caché e invalidación al cambiar la ruta). Total: 428 en verde.

### Fase 5d — Motor de salida OpenAL y reloj maestro de audio
- `Lienzo.Media/Audio`: `IAudioOutput` y `OpenAlAudioOutput` (Silk.NET.OpenAL, D-025) con un contexto de 48 kHz, una fuente y buffers fijos; envía `AL_FORMAT_STEREO_FLOAT32` si está `AL_EXT_float32` y si no convierte a `STEREO16`; recorta a [-1, 1] justo antes de encolar. `AudioMixer.MixInto` escribe en un buffer reutilizable y `AudioTimeline` expone `Empty` y `HasAudio`.
- `Lienzo.Media/Playback`: `AudioPlaybackClock` implementa `IPlaybackClock` con un hilo dedicado ("Lienzo audio") y las constantes `BufferFrames = 1024`, `BufferCount = 4` y `PollIntervalMilliseconds = 5`. Deriva la posición de `AL_SAMPLE_OFFSET` con ticks exactos (14 700 por muestra a 1×, 29 400 por cuadro a 2×); suena a 1× y 2× (decimación entera), y a otras velocidades usa `SystemPlaybackClock` con audio en silencio. Los huecos se encolan como silencio; sin clips de audio no abre el dispositivo; si OpenAL falla cae al reloj del sistema y lo registra una vez. Cuenta y registra underruns, reiniciando desde la última muestra reproducida; pausa, seek, cambio de velocidad y cambio de timeline vacían la cola sin contar underrun. La UI lee un snapshot sin tocar OpenAL.
- App: `MediaServices.CreateAudioClock` y `CreatePlayer(clock)`; `AppServices` pasa `Settings.AudioOutputDevice`; `VideoDocumentViewModel` conecta la timeline al abrir, en `OnTimelineChanged` y al cambiar la ruta de un medio, y libera el reloj en `Close`.
- Tests: 12 nuevos (`AudioPlaybackClockTests` con salida falsa para reloj 1×/2×, cola de buffers, recorte, huecos, underrun, pausa/seek, velocidades, sin audio, fallo al abrir y cambios de timeline; `MixInto` en `AudioMixerTests`; humo de `OpenAlAudioOutput` con buffers en silencio en `OpenALTests`). Total: 440 en verde.

### Corrección de audio de la fase 5d (D-026)
- `FFmpegAudioDecoder`: caché del último bloque devuelto para servir pedidos secuenciales en bloques más chicos sin descartar el remanente ni forzar seeks; pre-roll de 1 s en `Seek` (busca antes del objetivo, decodifica y descarta) para AAC, MP3, Vorbis y Opus; ajuste de PTS por `AV_PKT_DATA_SKIP_SAMPLES` para que el arranque de MP3 coincida con ffmpeg.
- Comparado contra la referencia de ffmpeg: `ReadNext`, `ReadAt` 1024/2048 y `AudioMixer` 1024 dan diferencia máxima **0** con el AAC de OBS (10 s y 18 s); los seeks a límites de paquete y entre paquetes también coinciden.
- Tests: 8 nuevos (`AudioCompressedTests`) con AAC y MP3 reales generados por el `ffmpeg` del sistema y referencia `f32le`: `ReadAt` 1024/2048 vs secuencial y referencia, `AudioMixer` 1024 vs referencia y seeks arbitrarios vs la referencia desde esa posición. Total: 448 en verde.

### Fase 5b — Mezcla del timeline
- `Lienzo.Media/Audio`: `AudioFormat` (48 kHz estéreo float, D-022), `AudioTimeline` (copia inmutable de las pistas de audio: audibles según silenciar/solo, volumen de pista y clips con ruta, entrada en la fuente, volumen y fundidos) y `AudioMixer` (D-023): `Mix(startSample, frameCount)` puro por muestra, audio vinculado de videos a través de su clip en pista de audio, silenciar/solo, volumen por pista y por clip, fundidos lineales, suma sin recortar, decodificadores por clip con caché LRU y cierre; archivos faltantes o errores de decodificación dan silencio.
- Tests: 18 nuevos (`AudioMixerTests` con PCM sintético y `AudioMixerIntegrationTests` con el WAV de prueba real). Total: 422 en verde.

### Fase 5e — Controles de audio en la UI
- Cabecera de cada pista de **audio**: silenciar (M), solo (S) y volumen 0–200 %. Las pistas de video no llevan controles porque no suenan (el audio de un video vive en su clip de la pista de audio). La cabecera pasó de 112 a 168 px y la pista de audio de 42 a 52 px.
- Panel "Propiedades del clip" (debajo de la biblioteca): volumen 0–200 % y fundidos de entrada y salida en segundos (hasta la duración del clip). Con un clip de video seleccionado se edita su audio vinculado.
- Undo/redo en todo: silenciar y solo son un paso cada vez (`ToggleCommand`); los cambios seguidos de un mismo volumen o fundido se unen en uno (`SetPropertyCommand`). Textos en español e inglés.
- Durante la reproducción, los cambios de niveles se aplican sin reiniciar el audio (D-027).
- Tests: 6 nuevos (5 de ViewModel y 1 del reloj de audio). Total: 454 en verde.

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

### Fase 3b — Pluma, lápiz, texto, booleanas, importar y exportar
- Core: `PathEditing` (mover anclas y tiradores, suave/esquina, insertar con de Casteljau, borrar, nodo más cercano) y `CurveFitting` (Schneider) para el lápiz.
- Vector:
  - `BooleanOps`: unión, resta, intersección y exclusión con `SKPath.Op`, conservando las curvas.
  - `SvgImporter` y `SvgExporter` propios (D-019).
  - `VectorExport`: SVG, PDF (fuentes incrustadas) y PNG (@1x, @2x o escala libre, fondo transparente), todo con la opción de solo la selección. Opción "convertir texto en trazados".
- App:
  - Herramientas: pluma (P), selección directa (A), lápiz (N) con suavizado y texto (T, doble clic edita).
  - Menú Objeto → Operaciones booleanas y Convertir en trazado.
  - Archivo → Colocar archivo (SVG o imagen), Abrir SVG como imagen y Exportar con su diálogo. Abrir un `.svg` lo abre como ilustración editable.
  - La barra de opciones pasa a una segunda fila cuando no entra.
  - La lista de capas y objetos ahora es virtualizada: con 2000 objetos, 166 MB de PSS en lugar de 535 MB (D-019).
  - Los objetos importados reciben nombres localizados ("Rectángulo 1"), y el diálogo de texto muestra pt en ilustración.
- Tests: 323 en total, todos en verde.

## Siguiente paso exacto

Antes de seguir: en Linux, `git pull`, `./build.sh build` y `./build.sh test` (ver "Volver a verificar en Linux"), y en Windows la checklist "Windows 11" de `docs/TESTING.md`.

**Fase 5f/5g — Grabación de voz en off:** captura del micrófono con OpenAL (elegir dispositivo, armar pista, grabar desde el cabezal mientras se reproduce, WAV junto al proyecto, compensación de latencia) y su UI (cuenta regresiva opcional, medidor de nivel, silenciar las demás pistas); después, el cierre de la fase 5. Antes conviene que Mini pruebe la 5e con la checklist de `docs/TESTING.md`.

## Volver a verificar en Linux (tras D-028)

- `./build.sh build` sin warnings y `./build.sh test` con 454 en verde.
- Que la app siga cargando la `libopenal` del sistema (`Silk.NET.OpenAL.Soft.Native` solo se referencia al compilar en Windows).
- `./build.sh publish`: la carpeta no tiene que traer `libopenal.so`.
- Tests tocados: `AppPathsTests`, `SettingsStoreTests`, `LocalizationTests`, `FFmpegLibrariesTests`, `OpenALTests`, `VideoDocumentViewModelTests` y `AudioCompressedTests` (ahora admite menos de 1024 muestras de relleno final).
- La reproducción se ve igual: `PreviewPlayer` usa ahora `TimerResolution`, que fuera de Windows no hace nada.
- La fuente del código de tiempo y del panel de atajos se ve igual (`monospace` sigue primera).
- `git status` limpio después del pull (se agregó `.gitattributes`).

## Pendiente para la fase 7

- **Arrastre y desplazamiento con escenas vectoriales grandes** (pedido por Mini tras probar a mano): cachear lo estático y redibujar solo la selección.
- Recortar las librerías de FFmpeg (~140 MB) con una build propia.

## Build para probar a mano (fase 4)

Publish Release self-contained de la fase 4 en `publish/fase4/` (las anteriores siguen en `publish/fase3/` y `publish/fase2/`). Code no usa esas carpetas para sus builds.

```bash
/home/notminis/proyectos/lienzo/publish/fase4/lienzo
```

Se le puede pasar un video, audio, imagen, `.svg` o `.lienzo` como argumento.

## Build para probar a mano (fase 3)

Publish Release self-contained de la fase 3 en `publish/fase3/` (la de la fase 2 sigue en `publish/fase2/`). Code no usa esas carpetas para sus builds.

```bash
/home/notminis/proyectos/lienzo/publish/fase3/lienzo
```

Se le puede pasar un `.svg` o un `.lienzo` como argumento.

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

Fase 3, mismas condiciones: **120 MB de PSS en reposo** (RSS 187 MB, ventana en ~0,74 s). Con la escena de 2000 objetos abierta (`Lienzo.Bench --vector archivo.lienzo`), **166 MB de PSS** (RSS 236 MB); antes de virtualizar la lista de objetos eran 535 MB.

Escena de 2000 objetos (`dotnet run -c Release --project tools/Lienzo.Bench -- --vector`; 1366 × 768; medianas):

| Operación | GPU (UHD 620, OpenGL) | CPU (software) |
|-----------|----------------------|----------------|
| Grabar la escena después de una edición | 5 ms | 5 ms |
| Cuadro de zoom/desplazamiento al 60 % | 26 ms | 40 ms |
| Ídem al 100 % | 25 ms | 56 ms |
| Ídem al 400 % | 7 ms | 21 ms |
| Arrastrar 1 objeto, por movimiento | 35 ms | 53 ms |
| Arrastrar 200 objetos, por movimiento | 35 ms | 53 ms |
| Clic de selección | 0,6 ms | — |
| Marco sobre un cuarto de la mesa | 17 ms | — |

Con toda la escena a la vista se llega a ~30-40 cuadros por segundo; al acercar el zoom (menos objetos visibles), a más de 100.

Nota: desde la fase 2 `tools/measure.sh` mide en un display aislado (gamescope con la GPU real), no en la sesión de Mini. Las filas anteriores se midieron en la sesión real.

Fase 4, reproducción en tiempo real de un H.264 1080p a 30 fps (GOP 60, B-frames; generado con ffmpeg, 10 s por resolución, por software; `dotnet run -c Release --project tools/Lienzo.Bench -- --playback video.mp4 10`). El CPU es del proceso completo (decodificar + convertir a BGRA), sin el dibujo de la UI:

| Vista previa | Cuadros mostrados | Perdidos | Decodificación media / peor | CPU (% de un núcleo) |
|--------------|------|----------|------------------|-----|
| Completa (1920×1080) | 294 | 6 (2,0 %) | 10,3 ms / 104 ms | 77 % |
| 1/2 (960×540) | 300 | 0 | 8,1 ms / 19 ms | 68 % |
| 1/4 (480×270) | 300 | 0 | 5,1 ms / 9 ms | 71 % |

Los 6 cuadros perdidos a resolución completa son del arranque de la reproducción (el peor tiempo, 104 ms). Es un video sintético (`testsrc2`); con videos reales de celular los tiempos pueden variar. Memoria con la fase 4 (`publish/fase4`, display aislado con GPU): **123 MB de PSS en reposo** (RSS 186 MB, ventana en ~0,83 s); con el video de 1080p abierto, 289 MB de PSS. El publish pesa 309 MB (140 MB son las librerías de FFmpeg, D-002).

## Windows: sin verificar

- La app abierta y usada a mano: ventana, GPU, diálogos, arrastrar y soltar, audio audible y sincronía, micrófonos, `--render-info` (es un ejecutable sin consola: probarlo con `| Out-String`).
- Arranque y memoria (no hay `measure.sh` para Windows).
- `fetch-ffmpeg.ps1` y `build.ps1` con Windows PowerShell 5.1 (se corrieron con PowerShell 7).

## Bloqueos

_Ninguno._

## Riesgos abiertos

- **Memoria en reposo:** 121 MB de PSS (objetivo < 200 MB). El RSS de referencia es de 185 MB, pero ~40 MB son el `libLLVM` del driver de Mesa compartido con otras apps.
- **Memoria con una foto grande:** ~250 MB de PSS con 24 MP y una capa, y ~545 MB con 3 capas (desglose en D-017). Con varias capas visibles, la caché de composición sigue costando una copia de la imagen; componer en la GPU queda para la fase 7. Mientras un diálogo de ajuste está abierto se suma una copia de la región (96 MB para 24 MP), que se libera al cerrarlo; un trazo de pincel suma una máscara de 1 byte por píxel (24 MB) mientras dura.
- **FFmpeg en otras plataformas:** decidido (D-002: librerías LGPL 8.1 incluidas). El script de Windows y Fedora no se probaron. Las librerías suman ~140 MB al paquete.
- **Archivos en uso en Windows:** mientras el proyecto está abierto, los medios no se pueden mover ni borrar desde el Explorador (D-028). Para "volver a vincular" primero hay que cerrar la pestaña.
- **VAAPI en la preview:** no usable en Mint 22 con las librerías incluidas (necesita libva ≥ 2.21, hay 2.20; D-020). El camino de código existe pero no está verificado.
- **Copia de buffers al guardar** imágenes grandes (D-011).

## Sin verificar

- **HEIC, AVIF real de cámara, RAW (DNG/CR2/NEF…) y PSD de Photoshop:** no hay archivos en `samples/local/`. AVIF y PSD se probaron con archivos generados por Magick/ffmpeg (tests), HEIC solo se puede leer (no hay codificador para generar uno) y RAW queda sin probar. Para probarlo, poner archivos en `samples/local/` (está en .gitignore).
- El editor raster en la GPU real se vio solo con `--render-info` y mediciones. Las capturas de la UI son de Xvfb (render por software).
- **Herramientas, comprobadas por Code en Xvfb:** pincel, selección rectangular con contorno punteado, bote dentro de la selección, recorte con marco y Enter, rectángulo, texto con el diálogo, Tono y saturación con vista previa en vivo y Cancelar que restaura, y las teclas de herramienta con el foco fuera del lienzo. **Sin verificar visualmente** (tienen tests de ViewModel o de motor): selección elíptica y lazo en pantalla, mover con vista previa, cuentagotas, el desplegable del `ColorPicker`, el resto de los ajustes y la sensación de fluidez del pincel con el mouse real (el número medido es de 3 ms por movimiento).
- El diálogo de texto y los de ajustes, con un gestor de ventanas real: en Xvfb no hay gestor y el teclado va a la ventana que está bajo el puntero.

- **Arrastrar y soltar** desde el gestor de archivos: está implementado, pero Code no pudo simular un arrastre real. Sí verificó la apertura por línea de comandos, que usa el mismo camino de código.
- **Selector de archivos para abrir** (Ctrl+O): no se probó en vivo; sí el de guardar, que es el mismo portal de GTK.
- Diálogos de nueva ilustración y nuevo proyecto de video, "Descartar todos" en la recuperación, dos instancias abiertas a la vez y el aviso de ajustes dañados en la UI. Todo eso tiene tests de ViewModel o de Core, pero no se probó visualmente.
- Fedora: nada probado. Windows 11: ver "Windows: sin verificar".
- La lectura real de RAW (DNG/CR2/NEF) y HEIC/AVIF con archivos reales (fase 2).
- La captura del micrófono con OpenAL (solo se listan los dispositivos; la grabación es de la fase 5).

- **Fase 3a, comprobado por Code en Xvfb:**
  - Crear una ilustración.
  - Dibujar un rectángulo, una línea, una estrella y una elipse.
  - Seleccionar, mover, escalar desde una esquina y rotar.
  - Ctrl+A y Ctrl+G, y renombrar el grupo en el árbol.
  - Recuperar la ilustración después de un cierre forzado.

  **Sin verificar visualmente** (tienen tests de ViewModel): marco de selección, ajuste a objetos con guías, degradados en el panel, alinear y distribuir desde la barra, candado y ojo del árbol.

- **Fase 3b, comprobado por Code en Xvfb:** pluma con curva y Enter; lápiz que cierra un círculo; resta booleana (conserva la curva, un paso de undo); selección directa que mueve un nodo; texto con su diálogo (las teclas no cambian de herramienta); diálogo de exportar SVG/PNG; abrir un SVG con CSS, degradado y texto; recuperar tras un cierre forzado; la lista de 2000 objetos (expandir grupos, clic y Ctrl+clic, seguir la selección del lienzo).

  **Sin verificar visualmente** (tienen tests): convertir nodos con Alt, insertar nodos con doble clic, Retroceso en la pluma, editar un texto con doble clic, las otras tres booleanas, Convertir en trazado, Colocar archivo, el selector de archivos al exportar y abrir los archivos exportados en Inkscape o un navegador. Los tiempos con GPU son del benchmark; con el mouse real en la app no se midieron (gamescope no acepta entrada de xdotool).

- **Fase 4b, comprobado por Code en Xvfb:** dividir con S, arrastrar un clip con su audio, recortar un borde, Shift+Supr, selección con borde amarillo y miniaturas en el clip. **Sin verificar visualmente** (tienen tests de ViewModel y de Core): arrastrar entre pistas de video, imán en pantalla, selección múltiple, el zoom con Ctrl+rueda, "Separar audio" y los botones de la barra con la ventana angosta.
- **Fase 5a:** decodificación probada con WAV, AAC y MP3 generados con el `ffmpeg` del sistema; **sin verificar** en Windows y Fedora ni con formatos exóticos (FLAC, OGG, audio de contenedores con PTS irregulares).
- **Fase 5b:** mezcla probada con PCM sintético, con el WAV de prueba real y con AAC/MP3 reales (D-026); **sin verificar** con audio real de música/video en varios formatos ni la escucha real en la notebook.
- **Fase 5c:** picos y caché probados con PCM sintético, WAV de patrón, WAV 44,1 kHz y AAC; **sin verificar visualmente** el dibujo de la forma de onda en `TimelineCanvas` (tiene test de ViewModel y compila, no se capturó en Xvfb) ni la invalidación a través del diálogo de volver a vincular (se probó cambiando la ruta del medio, que es lo que hace el diálogo).
- **Fase 5d:** motor y reloj probados con salida falsa y `OpenAlAudioOutput` pasó un test de humo con OpenAL Soft (contexto 48 kHz, buffers en silencio, `Play`, `SampleOffset` y cola); **sin verificar** la escucha real, la latencia, la sincronía audio/video y los underruns con audio real en la notebook, ni la elección de dispositivo en Ajustes, ni Windows/Fedora.
- **Fase 5e:** comprobado por Code en Xvfb (con `ALSOFT_DRIVERS=null`, sin sonido): cabeceras alineadas, panel del clip, escribir un fundido, arrastrar los dos sliders, silenciar durante la reproducción y Ctrl+Z. **Sin verificar:** la escucha real de cada control (latencia de unos 85 ms esperada), solo con varias pistas en pantalla, el tema claro, la interfaz en inglés y los controles con más pistas de las que entran en los 260 px de la línea de tiempo (no hay desplazamiento vertical).
- **Fase 4a, comprobado por Code en Xvfb:** abrir un mp4 desde la línea de comandos (proyecto, biblioteca con miniatura y datos, clip de video con su audio), clic en la línea de tiempo que mueve el cabezal y reproducción con Espacio (61 cuadros, 0 perdidos en software). **Sin verificar visualmente** (tienen tests de ViewModel o de motor): el diálogo de volver a vincular, importar imágenes y audio, J/K/L, cambiar la resolución de la vista previa, arrastrar y soltar, y todo en Windows y Fedora. El texto de estadísticas del visor se corta un poco en ventanas angostas.

## Historial de fases

| Fase | Estado | Commit | Notas |
|------|--------|--------|-------|
| 0 — Entorno y esqueleto | hecha (2026-12-19) | ver `git log --grep "phase 0"` | 29 tests; ventana vacía en 1,55 s y unos 180 MB |
| 1 — Base | hecha (2026-12-19) | ver `git log --grep "phase 1"` | 127 tests; ventana en ~0,83 s; ~181 MB de RSS |
| 2 — Editor de imagen | hecha (2026-12-19) | ver `git log --grep "phase 2"` | 241 tests; pincel de 3 ms por movimiento con 24 MP; 123 MB de PSS en reposo |
| 3 — Ilustración vectorial | hecha (2026-12-19) | ver `git log --grep "phase 3"` | 323 tests; 2000 objetos a ~35 ms por cuadro en la GPU; 120 MB de PSS en reposo |
| 4a — Video: modelo, importación, biblioteca y visor | hecha (2026-12-19) | ver `git log --grep "phase 4a"` | 384 tests; FFmpeg 8.1 LGPL incluido (D-002); VAAPI no usable en Mint 22 (D-020) |
| 4b — Video: edición en la línea de tiempo | hecha (2026-12-19) | ver `git log --grep "phase 4:"` | 393 tests; mover, recortar, dividir, borrar, separar audio, zoom y miniaturas |
| 5a — Audio: decodificación a PCM | hecha (2026-12-20) | ver `git log --grep "phase 5a"` | 404 tests; PCM float32 48 kHz estéreo con libswresample y seek exacto por muestra |
| 5b — Audio: mezcla del timeline | hecha (2026-12-20) | ver `git log --grep "phase 5b"` | 422 tests; `AudioTimeline` + `AudioMixer` con mute/solo, volumen y fundidos |
| 5c — Audio: formas de onda y caché | hecha (2026-12-20) | ver `git log --grep "phase 5c"` | 428 tests; `WaveformBuilder`, caché binaria en `~/.cache/lienzo/waveforms` y dibujo en la línea de tiempo |
| 5d — Audio: motor OpenAL y reloj maestro | hecha (2026-12-20) | ver `git log --grep "phase 5d"` | 448 tests; `AudioPlaybackClock` + `OpenAlAudioOutput` con buffers 1024×4, reloj por `AL_SAMPLE_OFFSET`, underruns contados; corrección de `ReadAt`/seek (D-026) con AAC/MP3 reales |
| 5e — Audio: controles en la UI | hecha (2026-12-21) | ver `git log --grep "phase 5e"` | 454 tests; silenciar/solo/volumen por pista, volumen y fundidos por clip |
| 5 — Video, parte 2 (audio y voz en off) | en curso | — | |
| 6 — Exportación de video | pendiente | — | |
| 7 — Pulido y empaquetado | pendiente | — | |
