# Pruebas manuales — Lienzo

Cada fase agrega acá su checklist de pruebas manuales (sobre todo de la UI, que no cubren los tests automáticos). Mini la recorre y marca cada ítem.

Leyenda: `[ ]` sin probar · `[x]` funciona · `[!]` falla (anotar el detalle debajo)

Hardware de referencia: Lenovo V330-15IKB, Intel Core i5-8250U, Intel UHD 620, 12 GB de RAM, Linux Mint 22.3 (X11).

## Cómo prueba Code la UI (display aislado)

Code **nunca** maneja la sesión real de Mini (ni su mouse, ni su teclado, ni su display `:0`). Para toda prueba interactiva usa `tools/run-isolated.sh`:

```bash
tools/run-isolated.sh start               # Xvfb en un DISPLAY libre (:90, :91, …), 1366×768, render por software
tools/run-isolated.sh xdo mousemove 220 300 click 1
tools/run-isolated.sh xdo key ctrl+n
tools/run-isolated.sh type "texto"
tools/run-isolated.sh shot /ruta/temporal/captura.png
tools/run-isolated.sh stop
tools/run-isolated.sh gpu-check           # qué backend de render usa la app de verdad
tools/run-isolated.sh start --gpu         # gamescope headless: Xwayland sobre la GPU real, sin ventana visible
```

- `HOME`, `XDG_CONFIG_HOME`, `XDG_STATE_HOME`, `XDG_CACHE_HOME` y `XDG_RUNTIME_DIR` apuntan a una carpeta temporal (`$LIENZO_UI_DIR`, por defecto `/tmp/lienzo-ui`). La app corre con un D-Bus de sesión privado (`dbus-run-session`), así que los diálogos de archivo, el portal y el llavero se abren en ese display aislado y nunca en el escritorio de Mini.
- Xvfb no tiene GPU: ahí Avalonia dibuja por software. Sirve para probar el comportamiento y sacar capturas. Para medir rendimiento o verificar la GPU se usa `--gpu` (gamescope con el backend headless), que no permite capturas.
- Los archivos de prueba se crean solo dentro del proyecto o de carpetas temporales.
- Para ver el backend en la sesión real, Mini puede abrir Ajustes → "Render" o correr `lienzo --render-info` (imprime el backend del primer cuadro y sale).

---

## Fase 0 — Entorno y esqueleto

Automático (Code lo corrió el 2026-12-19 en el hardware de referencia): compila en Debug y Release con 0 warnings y 0 errores; 29/29 tests pasan.

- [ ] `./build.sh` compila sin errores ni warnings.
- [ ] `./build.sh test` termina con `failed: 0` (incluye los tests de entorno: FFmpeg 6.1, OpenAL, Magick.NET, Svg.Skia).
- [ ] `./build.sh run` abre una ventana titulada "Lienzo" (desde la fase 1 mide 1240×680), centrada en la pantalla.
- [ ] La ventana usa el tema oscuro (fondo oscuro, texto "Lienzo" gris en el centro).
- [ ] La ventana se puede mover, redimensionar (no baja de 800×500), maximizar y cerrar con la X; al cerrarla, el proceso termina (la terminal vuelve al prompt).
- [ ] Arranque: con `./build.sh build Release` y después `src/Lienzo.App/bin/Release/net10.0/lienzo`, la ventana aparece en menos de 2 s. (Code midió 1,55 s.)
- [ ] Memoria en reposo: `ps -o rss= -C lienzo` muestra menos de 200 MB. (Code midió unos 180 MB: está cerca del límite, ver PROGRESS.md.)
- [ ] `./build.sh publish` genera `publish/linux-x64/lienzo` y ese ejecutable abre la ventana.
- [ ] Windows 11: ver la checklist "Windows 11" al final.

---

## Fase 1 — Base (shell, documentos, undo, formato, ajustes, autoguardado)

Automático (Code lo corrió el 2026-12-19 en el hardware de referencia): compila en Debug y Release con 0 warnings; 127/127 tests pasan (Core 60, Imaging 26, Media 15, Vector 1, App 25). Los ítems marcados con ✔︎ Code ya los probó en vivo manejando la app con XTest (clics y teclas reales sobre X11), con carpetas XDG temporales. Igual conviene repasarlos.

Para no mezclar con tu configuración real, podés probar con carpetas temporales:

