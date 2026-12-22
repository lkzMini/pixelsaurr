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

## D-002 — Dos vías para FFmpeg: librerías LGPL incluidas para la preview, ejecutable del sistema para exportar

- **Fecha:** 2026-12-19 (abierta en la fase 0; **cerrada antes de la fase 4**)
- **Decisión:**
  - **Preview y decodificación:** librerías compartidas **LGPL** de FFmpeg, de una versión fija, **incluidas con la app** y cargadas desde `<carpeta de la app>/ffmpeg`, nunca desde el sistema. Bindings: FFmpeg.AutoGen de la misma versión.
    - Versión fijada: **FFmpeg 8.1** (BtbN FFmpeg-Builds, release `autobuild-2026-11-30-12-45`; `ffmpeg-n8.1.3-1018-g945159fc5b-<plataforma>-lgpl-shared-8.1`) con **FFmpeg.AutoGen 8.1.0**.
    - Linux: `libavcodec.so.62`, `libavformat.so.62`, `libavutil.so.60`, `libswscale.so.9`, `libswresample.so.6`. Windows: las DLL equivalentes de la build `win64`.
    - Se obtienen con `tools/fetch-ffmpeg.sh` (Linux) o `tools/fetch-ffmpeg.ps1` (Windows), que descargan el archivo fijado, **verifican el SHA-256** y copian las librerías a `third_party/ffmpeg/<plataforma>` (ignorada por git: no se versionan binarios). El `.csproj` de `Lienzo.Media` las copia a `ffmpeg/` junto al ejecutable.
    - SHA-256 Linux `179ac9ed630bb93420b17fd21a4c790cf32e10e6a171ea40decff096d103f727` (verificado descargando); Windows `ee25bbe9f737686b2184ff119cada3f3db3371e73d9a5839c63feaee84537d4e` (tomado del digest de GitHub; el script de Windows **no se corrió**).
  - **Exportación:** el ejecutable `ffmpeg` del sistema, o el que se elija en Ajustes, lanzado como proceso con un `filter_complex` generado desde el timeline y el progreso por `-progress pipe:1`.
- **Por qué:**
  - FFmpeg.AutoGen ata el código a una versión mayor; con una versión incluida, Mint, Fedora y Windows ejecutan **el mismo código y las mismas librerías**.
  - La preview necesita acceso cuadro a cuadro con poca latencia; el CLI es lo más robusto para códecs y aceleración por hardware al exportar, y separa sus fallos de los de la app.
- **Por qué la licencia GPL del `ffmpeg` de exportación no afecta a Lienzo:**
  - Se lanza como **proceso independiente**, comunicándose por argumentos y pipes. No se enlaza ni se redistribuye con la app: es el del usuario (o el que él elija).
  - Lo único enlazado por Lienzo son las librerías **LGPL** (sin `--enable-gpl`, sin libx264/libx265), de forma dinámica y reemplazables por el usuario.
  - Obligaciones de la LGPL al redistribuir: incluir `LICENSE.txt` y el aviso de que se usa FFmpeg (lo copia el script junto a las `.so`), y ofrecer el código fuente de esa build (BtbN publica el commit exacto: `n8.1.3-1018-g945159fc5b`).
  - Consecuencia: la build LGPL **no trae libx264/libx265**, pero no se usa para codificar; para exportar H.264 hace falta el `ffmpeg` del sistema.
- **Descartado:**
  - Depender del FFmpeg del sistema (6.1 en Mint, 7+ en Fedora, nada en Windows): obliga a un backend por versión.
  - FFmpeg 7.1: BtbN ya no la publica (solo 8.1 y 9.1).
  - LibVLCSharp (mal control cuadro a cuadro) y GStreamer (pesado en Windows).
  - Exportar con las librerías: mucho más código y más fallas posibles.
- **Costo:** las librerías pesan unos **140 MB** (libavcodec 95 MB). Recortar (build propia con solo los códecs necesarios) queda para la fase 7.
- **Verificado:** carga y versión en tests (`FFmpegLibrariesTests`), decodificación H.264/VP9/audio/imágenes, seeks exactos con GOP largo y VFR. **Sin verificar:** Windows y Fedora.

## D-020 — VAAPI en la preview: solo si libva del sistema es suficientemente nueva

- **Fecha:** 2026-12-19
- **Hallazgo:** las librerías de BtbN llaman a libva a través de trampolines (implib-gen). Si falta un símbolo, el proceso **aborta entero** (`Assertion in generated code`; no es una excepción capturable). Esta build necesita `vaMapBuffer2` (libva ≥ 2.21) y **Mint 22 trae libva 2.20**, así que VAAPI **no se puede usar** con las librerías incluidas en Mint 22.
- **Decisión:**
  - `FFmpegLibraries.IsVaapiUsable` comprueba con `NativeLibrary` que `libva.so.2` exporte `vaMapBuffer2`, que exista `/dev/dri` y que esté libva-drm; si no, se decodifica por software (sin error visible).
  - La opción `PreviewHardwareDecoding` queda en `false` por defecto.
  - El camino VAAPI (dispositivo, `get_format`, `av_hwframe_transfer_data`) está implementado, pero **no se pudo comprobar en ninguna máquina**.
- **Descartado:** compilar FFmpeg propio contra libva 2.20 (mantener un build propio); intentar variantes hasta que arranque (la causa raíz ya está identificada).
- **Impacto:** en el hardware de referencia la preview es por software; las métricas de la fase 4 lo reflejan. La **exportación** por VAAPI no se ve afectada (usa el `ffmpeg` del sistema).

## D-021 — Tiempo exacto y timeline inmutable

- **Fecha:** 2026-12-19
- **Decisión:**
  - Todo el modelo usa `MediaTime(long Ticks)` con **705 600 000 ticks por segundo**, divisible por 24/25/30/48/50/60, sus variantes 1000/1001 y por 44,1/48 kHz. Nunca `double` de segundos. `FrameRate(Num, Den)` es racional; las conversiones usan `Int128`.
  - Cortar y recortar se ajustan a un cuadro exacto.
  - Los `Clip` son `record` inmutables; cada edición reemplaza el `ImmutableArray<Clip>` de las pistas afectadas (`TimelineEdit`), y el undo intercambia el antes y el después.
  - El visor sigue un `IPlaybackClock` abstracto (hoy el reloj del sistema; en la fase 5 el audio será el reloj maestro sin reescribir el visor).
  - Decodificación fuera del hilo de UI, con caché de cuadros acotada por bytes (160 MB), cancelación del último seek pendiente y descarte de cuadros atrasados (contados).
- **Por qué:** con `double`, cortes repetidos acumulan error; los ticks enteros lo evitan (test de 200 cortes aleatorios en 4 velocidades de cuadro, sin deriva).
- **Seek preciso:** se retrocede al keyframe anterior y se decodifica hacia adelante (continúa en secuencia si el destino está a menos de 3 s). Tests con GOP largo y VFR generados con ffmpeg.
- **Descartado:** segundos `double`, tiempo en cuadros enteros (no sirve para audio ni VFR).

## D-022 — Audio decodificado a 48 kHz estéreo float32, por muestra

