# Pruebas manuales — Lienzo

Cada fase agrega acá su checklist de pruebas manuales (sobre todo de la UI, que no cubren los tests automáticos). Mini la recorre y marca cada ítem.

Leyenda: `[ ]` sin probar · `[x]` funciona · `[!]` falla (anotar el detalle debajo)

Hardware de referencia: Lenovo V330-15IKB, Intel Core i5-8250U, Intel UHD 620, 12 GB de RAM, Linux Mint 22.3 (X11).

---

## Fase 0 — Entorno y esqueleto

Automático (Code lo corrió el 2026-12-19 en el hardware de referencia): compila en Debug y Release con 0 warnings y 0 errores; 29/29 tests pasan.

- [ ] `./build.sh` compila sin errores ni warnings.
- [ ] `./build.sh test` termina con `failed: 0` (incluye los tests de entorno: FFmpeg 6.1, OpenAL, Magick.NET, Svg.Skia).
- [ ] `./build.sh run` abre una ventana titulada "Lienzo", de 1280×800, centrada en la pantalla.
- [ ] La ventana usa el tema oscuro (fondo oscuro, texto "Lienzo" gris en el centro).
- [ ] La ventana se puede mover, redimensionar (no baja de 800×500), maximizar y cerrar con la X; al cerrarla, el proceso termina (la terminal vuelve al prompt).
- [ ] Arranque: con `./build.sh build Release` y después `src/Lienzo.App/bin/Release/net10.0/lienzo`, la ventana aparece en menos de 2 s. (Code midió 1,55 s.)
- [ ] Memoria en reposo: `ps -o rss= -C lienzo` muestra menos de 200 MB. (Code midió unos 180 MB: está cerca del límite, ver PROGRESS.md.)
- [ ] `./build.sh publish` genera `publish/linux-x64/lienzo` y ese ejecutable abre la ventana.
- [ ] Windows 11: `.\build.ps1` y `.\build.ps1 run` (sin probar; los tests de FFmpeg y OpenAL van a fallar hasta seguir los pasos de Windows en SETUP.md).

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