```bash
XDG_CONFIG_HOME=/tmp/lz/c XDG_STATE_HOME=/tmp/lz/s XDG_CACHE_HOME=/tmp/lz/k ./build.sh run
```

**Pantalla de inicio y pestañas**
- [ ] ✔︎ Arranca en español, con tema oscuro y la pestaña "Inicio" (sin botón de cerrar).
- [ ] ✔︎ "Nueva imagen…" abre el diálogo (nombre, ancho, alto, fondo); Enter crea el documento en una pestaña nueva.
- [ ] "Nueva ilustración…": elegir cada preset (A4, Carta, 1080 × 1080, Full HD) y "Personalizado" (aparecen ancho y alto).
- [ ] "Nuevo proyecto de video…": 1080p o 720p y los fps; se crea con "Video 1" y "Audio 1".
- [ ] Con varias pestañas: Ctrl+PageDown / Ctrl+PageUp las recorren; la ✕ de cada pestaña la cierra.

**Deshacer y rehacer**
- [ ] ✔︎ "Agregar capa" agrega una capa, la pestaña muestra "•" y el título de la ventana también.
- [ ] ✔︎ Ctrl+Z deshace; el menú Editar muestra "Deshacer: Agregar capa" y "Rehacer: Agregar capa".
- [ ] Ctrl+Y y Ctrl+Shift+Z rehacen.
- [ ] Al volver con Ctrl+Z hasta el estado guardado, desaparece el "•".
- [ ] En Ajustes, poné "Pasos de deshacer" en 3, agregá 5 capas y comprobá que Ctrl+Z deshace solo 3.

**Guardar y abrir**
- [ ] ✔︎ Ctrl+S en un documento nuevo abre "Guardar como"; al guardar, la pestaña toma el nombre del archivo y desaparece el "•".
- [ ] ✔︎ El `.lienzo` es un zip con `manifest.json` y una PNG por capa (`unzip -l archivo.lienzo`).
- [ ] Ctrl+Shift+S guarda una copia con otro nombre.
- [ ] Cerrá la pestaña, abrí el archivo con Ctrl+O: vuelven las mismas capas.
- [ ] ✔︎ El archivo aparece en "Recientes" (en el inicio y en Archivo → Abrir reciente); si lo borrás del disco, figura como "(no se encuentra)" y deshabilitado.
- [ ] Abrir un archivo que ya está abierto solo cambia a su pestaña.
- [ ] Abrir un `.lienzo` dañado (por ejemplo, un `.txt` renombrado) muestra "no es un proyecto de Lienzo válido" y la app sigue funcionando.
- [ ] ✔︎ Abrir una imagen, un SVG o un video muestra un mensaje que dice en qué fase llega, sin crashear.

**Arrastrar y soltar**
- [ ] Arrastrar un `.lienzo` desde el gestor de archivos (Nemo) a la ventana lo abre.
- [ ] Arrastrar varios archivos a la vez abre todos (y avisa por los que todavía no se soportan).

**Cerrar con cambios**
- [ ] ✔︎ Ctrl+Q con cambios sin guardar pregunta "Guardar / No guardar / Cancelar"; "Guardar" guarda y sale.
- [ ] "Cancelar" deja la app abierta; "No guardar" sale sin guardar.
- [ ] Lo mismo al cerrar la ventana con la X y al cerrar una pestaña con cambios.

**Autoguardado y recuperación**
- [ ] ✔︎ Con un documento modificado, esperá un minuto, matá la app (`pkill -9 lienzo`) y volvé a abrirla: aparece "Recuperar documentos" con el título, la hora y la ruta.
- [ ] ✔︎ "Recuperar seleccionados" abre el documento con los cambios y marcado como modificado ("•").
- [ ] "Descartar todos" borra los autoguardados (no vuelven a aparecer en el próximo arranque).
- [ ] Cerrar el diálogo de recuperación con la X o Esc no borra nada: vuelve a aparecer en el próximo arranque.
- [ ] Con dos ventanas de Lienzo abiertas a la vez, ninguna ofrece recuperar los documentos de la otra.
- [ ] Una salida normal no deja nada en `~/.local/state/lienzo/autosave/`.