- **Fecha:** 2026-12-20
- **Decisión:**
  - `IAudioDecoder` (implementado por `FFmpegAudioDecoder` con `libswresample`) entrega siempre PCM entrelazado **float32, 48 kHz, 2 canales**, sin importar la tasa o los canales de origen.
  - `ReadAt(position)` devuelve un bloque que empieza exactamente en la muestra que contiene `position` (redondeo hacia abajo): retrocede al paquete anterior, decodifica hacia adelante y descarta las muestras previas. Llamadas consecutivas cubren el stream sin huecos ni solapamientos. Si el PTS salta o empieza negativo (priming), recorta o inserta silencio para alinear el tiempo 0.
  - El remuestreador se vacía al final del stream para no perder las últimas muestras.
- **Por qué:** 48 kHz es la tasa del proyecto (`VideoSettings.SampleRate`) y divide exacto en ticks (14 700 ticks por muestra); float evita cuantizar en la mezcla y en los fundidos (la conversión a 16 bits, si hace falta, va a la salida); el contrato por muestra simplifica el mezclador de la fase 5b.
- **Descartado:** entregar la tasa nativa de cada archivo (obligaría a remuestrear en cada clip al mezclar), 16 bits (pierde rango dinámico en la mezcla), bloques alineados solo por PTS sin recorte por muestra (huecos o solapamientos de una muestra).

## D-023 — Mezcla de audio: pistas de audio, solo/silencio, fundidos lineales y float sin recortar

- **Fecha:** 2026-12-20
- **Decisión:**
  - `AudioTimeline` es una copia inmutable de las pistas de audio (se construye en el hilo de UI, como `PreviewTimeline`). `AudioMixer` mezcla bloques de 48 kHz estéreo float pedidos por **índice de muestra** (`Mix(startSample, frameCount)`), sin leer el documento.
  - El sonido sale **solo de los clips de pistas de audio**: el audio vinculado de un video es un clip en una pista de audio y, después de "Separar audio", sigue ahí una sola vez. El clip de video nunca suma audio por su cuenta, así que no hay doble sonido.
  - **Silenciar / solo:** una pista de audio suena si no está silenciada y, cuando hay alguna pista en solo, si está en solo. Silenciar gana sobre solo. Los volúmenes de pista y de clip se multiplican (lineales; un valor negativo equivale a 0).
  - **Fundidos:** entrada de 0 a 1 a lo largo de `FadeIn` y salida de 1 a 0 a lo largo de `FadeOut`, por muestra; si se superponen se multiplican y si duran más que el clip se recortan a su duración.
  - **Sin recorte en la mezcla:** se suma en float y se conserva el headroom; la conversión/limitación a la salida queda para el motor OpenAL (5d).
  - Cada clip ocupa las muestras más cercanas a sus tiempos de timeline y la muestra de origen se mapea 1:1 a 48 kHz.
  - Los decodificadores se abren por clip, se reutilizan y se cierran por LRU (16 por defecto). Un archivo faltante o un error de decodificación aporta silencio sin cortar la mezcla.
- **Por qué:** el modelo ya guarda el audio de un video como clip vinculado en una pista de audio; mezclar ambos duplicaría el sonido tras separar. El contrato por muestra hace que el reloj de audio (5d) pida bloques contiguos sin huecos.
- **Descartado:** mezclar también el clip de video (doble audio), recortar a [-1, 1] por bloque (pierde rango en mezclas con varias pistas), reabrir decodificadores en cada bloque.

## D-024 — Formas de onda: picos mín/máx por bucket, caché binaria y dibujo muestreado por píxel

- **Fecha:** 2026-12-20
- **Decisión:**
  - `WaveformBuilder` decodifica el archivo con `IMediaBackend.OpenAudio` y guarda por bucket el mínimo y el máximo de ambos canales: 50 buckets por segundo, acotado entre 32 y 4096 buckets. El bucket de cada cuadro se calcula sobre la duración declarada del medio; si el audio termina antes, los buckets restantes quedan en 0.
  - La caché va en `<caché>/waveforms/<clave>.wave` (binaria: magic `LZW1`, duración, cantidad y pares float32 mín/máx). La clave SHA-256 incluye ruta absoluta, tamaño, fecha de modificación y cantidad de buckets; un archivo dañado o con tamaño incorrecto se reconstruye.
  - Se genera en segundo plano la primera vez que `TimelineCanvas` dibuja un clip de audio (`VideoDocumentViewModel.WaveformOf`), reutilizando el patrón de las miniaturas de video. Al cambiar la ruta de un medio (volver a vincular) se descarta su entrada y se invalida el dibujo; una construcción en curso de la ruta vieja se ignora al terminar.
  - El dibujo muestrea el bucket correspondiente a cada píxel visible del clip (mapeando `SourceIn` y la duración del clip) y traza una línea vertical de mínimo a máximo, con la amplitud recortada a [-1, 1], debajo del nombre del clip.
- **Por qué:** una sola tira de picos por archivo ocupa pocos KB y se dibuja sin decodificar en el hilo de UI; la clave por ruta+tamaño+fecha evita mostrar formas de onda viejas tras un recambio o relink. El audio vinculado de un video también se ve porque el clip en la pista de audio referencia el mismo medio.
- **Descartado:** decodificar en el hilo de UI en cada repintado (bloquea la interfaz), guardar una imagen PNG (depende del zoom y gasta más disco), resolución fija en buckets independiente de la duración (mala para clips cortos o largos) y no invalidar la caché al volver a vincular.

## D-025 — Motor de salida OpenAL y reloj maestro de audio

