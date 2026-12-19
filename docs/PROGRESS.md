# Progreso — Lienzo

> Este archivo tiene que estar siempre al día. Una sesión nueva de Claude Code arranca leyendo `CLAUDE.md` y después este archivo.

## Fase actual

**Fase 0 — Entorno y esqueleto** (sin empezar)

## Hecho

- `CLAUDE.md` con la especificación completa.
- Estructura de `docs/` creada (PROGRESS, DECISIONS, SETUP, TESTING).
- `.gitignore` y `.editorconfig` en la raíz.
- Todavía no hay commits.

## Siguiente paso exacto

1. Hacer el primer commit con lo que ya está (`chore: initial spec and docs`).
2. Verificar el entorno: `dotnet --list-sdks`, `ffmpeg -version`, librerías `libavcodec`/`libavformat`/`libavutil`/`libswscale`/`libswresample`, `libopenal`, fuentes, y las herramientas de Magick si hacen falta.
3. Completar `docs/SETUP.md` con lo que falte y los comandos exactos.
4. Verificar en NuGet las versiones estables de Avalonia, CommunityToolkit.Mvvm, SkiaSharp, Magick.NET, Svg.Skia, FFmpeg.AutoGen, Silk.NET.OpenAL y xUnit, y anotarlas en `DECISIONS.md`.
5. Crear `Lienzo.sln`, los proyectos de `src/` y `tests/`, `build.sh` y `build.ps1`, y una ventana vacía de Avalonia que abra.
6. Cerrar la fase 0 según `CLAUDE.md` (compila, tests pasan, checklist en `TESTING.md`, commit `phase 0: ...`, actualizar este archivo).

## Bloqueos

_Ninguno registrado todavía._

## Sin verificar

_Nada todavía._

## Historial de fases

| Fase | Estado | Commit | Notas |
|------|--------|--------|-------|
| 0 — Entorno y esqueleto | pendiente | — | |
| 1 — Base | pendiente | — | |
| 2 — Editor de imagen | pendiente | — | |
| 3 — Ilustración vectorial | pendiente | — | |
| 4 — Video, parte 1 | pendiente | — | |
| 5 — Video, parte 2 (audio y voz en off) | pendiente | — | |
| 6 — Exportación de video | pendiente | — | |
| 7 — Pulido y empaquetado | pendiente | — | |