**Ajustes (Ctrl+,)**
- [ ] ✔︎ Cambiar el idioma a English y guardar: toda la interfaz pasa a inglés al instante, menús incluidos.
- [ ] ✔︎ Cambiar el tema a Claro: se aplica al instante. También desde Ver → Tema oscuro / Tema claro.
- [ ] ✔︎ Audio: la lista de salida muestra "Predeterminado del sistema" y tu placa de sonido. Revisá también la lista de entrada (micrófono).
- [ ] "Detectar" en ffmpeg muestra "Funciona: /usr/bin/ffmpeg (ffmpeg version 6.1.1…)". Una ruta inválida muestra el aviso de que no se encontró.
- [ ] Los ajustes persisten al reiniciar (`~/.config/lienzo/settings.json`).
- [ ] Si `settings.json` está dañado (escribí basura adentro), al arrancar avisa y lo renombra a `settings.json.corrupt`.

**Atajos**
- [ ] ✔︎ F1 abre el panel de atajos; Esc o F1 lo cierran.
- [ ] Probar cada atajo de la lista.

**Rendimiento (hardware de referencia)**
- [ ] `./build.sh publish` y después `tools/measure.sh`: la ventana aparece en menos de 2 s (Code midió ~0,83 s) y el RSS en reposo queda por debajo de 200 MB (Code midió ~181 MB RSS y ~122 MB PSS). En la columna "heavy libs" no aparecen Magick, libav ni OpenAL.

---

> **2026-12-19, prueba manual de Mini (sesión real, con GPU) de los builds de las fases 2 y 3:** funcionan pincel, zoom, fotos del celular, ajustes, pluma, lápiz, booleanas y exportaciones. Están marcados `[x]` los ítems de esas áreas; el resto de cada checklist sigue sin probar.

## Fase 2a — Lienzo raster, capas, abrir/exportar y operaciones de imagen

Automático (Code lo corrió el 2026-12-19): compila con 0 warnings y pasan 202 tests (incluyen los modos de fusión contra valores calculados a mano, el undo por tiles con 24 MP, abrir y exportar todos los formatos generables y rotar, voltear, lienzo y redimensionar). Los ítems con ✔︎ Code los probó en un display aislado (Xvfb, render por software).

**Abrir**
- [ ] ✔︎ Abrir un JPEG grande (Archivo → Abrir, o `lienzo foto.jpg`): aparece una superposición "Abriendo…" y después la imagen ajustada a la ventana.
- [x] Probar con fotos reales tuyas: JPG de celular (debe salir derecho, sin rotar), PNG con transparencia, WebP, GIF animado (avisa que abrió el primer cuadro), BMP, TIFF, ICO.
- [ ] HEIC/HEIF y AVIF de un celular. Un RAW de cámara (DNG, CR2, NEF…), si tenés. Un PSD con capas: deberían verse las capas con sus nombres.
- [ ] SVG: pide el tamaño (con proporción) y lo abre rasterizado.
- [ ] Un archivo dañado (por ejemplo, un `.jpg` que en realidad es texto) muestra un mensaje claro, sin crash.
- [ ] "Cancelar" en la superposición mientras abre una imagen muy grande: no se abre nada.

**Lienzo**
- [x] Rueda del mouse: zoom centrado en el cursor; la barra de estado muestra el % y la posición en píxeles.
- [x] Botón del medio y arrastrar desplaza. También Espacio + arrastrar con el botón izquierdo.
- [ ] Shift + rueda desplaza en horizontal y Ctrl + rueda en vertical.
- [ ] Ctrl+0 ajusta a la pantalla, Ctrl+1 va al 100 %, Ctrl+= y Ctrl+- acercan y alejan.
- [ ] ✔︎ Reglas arriba y a la izquierda, con los números del zoom actual; Ctrl+R las oculta.
- [ ] Una imagen con transparencia muestra el fondo de cuadros.
- [ ] Con zoom alto (800 % o más) se ven los píxeles nítidos; alejado, la imagen se ve suave, sin "dientes".
- [x] Con una foto de 24 MP, el zoom y el desplazamiento se sienten fluidos en tu notebook.

**Capas**
- [ ] ✔︎ "+" agrega una capa arriba de la seleccionada; Ctrl+J la duplica ("… copia").
- [ ] ↑ y ↓ cambian el orden; "✕" la borra (no deja borrar la última).
- [ ] El ojo oculta y muestra; el candado bloquea (en la fase 2b las herramientas no pintan sobre capas bloqueadas).
- [ ] Cambiar el nombre desde el cuadro de texto.
- [ ] Opacidad: al arrastrar el slider la imagen se actualiza en vivo; un Ctrl+Z deshace todo el arrastre de una vez.
- [ ] Modos de fusión: con una capa de color sobre una foto, probar Multiplicar, Trama, Superponer, Oscurecer y Aclarar.
- [ ] Combinar hacia abajo (Ctrl+E) y Capa → Aplanar imagen; los dos se deshacen con Ctrl+Z.