- **Fecha:** 2026-12-20
- **Decisión:**
  - **Formato de mezcla y salida:** el motor consume el PCM de `AudioMixer` tal como lo define D-022: **48 kHz, estéreo, float32 entrelazado**, sin recortar en la mezcla (D-023). Justo antes de encolar cada bloque se recorta cada muestra a [-1, 1] (limitador duro, sin compresor) y se envía a OpenAL como `AL_FORMAT_STEREO_FLOAT32` (extensión `AL_EXT_float32`, presente en OpenAL Soft 1.23.1). Si una implementación no la expone, se convierte al mismo formato en `AL_FORMAT_STEREO16` con el mismo recorte. El contexto se crea pidiendo 48 kHz (`ALC_FREQUENCY`); el motor no hace conversión de frecuencia propia.
  - **Arquitectura:** `OpenAlAudioOutput` implementa `IAudioOutput` y es el único que toca OpenAL: abre el dispositivo elegido en Ajustes (`AudioOutputDevice`, o el predeterminado), crea un contexto y una fuente, y administra los buffers. `IAudioOutput` permite una salida falsa en tests. `AudioPlaybackClock` implementa `IPlaybackClock`, es el reloj maestro de `PreviewPlayer` (D-021) y tiene un hilo dedicado ("Lienzo audio") que mezcla, recorta, encola y sondea la salida; los buffers y arrays del motor son fijos y se reutilizan (el `AudioMixer` escribe con `MixInto` en un buffer del motor, sin que el motor asigne memoria en régimen estable). La UI nunca decodifica ni mezcla. OpenAL se carga recién al primer `Play` con audio, no al arrancar ni al abrir el documento.
  - **Reloj del sistema:** si el proyecto no tiene ningún clip de audio (`AudioTimeline.HasAudio == false`), no se abre el dispositivo y el reloj es `SystemPlaybackClock`. También se usa `SystemPlaybackClock` si OpenAL no está disponible o el dispositivo falla (se registra el motivo una vez y la vista previa sigue sin sonido), y para velocidades sin audio (ver abajo). Si estando en pausa o reproduciendo se agregan clips de audio, el motor pasa al reloj de audio desde la posición actual; si se quitan todos, vuelve al reloj del sistema y cierra el dispositivo.
  - **Latencia y buffers:** constantes públicas y fáciles de ajustar en `AudioPlaybackClock`: **`BufferFrames = 1024`** cuadros (21,33 ms a 48 kHz), **`BufferCount = 4`** buffers reutilizables por fuente (85,33 ms de audio encolado como máximo) y **`PollIntervalMilliseconds = 5`** ms de sondeo. Objetivo de latencia total (mezcla + cola + período del dispositivo): **80–120 ms**; aceptable hasta ~150 ms. Al iniciar se llenan los 4 buffers antes de llamar a `Play`; durante la reproducción se reponen apenas hay buffers procesados, manteniendo la cola llena. El hilo se despierta además ante cualquier comando.
  - **Silencios y huecos:** `AudioMixer` devuelve ceros en los huecos entre clips y fuera de los clips; el motor encola esos buffers igual que los demás para que el reloj siga avanzando. Un hueco del timeline no es un underrun. Un proyecto sin ningún clip de audio no abre el dispositivo (ver arriba).
  - **Underrun:** si el transporte está reproduciendo en modo audio, no hay seek/pausa/cambio de velocidad pendiente y la fuente se detiene porque se agotó la cola (o se detiene inesperadamente), se incrementa el contador `Underruns` y se registra en el log con su número, y **se congela el reloj en la última muestra realmente reproducida** (el cursor de mezcla al final del último buffer encolado). No se detiene el transporte, no se repite audio viejo ni se inserta silencio artificial: el hilo de audio descarta lo que quede, vuelve a mezclar desde ese mismo cursor, llena los 4 buffers y reinicia la fuente. El video sigue al reloj, así que puede dar un tirón breve, pero audio y video no se desincronizan ni acumulan deriva. Un flush intencional por seek, pausa, cambio de velocidad o cambio de timeline no cuenta como underrun.
  - **Posición del reloj:** cada buffer encolado lleva la muestra de timeline de su primera muestra de salida. El hilo de audio desencola los buffers procesados, lee `AL_SAMPLE_OFFSET` de la fuente (offset en cuadros dentro del buffer que está sonando) y calcula `posición_en_muestras = inicio_del_buffer_actual + offset_cuadros × velocidad`, con `posición = posición_en_muestras × (TicksPerSecond / 48000)` usando `Int128` (14 700 ticks por muestra a 1×, 29 400 a 2×). La posición se publica en un snapshot protegido en cada sondeo (≤5 ms) y en cada cambio de buffer o comando; `Position` devuelve ese snapshot, sin consultar OpenAL desde el hilo de UI. En pausa queda congelada en la última posición publicada. En un seek o start pendiente devuelve el destino hasta que la fuente arranca. Un seek mientras reproduce actualiza el destino al instante, vacía la cola y hace que el hilo de audio detenga la fuente, descarte buffers, mezcle desde el destino y vuelva a llenar y arrancar. Un cambio de timeline reemplaza el `AudioTimeline` inmutable y el `AudioMixer` y hace lo mismo desde la posición actual.
  - **Velocidades:** el audio suena solo a **1× y 2×**. A 1× se encolan las muestras de la mezcla tal cual. A 2× se mezcla el doble de muestras de timeline y se toma una de cada dos (decimación entera, sin interpolación), con el tono una octava arriba; el reloj avanza 29 400 ticks por cuadro de salida. En cualquier otra velocidad (**4×, reversa**, y 0,5× si en el futuro se expone) el reloj lo lleva `SystemPlaybackClock` con la velocidad y dirección correctas y el audio queda **en silencio**: se detiene y descarta la cola y no se encola nada hasta volver a 1× o 2×. `IPlaybackClock.Speed` sigue siendo `int`; no se agrega un tipo de velocidad racional. La UI de J/K/L sigue usando ±1, ±2 y ±4. Cambiar de velocidad equivale a un `Start` desde la posición actual.
- **Por qué:** el audio ya está normalizado a 48 kHz estéreo float (D-022/D-023), así que el motor solo tiene que recortar, encolar y contar muestras; usar el dispositivo como reloj maestro es lo que pide D-021 y evita que el video se adelante o atrase. Congelar el reloj en un underrun prioriza mantener el sincronismo y no perder audio sobre seguir a toda costa; 1024×4 da ~100 ms de latencia total, suficientemente baja para la vista previa y tolerante a la decodificación en el i5 de referencia. Limitar el audio a 1× y 2× evita resampling, time-stretch y seeks de decodificador en reversa sin afectar la navegación de la vista previa, que sigue funcionando a cualquier velocidad con el reloj del sistema.
- **Descartado:** time-stretch que conserve el tono (vocoder de fase, demasiado pesado para la vista previa), reproducir audio a 0,5×/4×/reversa con interpolación o ventanas inversas (complejidad y seeks constantes; se prefiere silencio con reloj correcto), usar `AL_PITCH` para la velocidad (desacopla el avance real de las muestras del reloj), mezclar en el hilo de UI, insertar silencio y saltar audio en un underrun (desincroniza o pierde contenido), buffers de 2048×3 (128 ms de cola, más latencia para grabar voz en off en 5f) y tocar OpenAL desde varios hilos.
- **Riesgos conocidos:** el valor exacto de `AL_SAMPLE_OFFSET` y la latencia del dispositivo pueden variar entre PipeWire, PulseAudio y Windows; si al probar a mano se mide un desfase sistemático mayor a un cuadro, se agregará una compensación constante en una revisión posterior. En un underrun el video se congela brevemente porque el reloj es el audio; si en la práctica molesta, se puede reconsiderar insertar silencio en una decisión posterior. La reversa y 4× no tienen audio por diseño (solo silencio con reloj correcto). Los tests del motor usan una salida falsa que simula buffers, offset y estado de la fuente; la salida OpenAL real tiene un test de humo con buffers en silencio (fuente, offset y cola), pero la escucha y la sincronía reales se prueban a mano en la notebook.

## D-026 — Defecto de audio en `ReadAt`: bloques descartados, seeks por bloque y pre-roll

- **Fecha:** 2026-12-21 (corrección de la fase 5d)
- **Defecto:** con audio real (el AAC del `.mp4` de OBS y un MP3 generado con ffmpeg), `AudioMixer` en bloques de 1024 y `ReadAt` en bloques de 1024 divergían de la lectura secuencial y de la referencia de ffmpeg desde el segundo 1024, con un máximo de 0.316. La reproducción de la vista previa usaba bloques de 1024, así que sonaba mal.
- **Causa:** `ReadAt` devolvía bloques de hasta 2048 muestras, pero el mezclador pedía 1024 y descartaba la mitad del bloque. El siguiente `ReadAt` caía detrás de `_bufferStart`, forzaba un `Seek` al inicio de cada paquete AAC y el primer cuadro decodificado perdía el solapamiento del cuadro anterior. En MP3, además, el primer paquete trae `AV_PKT_DATA_SKIP_SAMPLES` (1105 muestras) y el decodificador no ajustaba el PTS del cuadro parcial: el primer cuadro se descartaba y todo el resto quedaba corrido.
- **Corrección (en `FFmpegAudioDecoder`, sin cambiar `AudioMixer`):**
  - **Caché del último bloque:** `ReadBlock` guarda el bloque devuelto (`_lastBlock`, `_lastBlockStart`). `ReadAt` sirve desde ahí cualquier pedido que empiece dentro del bloque (devolviendo el remanente desde el offset pedido) y `Seek` la invalida. Las lecturas secuenciales en bloques de 1024 ya no descartan la mitad ni buscan hacia atrás.
  - **Pre-roll de búsqueda:** `SeekPreRollFrames = 48000` (1 s). `Seek` busca con `AVSEEK_FLAG_BACKWARD` a `max(0, target - pre-roll)`, decodifica hacia adelante y `AppendAnchored` descarta lo anterior al objetivo. Un segundo de pre-roll cubre el solapamiento de AAC, el bit reservoir de MP3 y el solapamiento de Vorbis/Opus. En `target = 0` el timestamp se busca un tick antes para no perder el primer paquete con skip.
  - **Skip samples:** los paquetes con `AV_PKT_DATA_SKIP_SAMPLES` se registran por PTS y el PTS del cuadro decodificado se corre la cantidad indicada antes de anclarlo. Así el arranque de MP3 coincide con el de `ffmpeg` y el primer cuadro no se pierde.
