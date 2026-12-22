# Lienzo — editor multimedia liviano (imagen, ilustración vectorial, video básico)

Una sola aplicación de escritorio, nativa y rápida, que cubre lo que el usuario necesita de Photoshop, Illustrator y un editor de video básico. No compite con las suites profesionales: cubre bien un conjunto acotado de herramientas, sin huecos, y arranca y responde rápido.

## Contexto del desarrollador

- Desarrollador: Mini. Los reportes, la documentación y los mensajes para él van en **español**. El código, los identificadores y los commits van en **inglés**.
- Plataformas: **Windows 11** y **Linux Mint 22 (base Ubuntu 24.04, Cinnamon/X11)**; el mismo código tiene que compilar, pasar los tests y correr en los dos. Fedora KDE (Wayland) es secundaria. Hasta la fase 5e se desarrolló en Mint; desde el 2026-12-21 también en Windows 11.
- Hardware de referencia (el mínimo donde tiene que andar fluido): notebook Lenovo V330-15IKB, Intel Core i5-8250U, gráficos integrados Intel UHD 620, 12 GB de RAM, Linux Mint 22.3 (X11).
- PC de desarrollo con Windows 11: Ryzen 5 3600, Radeon RX 9070 XT, 32 GB. Es mucho más rápida que la notebook: los objetivos de rendimiento y memoria se siguen midiendo en el hardware de referencia.
- Filosofía: nativo y liviano. **Prohibido** Electron, Chromium, CEF, WebView, Tauri o cualquier UI web.

## Stack (fijado; cambiar solo con justificación en docs/DECISIONS.md)

- **.NET 10 (LTS), C#**, `Nullable` habilitado, analizadores activos.
- **UI: Avalonia** (última versión estable; verificala en NuGet antes de empezar), patrón MVVM con **CommunityToolkit.Mvvm**. Sin ReactiveUI.
- **Render 2D: SkiaSharp** (el mismo Skia de Avalonia), con controles propios para lienzos y timeline (`ICustomDrawOperation` o equivalente), redibujando solo las zonas sucias.
- **Entrada/salida de imagen: Magick.NET** para leer y exportar la mayor cantidad de formatos posible. Internamente se trabaja con `SKBitmap` / buffers propios.
- **Vector:** modelo de documento propio sobre `SKPath`. Importar SVG con **Svg.Skia**. Exportar SVG (`SKSvgCanvas`), PDF (`SKDocument`) y PNG.
- **Decodificación de audio y video para preview: librerías de FFmpeg vía FFmpeg.AutoGen**, con la versión de bindings que coincida con las librerías del sistema (detectala con `ffmpeg -version` y los `.so` instalados; Mint 22 trae FFmpeg 6.1). Las librerías van incluidas con la app (D-002) y se bajan con `tools/fetch-ffmpeg.sh` o `tools\fetch-ffmpeg.ps1`.
- **Render final y exportación: el ejecutable `ffmpeg`** lanzado como proceso, con un `filter_complex` generado a partir del timeline y el progreso leído con `-progress pipe:1`. Es lo más robusto en cuanto a códecs.
- **Audio (reproducción, mezcla y grabación de micrófono): OpenAL Soft vía Silk.NET.OpenAL** (en Linux, la libopenal del sistema sobre PipeWire o PulseAudio; en Windows, la que trae `Silk.NET.OpenAL.Soft.Native`, D-028). Los tests nunca abren la salida de audio real en Windows. Si aparece un bloqueo real, proponé una alternativa en DECISIONS.md antes de cambiarla.
- **Tests: xUnit** para todo lo que no sea UI.
- No agregues dependencias pesadas sin justificarlas en DECISIONS.md. Antes de sumar una, verificá que esté mantenida y que su licencia sea compatible (MIT/Apache/BSD; LGPL enlazada dinámicamente está bien; dejá anotadas las implicancias de licencia de FFmpeg).

## Arquitectura

```
Lienzo.sln
src/Lienzo.App        UI Avalonia: shell, vistas, ViewModels, controles de lienzo y timeline
src/Lienzo.Core       modelos de documento, comandos/undo, formato de proyecto, settings (sin referencias a Avalonia)
src/Lienzo.Imaging    operaciones raster, I/O con Magick.NET, filtros
src/Lienzo.Vector     escena vectorial, herramientas de path, booleanas, import/export
src/Lienzo.Media      demux/decode con FFmpeg, caché de frames, motor de audio, motor de timeline, exportación
tests/Lienzo.*.Tests
docs/
build.sh / build.ps1   mismos comandos: build, test, run, publish, clean
```

Principios:

- `Core`, `Imaging`, `Vector` y `Media` no dependen de la UI y se pueden testear solos.
- Undo/redo con patrón comando, igual en los tres modos. Límite configurable (por defecto 100 pasos o 1 GB de memoria).
- Nada pesado en el hilo de UI: decodificación, filtros, miniaturas, formas de onda y exportación van en segundo plano y se pueden cancelar.
- Caché (miniaturas, proxies, formas de onda) en la carpeta XDG (`~/.cache/lienzo`) o en `%LOCALAPPDATA%\Lienzo\cache` en Windows.
- Formato de proyecto `.lienzo`: un zip con `manifest.json` (versionado) y recursos. Las capas raster se guardan como PNG dentro del zip. Los medios de video y audio se **referencian** por ruta, no se copian, con diálogo de "volver a vincular" si falta el archivo. Las grabaciones de voz sí se guardan junto al proyecto.

## Funcionalidades

### Shell (común)

- Pantalla de inicio: Nueva imagen, Nueva ilustración, Nuevo proyecto de video, Abrir, Recientes.
- Arrastrar y soltar archivos: abre el tipo correcto (imagen → editor raster, SVG → vector, video/audio → proyecto de video).
- Varios documentos en pestañas. Tema oscuro por defecto, con opción de claro.
- Interfaz en **español e inglés** con archivos de recursos (español por defecto).
- Atajos de teclado estándar (Ctrl+Z/Ctrl+Y, Ctrl+S, Ctrl+O, Espacio = play, S = dividir, Supr, etc.) y un panel con la lista de atajos.
- Autoguardado y recuperación tras un cierre inesperado.
- Ajustes: ruta de ffmpeg (detección automática), carpeta de caché, dispositivos de audio de entrada y salida, idioma, tema y límite de undo.
- Errores al abrir un formato: mensaje claro que diga qué falta (por ejemplo, un delegate de Magick o un códec), nunca un crash.

### Editor de imagen (raster)

- **Abrir:** JPG, PNG, WebP, GIF (primer cuadro, con aviso), BMP, TIFF, HEIC/HEIF, AVIF, ICO, PSD (capas si Magick las expone; si no, aplanado), SVG (rasterizado al tamaño elegido) y RAW de cámara si el delegate está disponible.
- **Exportar:** PNG, JPG (calidad), WebP (calidad o sin pérdida), AVIF, TIFF, BMP, ICO; opción de conservar o quitar los metadatos.
- **Lienzo:** zoom (rueda, ajustar a pantalla, 100 %), desplazamiento (Espacio+arrastrar o botón del medio), fondo de cuadros para la transparencia y reglas opcionales.
- **Capas:** crear, borrar, duplicar, reordenar, ocultar y bloquear; opacidad; modos de fusión Normal, Multiplicar, Trama, Superponer, Oscurecer y Aclarar; combinar hacia abajo y aplanar.
- **Herramientas:** mover; selección rectangular, elíptica y lazo; pincel (tamaño, dureza, opacidad); borrador; bote de pintura (tolerancia); cuentagotas; texto (fuente, tamaño, color); recorte (libre o con proporción); formas (rectángulo, elipse, línea).
- **Ajustes con vista previa en vivo:** brillo/contraste, tono/saturación, exposición, niveles, escala de grises, invertir, desenfoque gaussiano y enfoque.
- **Imagen:** redimensionar (con método de remuestreo), tamaño de lienzo, rotar 90/180 y voltear.
- **Rendimiento:** una foto de 24 MP abre y se mueve con fluidez en el hardware de referencia; el pincel no tiene retraso visible (render por tiles o regiones sucias).

### Ilustración (vector)

- Mesa de trabajo con presets (A4, carta, 1080×1080, 1920×1080) y tamaño personalizado.
- **Objetos:** rectángulo (esquinas redondeadas), elipse, línea, polígono/estrella, **pluma con curvas Bézier** (agregar, mover y convertir nodos, manejar tiradores), lápiz a mano alzada con suavizado y texto.
- **Propiedades:** relleno (sólido, degradado lineal o radial), trazo (color, grosor, guiones, extremo, unión) y opacidad.
- **Selección y transformación:** clic, marco, Shift para sumar; tiradores para mover, escalar y rotar; agrupar/desagrupar; orden en Z; alinear y distribuir; ajuste a la grilla y a otros objetos.
- **Operaciones booleanas:** unión, resta, intersección y exclusión (`SKPath.Op`).
- Panel de capas y objetos en árbol.
- **Importar:** SVG, e imágenes raster colocadas como objetos.
- **Exportar:** SVG, PDF y PNG (@1x, @2x o escala libre), con la opción de exportar solo la selección.

### Editor de video (básico, pero completo en lo básico)