**Imagen**
- [ ] ✔︎ Rotar 90° a la derecha y Ctrl+Z.
- [ ] Rotar 90° a la izquierda, 180° y voltear horizontal y vertical.
- [ ] Tamaño de imagen (Ctrl+Alt+I): con "Mantener proporción" el alto sigue al ancho; probar los 4 métodos (vecino más cercano sobre una imagen chica para ver píxeles nítidos).
- [ ] Tamaño de lienzo (Ctrl+Alt+C): agrandar con la posición en una esquina y relleno blanco; achicar recorta.

**Exportar (Ctrl+Shift+E)**
- [x] Exportar a PNG, JPEG (con una calidad baja se nota la diferencia), WebP con y sin pérdida, AVIF, TIFF, BMP e ICO, y abrir cada archivo en otro visor.
- [x] JPEG de una imagen con transparencia: el diálogo avisa y el resultado tiene fondo blanco.
- [x] Foto de celular con "Conservar metadatos": el archivo exportado conserva fecha, cámara, etc. (por ejemplo con `exiftool` o las propiedades del archivo). Sin la opción, no tiene EXIF.
- [ ] La barra de estado muestra "Exportado en …".

**Guardar**
- [ ] Guardar como `.lienzo` una foto con varias capas, opacidades y modos; cerrar y volver a abrir: queda todo igual.

---

## Fase 2b — Herramientas y ajustes

Automático (Code lo corrió el 2026-12-19): compila con 0 warnings y pasan 241 tests. Los ítems con ✔︎ Code los probó en un display aislado (Xvfb, render por software).

**Herramientas** (barra de la izquierda; la tecla entre paréntesis las elige)
- [x] Pincel (B): pintar con el mouse; cambiar tamaño, dureza y opacidad arriba. `[` y `]` achican y agrandan. Con opacidad 50 %, repasar el mismo lugar en un mismo trazo no lo oscurece más. Shift+clic traza una recta desde el final del trazo anterior.
- [x] **Fluidez:** con una foto de 24 MP y un pincel de 50–300 px, el trazo sigue al mouse sin retraso visible.
- [ ] Borrador (E): deja transparente (se ve el fondo de cuadros).
- [ ] ✔︎ Selección rectangular (M): aparece el contorno punteado. Probar también elíptica (O) y lazo (L). Shift al empezar suma, Alt resta.
- [ ] Clic sin arrastrar con una herramienta de selección deselecciona. Ctrl+A, Ctrl+D y Ctrl+Shift+I (invertir) desde el teclado y desde el menú Editar.
- [ ] Con una selección activa, el pincel, el borrador, el bote y los ajustes solo afectan lo seleccionado. Supr borra el contenido seleccionado.
- [ ] Mover (V): arrastrar mueve la capa en vivo; con selección, mueve lo seleccionado y el contorno. Las flechas mueven 1 px (Shift: 10 px).
- [ ] ✔︎ Bote (G): rellena la zona parecida al punto del clic; probar tolerancia 0 y 100, y "Contiguo" desactivado.
- [ ] Cuentagotas (I): clic toma el color frontal; clic derecho, el de fondo.
- [ ] ✔︎ Texto (T): clic en la imagen, escribir, elegir fuente, tamaño, negrita y color, y Aceptar. Ctrl+Z lo quita.
- [ ] ✔︎ Recorte (C): arrastrar un marco (se oscurece lo de afuera); Enter o "Recortar" aplica, Esc o "Cancelar" lo descarta. Probar las proporciones 1:1 y 16:9 (arrastrando más alto que ancho, la proporción se da vuelta).
- [ ] ✔︎ Formas (U): rectángulo, elipse y línea; con y sin "Relleno"; Shift hace cuadrado/círculo o línea a 45°.
- [ ] Colores: abrir el selector del color frontal y del de fondo; X los intercambia y D vuelve a negro y blanco.
- [ ] Una capa bloqueada u oculta no se pinta y la barra de estado dice por qué.
- [ ] Las letras de herramienta funcionan después de cerrar un diálogo o de hacer clic en el panel de capas, pero no mientras escribís el nombre de la capa.