- **Verificación:** contra la referencia de ffmpeg, `ReadNext`, `ReadAt` en bloques de 1024 y 2048 y `AudioMixer` en bloques de 1024 coinciden con diferencia máxima **0** en el AAC de OBS (10 s y 18 s) y en AAC/MP3 generados para los tests; los seeks a límites de paquete y entre paquetes también coinciden (el AAC del fixture se genera con `-aac_pns 0` porque PNS usa estado aleatorio del decodificador y un seek no reproduce la misma secuencia de ruido; con PNS la diferencia es ~1e-5, ~-100 dB).
- **Tests nuevos:** `AudioCompressedTests` (8 casos) con un fixture que genera AAC y MP3 reales con el `ffmpeg` del sistema y sus referencias `f32le`: `ReadAt` 1024/2048 vs secuencial y referencia, `AudioMixer` 1024 vs referencia, y seeks en límites de paquete y entre paquetes vs la referencia desde esa posición. Total: 448 en verde.
- **Descartado:** cambiar `AudioMixer` para pedir bloques de 2048 (no arregla seeks sueltos y ata el mezclador al tamaño interno del decodificador), buscar directamente al paquete objetivo (los códecs con estado entre cuadros no dan las muestras exactas sin decodificar antes) y tolerar diferencias de mezcla (el objetivo es exactitud bit a bit).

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

## D-009 — Arranque y memoria: ReadyToRun y carga diferida de lo pesado

- **Fecha:** 2026-12-19 (antes de la fase 1, a pedido de Mini)
- **Cómo se mide:** `tools/measure.sh [binario] [corridas]`. Lanza la app, mide el tiempo hasta que aparece la ventana (con `wmctrl`), espera 5 s en reposo y lee `Rss`, `Pss` y `Anonymous` de `/proc/<pid>/smaps_rollup`. También lista qué librerías nativas pesadas quedaron mapeadas (Magick, libav*, OpenAL, GL). Siempre en Release y sobre el ejecutable publicado.
- **Línea base (ventana vacía de la fase 0, Release sin publicar, JIT):** ventana en ~1,35 s; RSS 175 MB; PSS 87 MB; memoria anónima 50 MB.
- **Qué se probó y qué dio:**

  | Variante (ventana vacía) | Ventana | RSS | PSS | Anónima |
  |---|---|---|---|---|
  | Línea base (JIT) | ~1,35 s | 175 MB | 87 MB | 50 MB |
  | GC no concurrente (`DOTNET_gcConcurrent=0`) | ~1,3 s | 175 MB | 87 MB | 50 MB |
  | gen0 de 4 MB (`DOTNET_GCgen0size`) | ~1,4 s | 175 MB | 87 MB | 50 MB |
  | Sin PGO dinámico (`DOTNET_TieredPGO=0`) | ~1,3 s | 174 MB | 87 MB | 50 MB |
  | Sin W^X (`DOTNET_EnableWriteXorExecute=0`) | ~1,4 s | 175 MB | 87 MB | 67 MB |
  | `MALLOC_ARENA_MAX=2` (con R2R) | ~0,75 s | 167 MB | 80 MB | 36 MB |
  | **ReadyToRun** (runtime del sistema) | **~0,75 s** | **168 MB** | **80 MB** | **36 MB** |
  | ReadyToRun self-contained | ~0,78 s | 168 MB | 104 MB | 36 MB |

- **Decisión:**
  - `PublishReadyToRun=true` al publicar con RID (`./build.sh publish`). Es la única mejora medible: el arranque baja un 45 % y la memoria anónima de 50 a 36 MB, porque el JIT compila mucho menos al arrancar.
  - El GC queda explícito en el `.csproj` pero con los valores por defecto: Workstation (`ServerGarbageCollection=false`), concurrente (`ConcurrentGarbageCollection=true`) y compilación por niveles activa. Ninguna variante del GC movió más de 1 MB, porque el heap administrado en reposo es chico. El GC concurrente se mantiene porque reduce las pausas de gen2 cuando haya imágenes grandes en memoria.
  - **Magick.NET, FFmpeg y OpenAL no se cargan al arrancar.** FFmpeg se carga en el primer `FFmpegLibraries.EnsureLoaded()` (al analizar o decodificar un medio). OpenAL se carga la primera vez que se listan dispositivos (al abrir Ajustes). Magick.NET todavía no se usa en la app (fase 2). `tools/measure.sh` lo comprueba: en reposo solo aparecen las librerías de GL.
- **De dónde sale el resto:** el RSS incluye páginas compartidas que no son costo real de Lienzo. Las más grandes son `libLLVM` de Mesa (40 MB de RSS, ~12 MB de PSS, lo carga el driver de GL), `System.Private.CoreLib` y `libcoreclr`. Por eso, además del RSS, se reporta el **PSS**, que reparte las páginas compartidas entre los procesos que las usan. El self-contained tiene más PSS porque su runtime no se comparte con otras apps .NET.
- **Descartado:**
  - Render por software (sin GL): ahorraría las librerías de Mesa, pero el lienzo de 24 MP y el timeline necesitan GPU.
  - Recorte de ensamblados (trimming): es arriesgado con los bindings por reflexión de Avalonia (`ReflectionBinding` del localizador). Se reevalúa en la fase 7.
  - `InvariantGlobalization`: hace falta ICU para formatear números y fechas en español e inglés.
- **Al cerrar la fase 1** (shell completo, self-contained con R2R): ventana en ~0,83 s; RSS ~181 MB; PSS ~122 MB. Con el runtime del sistema: ~0,9 s; RSS 180 MB; PSS 96 MB. Queda margen respecto de 200 MB, pero poco: hay que medir en cada fase (tabla en `PROGRESS.md`).

## D-010 — Modelo de Core: buffers propios, comandos e historial con límites

- **Fecha:** 2026-12-19 (fase 1)
- **Decisión:**
  - `Lienzo.Core` no depende de Skia ni de Magick. Los píxeles de las capas son un `PixelBuffer` propio (BGRA premultiplicado, sin relleno entre filas), que coincide con el formato nativo N32 de Skia en x64. Imaging lo puede envolver sin copiar. La codificación PNG del formato de proyecto entra por la interfaz `IRasterCodec`, que implementa `Lienzo.Imaging.SkiaRasterCodec`.
  - La geometría vectorial se guarda como datos de path SVG (texto). La fase 3 la convierte a `SKPath` en `Lienzo.Vector`.
  - Deshacer y rehacer: `IUndoableCommand` (con `EstimatedBytes`) más `UndoHistory`, con límite de pasos y de memoria (por defecto 100 pasos o 1 GB), que se aplica también al cambiar los Ajustes con documentos abiertos. Cuando hay que recortar se descartan los comandos más viejos (y se liberan si son `IDisposable`); el último comando siempre se conserva. Los cambios consecutivos de la misma propiedad se fusionan en un solo paso (`IMergeableCommand`), salvo que haya un punto de guardado en el medio. El estado de "modificado" se calcula por identidad del comando que estaba arriba al guardar. `CaptureSavePoint()` permite guardar en segundo plano sin perder la marca de modificado si el usuario edita mientras se guarda.
  - La descripción de cada comando es una **clave de recurso**, no un texto, para que "Deshacer: …" cambie de idioma junto con la interfaz.