- **Importar** todo lo que decodifique FFmpeg: mp4, mkv, webm, mov, avi, mp3, wav, flac, ogg, m4a; imágenes como clips fijos.
- **Biblioteca de medios** con miniatura, duración y datos técnicos.
- **Timeline:** varias pistas de video y de audio. Un clip de video entra con su audio vinculado; **"Separar audio"** lo pasa a un clip independiente en una pista de audio.
  - Arrastrar clips; recortar desde los bordes; **dividir en el cabezal (S)**, cuantas veces haga falta; borrar segmentos, con o sin cerrar el hueco (ripple); ajuste magnético; zoom del timeline.
  - Miniaturas en los clips de video y **forma de onda** en los de audio.
  - Silenciar, solo y volumen por pista; volumen y fundido de entrada/salida por clip.
- **Visor:** play/pausa, arrastrar el cabezal, avanzar cuadro a cuadro, J/K/L, resolución de vista previa (completa, 1/2, 1/4) para que sea fluido en hardware débil, y audio sincronizado con el video.
- **Grabación de voz en off (prioritaria):** elegir el micrófono, armar una pista de audio, grabar desde el cabezal **mientras se reproduce el video**, con cuenta regresiva opcional y medidor de nivel en vivo. El resultado queda como clip en la pista, guardado como WAV junto al proyecto. Opción de silenciar las demás pistas mientras se graba y ajuste de compensación de latencia.
- **Exportar:** presets MP4 H.264 + AAC (1080p, 720p), WebM VP9 + Opus y solo audio (MP3 o WAV); también resolución, fps, CRF o bitrate personalizados. Codificación por hardware (VAAPI en Intel) si está disponible, con alternativa por software. Barra de progreso y cancelación; se exporta en segundo plano sin bloquear la UI.

## Fases (en orden; no saltees ninguna)

0. **Entorno y esqueleto:** verificá `dotnet --list-sdks`, `ffmpeg -version`, las librerías libav*, libopenal y las fuentes. Escribí `docs/SETUP.md` con los comandos exactos que Mini tiene que correr para lo que falte. Creá la solución, `build.sh`/`build.ps1`, y dejá corriendo una ventana vacía.
1. **Base:** modelos de Core, undo/redo, formato `.lienzo`, shell (inicio, pestañas, ajustes, idiomas, tema, atajos), autoguardado.
2. **Editor de imagen.**
3. **Ilustración vectorial.**
4. **Video, parte 1:** importación, biblioteca, visor y edición en el timeline.
5. **Video, parte 2:** motor de audio, mezcla, formas de onda y grabación de voz en off.
6. **Exportación de video.**
7. **Pulido:** rendimiento en el hardware de referencia, recuperación ante cierres, empaquetado (Linux: publish self-contained con archivo `.desktop` e ícono, AppImage si se puede sin complicar; Windows: carpeta publicada).

Al cerrar cada fase: compila sin errores, los tests pasan, se agrega la checklist manual de esa fase en `docs/TESTING.md`, se hace un commit `phase N: ...` y se actualiza `docs/PROGRESS.md`.

## Reglas de trabajo

- **No uses `sudo`** y en Windows no instales nada sin preguntar. Si hace falta un paquete del sistema, agregalo a `docs/SETUP.md` y a la sección "Bloqueos" de `PROGRESS.md`, y seguí con lo que no dependa de eso.
- Verificá las versiones reales de los paquetes NuGet antes de usarlas; no asumas.
- Objetivos en el hardware de referencia: arranque en menos de 2 s, menos de 200 MB de RAM en reposo y UI sin congelamientos. La RAM se mide como **PSS** (`tools/measure.sh`), en reposo, con la pantalla de inicio y sin documentos abiertos; el RSS se registra también como referencia.
- Pruebas de UI: nunca sobre la sesión real de Mini (ni su mouse, ni su teclado, ni su display). Se usan un display aislado y xdotool con `tools/run-isolated.sh`, y no se crean ni borran archivos fuera del proyecto y de carpetas temporales (ver `docs/TESTING.md`). En Windows no hay display aislado: Code no maneja la UI, la prueba Mini.
- Lo que se cambie en un sistema y no se haya podido comprobar en el otro va anotado en `docs/PROGRESS.md`.
- No declares que algo funciona sin compilarlo y correr los tests. Lo de UI que no pudiste comprobar visualmente va en "Sin verificar".
- `docs/PROGRESS.md` siempre al día: fase actual, qué está hecho, **el siguiente paso exacto** y los bloqueos. Si la sesión se puede cortar por límite de uso, primero hacé commit y actualizá PROGRESS.md, para que una sesión nueva retome sin perder nada.
- Las decisiones importantes van en `docs/DECISIONS.md` (qué se decidió, por qué y qué alternativas se descartaron).
- Código claro, sin comentarios obvios y sin código muerto.

## Entrega final: `docs/RESUMEN.md` (en español)

1. Qué se hizo, módulo por módulo.
2. Cómo compilarlo y correrlo (Linux y Windows).
3. Qué falta respecto de este documento.
4. Problemas y bugs conocidos.
5. Qué quedó sin verificar.
6. Decisiones tomadas y por qué.
7. Próximos pasos sugeridos, en orden de prioridad.