**Ajustes** (Imagen → Ajustes)
- [x] Tono y saturación: al mover un slider la imagen cambia en vivo; "Cancelar" la deja como estaba.
- [x] Brillo y contraste, Exposición, Niveles, Desenfoque gaussiano y Enfocar: vista previa en vivo, "Restablecer" y "Aceptar" (un solo Ctrl+Z lo deshace).
- [x] Escala de grises e Invertir se aplican directo.
- [x] Con una foto de 24 MP, mover los sliders no congela la ventana.
- [x] Desmarcar "Vista previa" muestra la imagen original; marcarla vuelve a mostrar el ajuste.

**Atajos**
- [ ] F1 muestra el grupo nuevo "Herramientas de imagen" con las letras de cada herramienta.

## Fase 3a — Ilustración: formas, selección y organización

Los ítems con ✔︎ ya los comprobó Code en el display aislado (Xvfb). Igual conviene repetirlos con el mouse real.

**Dibujar y seleccionar**
- [ ] ✔︎ Nueva ilustración → A4: se ve la mesa de trabajo con sombra.
- [ ] ✔︎ Rectángulo (M), elipse (L), línea (U) y polígono/estrella (Y): arrastrar crea la forma y queda seleccionada. Shift hace proporciones iguales.
- [ ] ✔︎ Con la flecha (V): un clic selecciona y arrastrar mueve. Un solo Ctrl+Z deshace todo el arrastre.
- [ ] ✔︎ Un tirador de esquina escala; afuera de una esquina, rota. La forma no se deforma al rotar y escalar.
- [ ] Un marco desde un lugar vacío selecciona lo que toca. Shift suma o quita.
- [ ] La línea fina se puede elegir haciendo clic cerca, también con zoom de 10 % y de 800 %.
- [ ] Una elipse sin relleno solo se elige por su borde.
- [ ] Esc durante un arrastre lo cancela. Las flechas mueven 1 pt y con Shift 10 pt. Alt+arrastrar duplica.