- **Descartado:** un historial por instantáneas del documento completo (usa demasiada memoria con imágenes de 24 MP) y usar `SKBitmap` directamente en Core (rompería la regla de que Core se testee sin librerías nativas).

## D-011 — Formato `.lienzo` versión 1

- **Fecha:** 2026-12-19 (fase 1)
- **Decisión:** zip con `manifest.json` (`format: "lienzo"`, `formatVersion: 1`, `appVersion`, `kind`, `id`, `title` y el contenido del tipo de documento), `layers/<id>.png` sin recomprimir (`NoCompression`, porque la PNG ya está comprimida) y `media/<id>.<ext>` para las grabaciones de voz embebidas. Video y audio externos se **referencian**: se guardan la ruta absoluta y la ruta relativa a la carpeta del proyecto. Al abrir se usa la absoluta y, si no existe, la relativa, así un proyecto movido junto con sus medios sigue funcionando. Los que faltan quedan en `VideoDocument.MissingMedia` para el diálogo de volver a vincular (fase 4).
  - El manifest se lee en dos pasos: primero solo `format` y `formatVersion`, así un archivo de una versión más nueva falla con un error claro (`UnsupportedVersion`) y no con un error de JSON.
  - JSON con generación de código (`JsonSerializerContext`): sin reflexión, más rápido al arrancar y compatible con un futuro recorte de ensamblados.
  - **Guardado en dos etapas:** `CreateSnapshot()` copia el estado en el hilo de UI (incluidos los buffers de píxeles). Después, `SaveAsync()` codifica, comprime y escribe en segundo plano en un archivo temporal, que reemplaza al final con `File.Move` (atómico en el mismo sistema de archivos). Si falla, el archivo anterior queda intacto (hay un test que lo comprueba).
  - Los errores de lectura son `ProjectFormatException` con un código (`NotAProject`, `CorruptManifest`, `UnsupportedVersion`, `MissingResource`, `CorruptResource`), que la UI traduce a un mensaje claro en el idioma elegido.
- **Riesgo anotado:** la copia de los píxeles para la instantánea duplica por un momento la memoria de las capas (con una capa de 24 MP son ~96 MB extra mientras se guarda). Si en la fase 2 molesta, se pasa a buffers de copia por escritura.

## D-012 — Autoguardado con bloqueo por sesión

- **Fecha:** 2026-12-19 (fase 1)
- **Decisión:** cada instancia crea `autosave/<fecha>-<pid>-<id>/` dentro de la carpeta de estado (`$XDG_STATE_HOME/lienzo` o `~/.local/state/lienzo`; en Windows, `%LOCALAPPDATA%\Lienzo\state`). La carpeta tiene un `session.lock` abierto con `FileShare.None` mientras el proceso vive (en Linux, .NET lo implementa con `flock`, que el kernel libera si el proceso muere). Cada N segundos (60 por defecto; 0 lo desactiva) se guarda cada documento modificado que cambió desde el último autoguardado, con el mismo serializador del guardado normal y un `.json` al lado con el título, el tipo y la ruta original. Un cierre limpio borra la carpeta de la sesión. Al arrancar, toda carpeta cuyo lock se pueda tomar corresponde a una sesión caída, y se ofrece recuperar sus documentos. Si el usuario cierra el diálogo sin decidir, no se borra nada.
- **Por qué:** distingue entre "otra ventana de Lienzo abierta" y "Lienzo se cerró de golpe" sin archivos PID ni heurísticas. Además, guardar con el mismo formato evita un segundo formato que mantener.
- **Descartado:** autoguardar junto al archivo original (ensucia las carpetas del usuario y falla con documentos nunca guardados) y guardar en la caché (se puede borrar sin aviso).

## D-013 — Shell: idiomas, atajos, diálogos y decodificación detrás de interfaces

- **Fecha:** 2026-12-19 (fase 1)
- **Decisiones:**
  - **Idiomas:** `Resources/Strings.resx` (español, idioma neutro: `NeutralLanguage=es`) y `Strings.en.resx` (ensamblado satélite). En XAML se usa `{l:Tr Clave}`, una extensión que crea un binding al indexador del `Localizer`. Al cambiar de idioma en Ajustes, toda la interfaz se actualiza sin reiniciar. Tests: las dos lenguas tienen las mismas claves y los mismos marcadores `{0}`, y toda clave usada en el código existe.
  - **Atajos:** `ShortcutCatalog` es la única fuente para los `KeyBinding`, los gestos que muestra el menú y el panel de atajos (F1). Cambiar de pestaña es Ctrl+PageDown / Ctrl+PageUp, porque Ctrl+Tab lo consume la navegación de foco.
  - **Diálogos:** los ViewModels solo conocen `IDialogService`. La implementación real usa ventanas de Avalonia y el selector de archivos del sistema (portal de GTK en Mint). Esto permite testear sin UI todo el flujo de abrir, guardar, cerrar con cambios y recuperar (`tests/Lienzo.App.Tests`).
  - **Errores:** `Dispatcher.UIThread.UnhandledException` registra en `~/.local/state/lienzo/logs/lienzo.log`, muestra un mensaje y la app sigue funcionando. Ya se comprobó en vivo con un error real de XAML.
  - **Medios (D-002):** `IMediaBackend` (analizar un archivo y abrir un `IVideoDecoder` con seek preciso y escala a BGRA) separa la app de FFmpeg. La única implementación, `FFmpegMediaBackend`, vive en `Lienzo.Media/FFmpeg/`. Los errores salen como `MediaException` con un código.
  - **Lista de dispositivos de audio:** interop mínima con `alcGetString` (salida, captura y predeterminados) sobre la misma `libopenal` que usa Silk.NET. La extensión de enumeración de Silk.NET no lista los dispositivos de captura, y el micrófono es lo prioritario de la fase 5. No se agregó ningún paquete.

## D-014 — Pruebas de UI aisladas y verificación de la GPU

- **Fecha:** 2026-12-19 (inicio de la fase 2, a pedido de Mini)
- **Decisión:** toda prueba interactiva corre en un display propio con `tools/run-isolated.sh`. Por defecto usa Xvfb, con xdotool para la entrada y `ffmpeg -f x11grab` para las capturas. Para lo que necesita GPU se usa gamescope con el backend `headless`: levanta un Xwayland propio que renderiza con la GPU real (iris), sin ninguna ventana en el escritorio de Mini. La app corre con HOME, XDG_* y XDG_RUNTIME_DIR temporales y con un D-Bus de sesión privado, así que los portales, el llavero y los diálogos de archivo no tocan la sesión real.
- **GPU:** la app reporta el backend real desde adentro de un cuadro (`RenderProbe`: un `ICustomDrawOperation` que pide `ISkiaSharpApiLeaseFeature`; si hay `GRContext`, lee `GL_RENDERER` del contexto GL). Lo escribe en el log, lo muestra en Ajustes → "Render" y `lienzo --render-info` lo imprime y sale. Resultado el 2026-12-19: **`GPU · OpenGL · Mesa Intel(R) UHD Graphics 620 (KBL GT2) · 4.6 (Core Profile) Mesa 25.2.8`** en el display con GPU (GLX sobre DRI3, el mismo camino que usa el Xorg de Cinnamon). En Xvfb sale `Software · Skia raster`, como corresponde: Avalonia no usa llvmpipe, cae directo al rasterizador de Skia.
- **Descartado:** Xephyr con glamor (abre una ventana en el escritorio de Mini) y Xorg con driver dummy (no tiene GPU y necesita privilegios).

