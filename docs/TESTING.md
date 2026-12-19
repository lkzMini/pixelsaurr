# Pruebas manuales — Lienzo

Cada fase agrega acá su checklist de pruebas manuales (sobre todo de la UI, que no cubren los tests automáticos). Mini la recorre y marca cada ítem.

Leyenda: `[ ]` sin probar · `[x]` funciona · `[!]` falla (anotar el detalle debajo)

Hardware de referencia: Lenovo V330-15IKB, Intel UHD 620, 12 GB de RAM, Linux Mint 22.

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