**Organizar**
- [ ] ✔︎ Ctrl+A y Ctrl+G agrupan. Ctrl+Shift+G desagrupa.
- [ ] Ctrl+] y Ctrl+[ cambian el orden; con Shift va al frente o al fondo.
- [ ] Los botones de alinear y distribuir de la barra funcionan con 3 objetos.
- [ ] Ajustar a objetos muestra guías al mover. Ajustar a la grilla con 10 pt se engancha.

**Propiedades y árbol**
- [ ] Relleno sólido, degradado lineal y radial (cambiar el ángulo y los colores). Sin relleno.
- [ ] Trazo: color, grosor, guiones ("4 2"), extremo, unión y opacidad.
- [ ] X, Y, ancho, alto y rotación desde el panel. Radio de esquinas y número de puntas de la estrella.
- [ ] ✔︎ Renombrar en el árbol: Ctrl+A y Supr borran el texto del campo, no la selección.
- [ ] El ojo oculta y el candado impide seleccionar. Las capas se agregan y se borran.

**Archivo**
- [ ] Guardar como `.lienzo`, cerrar y abrir: la escena vuelve editable (grupos, degradados, rotaciones).
- [ ] ✔︎ Cierre forzado: la recuperación restaura la ilustración.

## Fase 3b — Pluma, lápiz, texto, booleanas, importar y exportar

Los ítems con ✔︎ ya los comprobó Code en Xvfb.

**Pluma y nodos**
- [x] Pluma (P): clic agrega una esquina, arrastrar saca tiradores, Enter termina. Un clic sobre el primer nodo cierra la forma.
- [x] Retroceso borra el último nodo; Esc o doble clic terminan.
- [x] Selección directa (A): clic en una forma muestra los nodos; arrastrar un nodo lo mueve y un Ctrl+Z lo deshace.
- [x] Alt+clic en un nodo lo pasa de esquina a suave; Alt+arrastrar un tirador rompe la simetría.
- [x] Doble clic sobre un segmento agrega un nodo; "Borrar nodos" y Supr los quitan.
- [x] Un rectángulo rotado se puede editar por nodos (se convierte en trazado sin moverse).

**Lápiz y texto**
- [x] Lápiz (N): un trazo cerrado cerca del inicio queda cerrado. Con más suavizado salen menos nodos.
- [ ] ✔︎ Texto (T): clic, escribir y Aceptar. El tamaño está en pt.
- [ ] Doble clic sobre un texto lo edita. Fuente, tamaño, negrita, cursiva y alineación desde el panel.

**Booleanas**
- [x] Elipse + rectángulo → Restar el frente: la curva se conserva.
- [x] Unión, intersección y exclusión. Convertir en trazado una estrella rotada.

**Importar y exportar**
- [ ] ✔︎ Abrir un `.svg`: se abre como ilustración editable, con nombres en español.
- [ ] Un SVG con filtros o máscaras avisa qué se salteó.
- [ ] Colocar archivo: un SVG entra como grupo; un PNG o JPG como imagen.
- [x] Exportar (Ctrl+Shift+E): el diálogo muestra opciones según el formato y el tamaño en px.
- [x] Exportar SVG y abrirlo en Firefox o Inkscape. Con "convertir texto en trazados" el texto queda como contorno.
- [x] Exportar PDF y ver en el visor que el texto se puede seleccionar (fuente incrustada).
- [x] Exportar PNG @2x y con fondo transparente. "Solo la selección" recorta al objeto.

**Escena grande**
- [ ] ✔︎ Abrir la escena de 2000 objetos: la lista de capas responde; expandir un grupo, clic y Ctrl+clic.
- [x] Zoom y desplazamiento con el mouse real: se sienten fluidos.


## Fase 4a — Video: modelo, importación, biblioteca y visor

Antes de probar: `tools/fetch-ffmpeg.sh` y compilar. Para comprobar con tus propios videos, ponelos en `samples/local/`.

**Importar y biblioteca**
- [ ] ✔︎ Archivo → Importar medios (Ctrl+I) con un mp4: aparece en la biblioteca con miniatura, duración y datos (resolución, códec, fps, audio).
- [ ] Importar mkv, webm, mov, avi, mp3, wav, flac, ogg y m4a: todos entran (los de audio sin miniatura de video).
- [ ] Importar una imagen: queda como clip fijo de 5 s.
- [ ] Abrir un video desde el inicio, con Abrir o arrastrándolo a la ventana: crea un proyecto del tamaño y fps del video con el clip en la línea de tiempo.
- [ ] Un archivo que no es medio, o corrupto, muestra un mensaje claro y no cierra la app.
- [ ] La segunda vez que se importa el mismo archivo, la miniatura sale al instante (caché en `~/.cache/lienzo/library`).
- [ ] Doble clic sobre un medio, o "Agregar a la línea de tiempo": entra con su audio vinculado en la pista de audio.

**Visor**
- [ ] ✔︎ Espacio reproduce y pausa; el cabezal avanza y el tiempo coincide con el video.
- [ ] ✔︎ Clic y arrastre en la regla o en las pistas mueve el cabezal; la imagen sigue sin trabarse.
- [ ] ←/→ avanza un cuadro; Shift+←/→, 10 cuadros; Inicio y Fin saltan a los extremos.
- [ ] L reproduce; L varias veces sube a 2× y 4×. J reproduce hacia atrás (lento con GOP largo, esperado). K pausa.
- [ ] Vista previa 1/2 y 1/4: la imagen baja de resolución y la reproducción sigue fluida. Con 1080p, ver "cuadros perdidos" en la línea de estado.
- [ ] Un video con GOP largo o velocidad variable: arrastrar el cabezal cae siempre en el cuadro pedido.
- [ ] El audio todavía **no suena** (fase 5).

**Proyecto**
- [ ] Guardar y reabrir el `.lienzo`: la línea de tiempo vuelve igual.
- [ ] Renombrar o mover un video y reabrir el proyecto: aparece "Volver a vincular" con la lista de faltantes; "Buscar…" elige uno, "Buscar en carpeta…" resuelve varios.
- [ ] Cancelar el diálogo deja los clips en la línea de tiempo, sin imagen, y avisa.

**Pistas**
- [ ] Agregar pista de video y de audio desde los botones.

## Fase 4b — Edición en la línea de tiempo

Probá con `publish/fase4/lienzo un_video.mp4`. Todo se puede deshacer con Ctrl+Z.

**Selección y movimiento**
- [ ] ✔︎ Clic en un clip lo selecciona (borde amarillo); Shift o Ctrl+clic suma o quita. Clic en el vacío deselecciona y mueve el cabezal.
- [ ] ✔︎ Arrastrar un clip lo mueve; su audio vinculado va con él. No se superpone con sus vecinos.
- [ ] Arrastrar un clip de video a otra pista de video (agregá una con "Agregar pista de video"); no entra en una pista de audio.
- [ ] Imán: al acercar el borde del clip a 8 px del cabezal, de otro clip o del 0, se pega.
- [ ] Varios clips seleccionados se mueven juntos.

**Recortar y dividir**
- [ ] ✔︎ Arrastrar el borde izquierdo o derecho de un clip lo recorta (el cursor cambia); no pasa del largo del medio ni de los vecinos. El audio vinculado se recorta igual.
- [ ] ✔︎ S divide en el cabezal (o el botón "Dividir"); con clips seleccionados, solo esos. Repetirlo muchas veces no mueve los cortes (caen en cuadros exactos).
- [ ] Sin clip bajo el cabezal, S avisa y no hace nada.

**Borrar**
- [ ] ✔︎ Supr borra los clips seleccionados (y su pareja vinculada) y deja el hueco.
- [ ] ✔︎ Shift+Supr, o "Borrar y cerrar hueco", corre lo que sigue hacia la izquierda.
- [ ] "Separar audio": después se puede borrar o mover el video sin el audio (y al revés).

**Zoom y miniaturas**
- [ ] Ctrl+rueda acerca y aleja en el cursor; los botones − y + y "Ajustar" también; la rueda sola desplaza.
- [ ] ✔︎ Los clips de video muestran miniaturas que cambian con el contenido; al acercar el zoom se ven más. La segunda vez que abrís el proyecto salen al instante (caché `~/.cache/lienzo/filmstrips`).
- [ ] Ctrl+Z / Ctrl+Y deshacen y rehacen cada operación (mover, recortar, dividir, borrar) de un solo paso.
- [ ] Guardar y reabrir conserva los cortes y las posiciones exactas.
- [ ] Con un video propio de 1080p: reproducir con vista previa 1/2 y 1/4 sin saltos; mirá "cuadros perdidos" en la barra del visor.

---

## Fase 5e — Controles de audio

Automático (Code, 2026-12-21): 454/454 tests en verde. Para probar a mano: `./build.sh run`, con un video con sonido y un archivo de música.

- [ ] Abrir el video, importar la música y agregarla a la línea de tiempo en una segunda pista de audio ("Agregar pista de audio", después arrastrar el clip).
- [ ] Reproducir y mover el volumen de una pista: cambia enseguida, sin cortes ni chasquidos.
- [ ] M silencia la pista y S deja sonando solo las marcadas, también mientras se reproduce.
- [ ] Clic en el clip de video: el volumen de "Propiedades del clip" afecta a su sonido.
- [ ] Poner 2 s de entrada y 2 s de salida: el sonido sube al empezar y baja al terminar.
- [ ] Ctrl+Z y Ctrl+Y deshacen y rehacen cada cambio, y los controles se mueven solos.
- [ ] Guardar, cerrar y reabrir: se conservan los valores.

---

## Windows 11 (adaptación, D-028)

Automático (Code lo corrió el 2026-12-21): `.\build.ps1 test` pasa los 454 tests, `build Release` y `publish` sin warnings. Code **no abrió la app**: en Windows no hay display aislado.

- [ ] `.\publish\win-x64\lienzo.exe` abre la pantalla de inicio sin ventana de consola.
- [ ] Ajustes: "Detectar" encuentra `ffmpeg.exe`; aparecen los dispositivos de salida y los micrófonos; "Render" dice GPU.
- [ ] Abrir una foto, pintar con el pincel, deshacer, guardar `.lienzo` y exportar PNG y JPG.
- [ ] Ilustración: rectángulo, pluma, texto y exportar SVG y PDF.
- [ ] Video: importar un mp4 y un mp3, ver miniaturas y formas de onda, reproducir con Espacio. El sonido sale y va sincronizado.
- [ ] Reproducir un video de 60 fps: el contador de cuadros perdidos del visor se queda cerca de 0.
- [ ] La checklist de la fase 5e (controles de audio).
- [ ] Elegir otro dispositivo de salida en Ajustes y reproducir.
- [ ] Arrastrar y soltar un archivo desde el Explorador; abrir uno con la ruta como argumento.
- [ ] Rutas con espacios, acentos y "ñ" (abrir, guardar, miniaturas).
- [ ] Matar la app con cambios sin guardar (Administrador de tareas) y recuperar al volver a abrir.
- [ ] El código de tiempo del visor no "baila" al reproducir (fuente monoespaciada).