## D-015 — Editor raster: buffers contiguos, tiles para cambios y caché de pantalla en segundo plano

- **Fecha:** 2026-12-19 (fase 2a)
- **Almacenamiento:** cada capa sigue siendo un `PixelBuffer` contiguo (BGRA premultiplicado) del tamaño del lienzo. La grilla de tiles de 256 × 256 (`TileGrid`) es la unidad para:
  - **Undo de pintura:** `PixelEditRecorder` copia un tile la primera vez que una edición lo toca y `PixelEditCommand` guarda solo esos tiles, antes y después. Un trazo sobre una foto de 24 MP que cruza 4 tiles ocupa 2 MB de historial, no 96 MB (test `Paint_undo_on_a_24_megapixel_layer_stores_only_touched_tiles`).
  - **Operaciones que cambian toda la pila** (combinar, aplanar, rotar, voltear, redimensionar, tamaño de lienzo y recorte en 2b): crean capas **nuevas** y `ReplaceLayersCommand` intercambia las listas. El undo no copia nada.
  - **Pantalla:** `CompositeTileCache` guarda un `SKImage` por tile con la composición de las capas. Los tiles invalidados se recomponen en un hilo de fondo (primero los visibles, en lotes de 16 y en paralelo) mientras se sigue dibujando el tile viejo. Por eso mover un slider de opacidad o pintar nunca bloquea la UI. La caché la posee el ViewModel del documento (`RasterDisplay`), así que sobrevive al cambio de pestaña.
- **Composición:** con los modos de mezcla de Skia (`SrcOver`, `Multiply`, `Screen`, `Overlay`, `Darken`, `Lighten`), que implementan las fórmulas separables de W3C Compositing en alfa premultiplicado; la opacidad de la capa escala la fuente. Los tests comparan contra valores calculados a mano (opaco, opacidad 50 % y ambos translúcidos) con ±1 de tolerancia por el redondeo a 8 bits.
- **Lienzo en pantalla:** `RasterCanvas` es un control con `ICustomDrawOperation` que dibuja con el `SKCanvas` de Avalonia (GPU iris en el hardware de referencia, D-014). Usa muestreo vecino desde el 100 % de zoom (píxeles nítidos) y lineal con mipmaps por debajo. El fondo de cuadros es un shader en espacio de pantalla. Las reglas son un control aparte que sigue al `Viewport`.
- **Abrir:** JPEG, PNG, WebP, BMP, GIF e ICO se decodifican con **Skia** (24 MP en ~0,26 s contra ~0,75 s con Magick) y se convierten a sRGB al decodificar. La orientación EXIF se aplica a los píxeles. EXIF y XMP se leen con un lector propio de contenedores (`MetadataReader`), así que abrir esos formatos **no carga Magick.NET** (~30 MB de PSS menos). Todo lo demás (TIFF, HEIC/HEIF, AVIF, PSD, RAW, y lo que Skia rechace) pasa por Magick, que convierte a sRGB si hay perfil ICC. Del PSD se toman las capas que expone Magick (nombre, desplazamiento, visibilidad y modo); si no expone capas, se abre aplanado con aviso. Los GIF/WebP animados y los TIFF de varias páginas abren el primer cuadro con aviso. Los errores son `ImageException` con código (falta un delegate, dañado, demasiado grande, etc.) y se muestran traducidos.
- **SVG en la fase 2:** abrir un SVG pide el tamaño y lo rasteriza con Svg.Skia. En la fase 3, el SVG pasa a abrir en el editor vectorial y esto queda como "abrir como imagen".
- **Exportar:** con Magick.NET (PNG, JPEG, WebP con o sin pérdida, AVIF, TIFF con ZIP, BMP e ICO hasta 256 px), escrito en un temporal y después renombrado. JPEG rellena la transparencia con blanco (con aviso en el diálogo). "Conservar metadatos" escribe el EXIF y el XMP de origen, con la orientación en 1 porque los píxeles ya están derechos. El ICC de origen no se conserva: los píxeles ya son sRGB.
- **Redimensionar:** con Magick (Lanczos, Catmull-Rom, bilineal o vecino), que pondera por alfa. Es la operación más lenta: ~2,5 s para 24 MP → 12 MP con Lanczos, siempre en segundo plano y cancelable.
- **Descartado:**
  - Capas en tiles dispersos (estilo Krita): ahorra memoria en capas casi vacías, pero complica filtros, Skia y Magick. Se revisa si la memoria con muchas capas pasa a ser un problema.
  - Mezclar los modos en C# propio: más lento que Skia y sin ventaja de exactitud.
  - Componer en el hilo de UI: congelaba al mover sliders con 24 MP.
- **Costo conocido:** con una foto de 24 MP abierta, la caché de pantalla duplica la capa en CPU (96 MB). Para la fase 7 queda pendiente evaluar subir los tiles a texturas y liberar la copia en CPU (exige liberar las texturas en el hilo de render).

## D-016 — Herramientas raster: máscara de trazo, selección como contorno + máscara, ajustes con filtros de Skia

- **Fecha:** 2026-12-19 (fase 2b)
- **Pintura (`PaintStroke`):** pincel, borrador, formas, texto y bote acumulan cobertura en una máscara de 8 bits del tamaño de la imagen (cada dab escribe el **máximo**, no se suma). Después se recompone solo el rectángulo tocado: `antes ⊕ color × cobertura × opacidad × selección`. Así la opacidad del trazo es un tope y no se "carga" al repasar, igual que en los editores conocidos. El "antes" son los tiles que ya guarda el `PixelEditRecorder` para el undo: no hay segunda copia. Los dabs del pincel se calculan en C# (círculo con caída suave según la dureza, espaciado de 12 % del diámetro); las formas y el texto se dibujan con Skia sobre la máscara. Medido: 3 ms por movimiento del puntero con 24 MP.
- **Selección (`RasterSelection`):** se guarda el contorno (path SVG) y una máscara de 8 bits con bordes suavizados rasterizada por Skia. Sumar, restar, intersecar, invertir y mover son booleanas de `SKPath` sobre el contorno, y la máscara se vuelve a rasterizar. Es inmutable: el undo (`SetSelectionCommand`) solo intercambia referencias. La máscara limita pintura, relleno, borrado y ajustes.
- **Mover:** la capa entera se previsualiza con un desplazamiento en `LayerState` (el compositor dibuja la capa corrida, sin copiar píxeles) y al soltar se crea la capa nueva con `ReplaceLayersCommand`. Con selección, al soltar se recorta y se pega lo seleccionado; durante el arrastre solo se mueve el contorno.
- **Ajustes:** los de tono son filtros de color de Skia (tablas por canal o matriz de color, que Skia aplica sobre color sin premultiplicar); desenfoque y enfoque usan el desenfoque gaussiano de Skia (con los bordes extendidos, no transparentes). Se procesan por franjas de 128 filas en paralelo y se revisa la cancelación entre franjas. La vista previa en vivo escribe en la capa desde una copia de la región; si el slider se mueve, se cancela la pasada en curso y se recalcula con el último valor. Cancelar restaura la copia y Aceptar arma el undo con `PixelEditCommand.FromRegion` a partir de esa misma copia.
- **Dependencia nueva: `Avalonia.Controls.ColorPicker` 12.2.2** (MIT, paquete oficial de Avalonia, misma versión que el resto). Evita escribir un selector de color propio.
- **Teclas de herramienta:** el lienzo las recibe cuando tiene el foco y, si no, la ventana se las reenvía al documento raster activo, salvo que el foco esté en un campo de texto. No son `KeyBinding` de ventana porque son letras sueltas.
- **Descartado:**
  - Pintar directamente sobre la capa con `SrcOver` por dab: la opacidad se acumula y los bordes suaves se endurecen.
  - Vista previa de ajustes sobre una versión reducida: más rápida, pero no muestra el resultado real a 100 %, y la versión completa ya responde en 0,1–0,2 s con 24 MP.
  - Editar el texto después de rasterizarlo (capa de texto viva): queda para una mejora futura; por ahora el texto se rasteriza al aceptar el diálogo, con undo.

## D-017 — Memoria con fotos grandes: de dónde sale y la copia que se elimina

**Desglose** con una foto de 24 MP (6000 × 4000) abierta, medido con `BREAKDOWN=1 tools/measure.sh` (sonda `LIENZO_MEMORY_PROBE`, apagada por defecto). En reposo, sin documentos, el PSS es de 120 MB. Al abrir la foto, antes de este cambio, subía +218 MB:

| Parte | Tamaño | Qué es |
|---|---|---|
| Píxeles de la capa | 92 MB | El `PixelBuffer` BGRA premultiplicado. Es el documento: no se puede liberar. |
| Caché de composición (tiles de pantalla) | 91 MB | Una copia compuesta de la imagen entera, en `SKImage` de 256 × 256. |
| Caché de recursos de Skia en la GPU | 27 MB | Texturas de los tiles visibles. Con gráficos integrados viven en RAM: unos 20 MB se ven como mapeos del driver. |
| Resto | ~8 MB | Heap administrado, arenas de malloc del decodificador y estructuras de la UI. |

**Qué se descartó como sospechoso:** no quedan buffers de Magick ni de Skia vivos después de abrir. Un JPEG se decodifica con `SKCodec` directo al buffer de la capa, sin copia intermedia, y Magick ni se carga. Al abrir con Magick (PSD, HEIC…), el arreglo que devuelve se copia a un buffer propio y queda libre para el GC.

**Cambio:** cuando hay una sola capa visible, con opacidad 100 %, sin desplazamiento y del tamaño del lienzo, la composición sobre fondo transparente es la capa misma. Eso vale para cualquier modo de fusión, porque con fondo de alfa 0 todas las fórmulas dan el color de origen. En ese caso, los tiles de pantalla son `SKImage` que apuntan a la memoria de la capa, sin copiarla. Para eso, los `PixelBuffer` de 1 MB o más se reservan en el *pinned object heap* (`GC.AllocateArray(pinned: true)`), así nunca se mueven. Un tile compartido muestra el contenido actual de la capa, y después de pintar se crea un `SKImage` nuevo (sin copia), para que Skia suba una textura nueva.

**Resultado:** con una foto de 24 MP, el PSS baja de 342 a ~250 MB (−92 MB) y la caché de composición pasa a 0. Con varias capas visibles la caché sigue siendo necesaria. Con 24 MP y 3 capas, el PSS es de ~545 MB: 3 capas × 92 MB + 91 MB de caché + 27 MB de GPU + unos 19 MB de PNG del `.lienzo` que esperan al próximo GC de generación 2.

**Alternativas descartadas por ahora:**
- **Componer en la GPU** (una textura por capa): ahorraría la caché también con varias capas, pero cambia todo el camino de render y depende del driver. Se revisa en la fase 7 si hace falta.
- **Comprimir los tiles que están fuera de pantalla:** más CPU en cada desplazamiento.

## D-018 — Ilustración: escena propia con matriz por nodo, geometría inmutable y `SKPicture`

**Qué se decidió:**
- **Modelo en `Lienzo.Core.Vector`, sin Skia.** Es un árbol de grupos y formas. Cada nodo guarda su `Matrix2D` (convención SVG `a b c d e f`).
- **La geometría es un record inmutable** (rectángulo, elipse, línea, polígono, trazado Bézier cúbico, texto, imagen) en coordenadas locales. Mover, escalar y rotar cambian solo la matriz; las booleanas y "convertir en trazado" sí hornean la matriz en la geometría.
- **Los degradados usan unidades relativas a la caja (0..1)**, igual que `objectBoundingBox` en SVG. Así sobreviven a cambios de tamaño y exportan directo.
- **Undo:** `SceneEdit` captura el estado previo de los nodos tocados (y los hijos de los grupos que cambian). Al soltar el mouse confirma un solo `CompositeCommand`, así que un arrastre es un paso. Esc revierte sin dejar nada en el historial.
- **Render:** la escena se graba en un `SKPicture` en el hilo de UI. Mientras se arrastra, los nodos en movimiento se graban en un segundo picture "vivo", y el resto no se vuelve a grabar. El `SKPath` de cada geometría se cachea con una `ConditionalWeakTable`.
- **Selección por clic:** el relleno contiene el punto, o lo contiene el contorno real del trazo (`GetFillPath`) más una banda de 4 px de pantalla dividida por el zoom. Un objeto sin relleno solo se elige por su trazo.
- **Formato:** versión 2 del manifest, con la escena completa y las imágenes colocadas en `images/`. Las entradas "shape" de la v1 (un esqueleto que nunca tuvo editor) se dejaron de leer.

**Alternativas descartadas:**
- **Guardar `SKPath` directamente en el modelo:** ata Core a Skia y no se puede serializar de forma estable.
- **Hornear las transformaciones en la geometría:** pierde el rectángulo redondeado editable y acumula error con cada rotación.
- **Redibujar todo en cada movimiento sin pictures:** con 2000 objetos cuesta más. Medido en la 3b: grabar la escena completa tarda ~5 ms (después de cachear las fuentes, ver D-019) y cada cuadro solo reproduce los pictures.

## D-019 — Ilustración 3b: SVG propio, booleanas, cachés y lista de objetos virtualizada

**Qué se decidió:**
- **Importador SVG propio** (`SvgImporter`, sobre `System.Xml` y `SKPath.ParseSvgPathData`) en lugar de Svg.Skia. Svg.Skia convierte el SVG en un `SKPicture` (dibujo), no en objetos: no hay rectángulos, textos ni degradados editables. El importador propio crea objetos de la escena: rect, circle/ellipse, line, polyline/polygon, path, text/tspan, image, g/svg/use/symbol, degradados (con `href` y `userSpaceOnUse` pasado a unidades de caja), CSS simple (etiqueta, `.clase`, `#id`) y transformaciones. Lo que no entiende (filtros, máscaras, recortes, selectores CSS complejos) lo saltea con un aviso, nunca falla. El XML se lee sin DTD y sin resolver entidades externas. Svg.Skia sigue en uso para "Abrir SVG como imagen" en el editor raster.
- **Exportador SVG propio** que escribe XML a mano en lugar de `SKSvgCanvas`. `SKSvgCanvas` escribe lo que se dibuja: el texto sale como glifos o con atributos que se pierden, los degradados se repiten por objeto y no hay grupos. El propio escribe `<rect>`, `<ellipse>`, `<path>`, `<text>` (con `xml:space` y `text-anchor`), `<g>` con su `transform` y degradados en `objectBoundingBox`, así que el archivo se vuelve a abrir editable en Lienzo, Inkscape o un navegador. Las imágenes van embebidas como data URI.
- **PDF con `SKDocument.CreatePdf`:** Skia incrusta un subconjunto de cada fuente usada (`/FontFile2`). "Convertir texto en trazados" dibuja el contorno de los glifos en SVG y PDF.
- **Unidades:** 1 unidad del documento = 1 pt = 1 px de SVG. Al importar, mm/cm/in se pasan a pt, y si el `viewBox` no coincide con el tamaño se escala con "meet" uniforme.
- **Booleanas** con `SKPath.Op` en coordenadas del mundo; el resultado se lleva al espacio local del padre de la forma de más abajo. El estilo es el de la forma de abajo en la resta (como en Illustrator: lo que queda es esa forma) y el de la de arriba en el resto. Las cónicas de 90° o menos que devuelve Skia se pasan a **una** cúbica (k = 4w/(3(1+w))), no a varias cuadráticas; si no, una exclusión de dos elipses daba ~100 nodos.
- **Lápiz:** los puntos se ajustan con el algoritmo de Schneider (cúbicas con reparametrización de Newton). La tolerancia va de 0,5 a 8,5 px de pantalla según el suavizado, y se divide por el zoom.
- **Cachés para la escena grande:** `TextLayout` cachea las `SKTypeface` por familia y estilo (buscar una fuente con fontconfig cuesta milisegundos; con 100 textos, grabar la escena pasaba de 5 a 415 ms). `GeometryBuilder.LocalBounds` cachea la caja de cada geometría inmutable con una `ConditionalWeakTable`.
- **Lista de objetos virtualizada:** el árbol de capas y objetos ahora es un `ListBox` virtualizado con filas planas (sangría por profundidad y flecha de expandir), armado desde el mismo modelo jerárquico. El `TreeView` de Avalonia no virtualiza: con 2000 objetos creaba los controles de las 2000 filas (~170 KB cada una), y la escena de prueba ocupaba 535 MB de PSS. Con la lista, ocupa 166 MB, y el heap administrado bajó de 354 a 17 MB.

**Alternativas descartadas:**
- **Svg.Skia para importar:** sin objetos editables (ver arriba).
- **`SKSvgCanvas` para exportar:** sin texto editable ni estructura.
- **Booleanas con una librería de clipping (Clipper2):** trabaja con polígonos, así que pierde las curvas. `SKPath.Op` las conserva.
- **Hornear un degradado al convertir una forma rotada en trazado:** el degradado queda en unidades de la caja nueva (alineada a los ejes), así que en una forma rotada y convertida el degradado puede verse distinto. Se acepta, como en otros editores; los colores se conservan.

## D-027 — Los cambios de niveles no reinician el audio

- **Fecha:** 2026-12-21
- **Decisión:** si una `AudioTimeline` nueva tiene los mismos clips en los mismos lugares (`HasSameLayout`) y solo cambian volumen, silenciar, solo o fundidos, `AudioPlaybackClock` no vacía la cola ni recrea el mezclador: `AudioMixer.UpdateLevels` los toma en el siguiente buffer y conserva los decodificadores abiertos. El cambio se oye con el retardo de la cola (hasta 4 × 1024 muestras, unos 85 ms). Cualquier cambio de clips sigue reiniciando como en D-025.
- **Por qué:** al arrastrar un slider llegan muchas timelines por segundo; reiniciar en cada una cortaba el audio y reabría los decodificadores (con 1 s de pre-roll en AAC y MP3, D-026).
- **Descartado:** aplicar el valor recién al soltar el slider (no se oye mientras se ajusta).

## D-028 — Windows 11 como plataforma de primera clase

- **Fecha:** 2026-12-21
- **Decisión:** el mismo código y la misma solución compilan y pasan los tests en Windows 11 y en Linux.
  - **OpenAL:** en Windows se usa OpenAL Soft de `Silk.NET.OpenAL.Soft.Native` 1.23.1 (`soft_oal.dll`, LGPL, enlazado dinámicamente, D-004). La referencia es condicional a compilar en Windows: el paquete también trae `libopenal.so`, que en Linux taparía a la del sistema.
  - **Tests sin audio real en Windows:** `tests/alsoft.ini` (`drivers = null,`) se copia junto a cada ejecutable de tests. La reproducción va al backend mudo "null" y la captura sigue enumerando micrófonos con WASAPI. Los tests de `OpenALTests` que abren un dispositivo comprueban antes que la salida sea "No Output" y fallan sin abrir nada si no lo es. En Linux los tests siguen usando la salida del sistema, como hasta ahora (con buffers en silencio).
  - **Rutas:** sin cambios; `AppPaths` ya usaba `%LOCALAPPDATA%\Lienzo\cache`, `%LOCALAPPDATA%\Lienzo\state` (autoguardado y logs) y `%APPDATA%\Lienzo` (ajustes).
  - **Scripts:** `build.ps1` tiene los mismos comandos que `build.sh`; `tools\fetch-ffmpeg.ps1` ya se corrió y su SHA-256 quedó verificado (actualiza la nota de D-002).
  - **Fin de línea:** `.gitattributes` fuerza LF en el árbol de trabajo (salvo `*.ps1`), para que un clon en Windows con `core.autocrlf=true` no rompa los `.sh`.
  - **Resolución del temporizador:** Windows redondea cada espera al tick de 15,6 ms (una de 5 ms tardaba 15 y una de 20, 31), así que la posición de audio avanzaba en saltos de hasta 47 ms y la vista previa salteaba cuadros (el test de reproducción fallaba en 8 de 20 corridas). `PreviewPlayer` pide ticks de 1 ms con `timeBeginPeriod` (`TimerResolution`) solo mientras reproduce; con eso los saltos bajan a 20 ms y la suite pasó 30 de 30 corridas. Se descartó relajar el test (el defecto se veía en la app, sobre todo a 60 fps), pedirlo para todo el proceso (gasta batería en reposo) y reescribir las esperas con temporizadores de alta resolución (más código para el mismo efecto).
  - **Fuente monoespaciada:** `monospace` es un alias de fontconfig; se agregan `Cascadia Mono` y `Consolas` como alternativas.
- **Diferencias de Windows que se aceptan:**
  - Un archivo que un decodificador tiene abierto no se puede mover ni borrar hasta cerrar la pestaña del proyecto.
  - La preview decodifica por software (VAAPI es solo de Linux; D3D11VA no está implementado).
  - `tools/measure.sh`, `tools/run-isolated.sh` y el modo GPU de `Lienzo.Bench` son solo de Linux.
- **Referencia de audio en los tests:** un `ffmpeg` nuevo recorta el relleno final del AAC y las librerías incluidas (8.1) y el `ffmpeg` 6.1 de Mint no. El test compara la parte común y admite menos de un paquete (1024 muestras) de diferencia al final.
- **Descartado:** omitir los tests de audio en Windows (no probarían la carga de OpenAL ni la salida); definir `ALSOFT_DRIVERS` solo en `build.ps1` (un `dotnet test` directo sonaría por los parlantes); instalar OpenAL Soft en el sistema (un paso manual más y sin versión fija).
