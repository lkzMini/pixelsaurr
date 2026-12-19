# Preparación del entorno — Lienzo

> Claude Code completa este archivo en la fase 0, después de comprobar qué hay instalado. Code **no usa `sudo`**: los comandos que requieran permisos de administrador los corre Mini a mano.

## Linux Mint 22 (base Ubuntu 24.04) — plataforma principal

### Estado detectado

_Completar en la fase 0 con la salida real de cada comprobación._

| Componente | Comando de verificación | Resultado |
|------------|------------------------|-----------|
| .NET 10 SDK | `dotnet --list-sdks` | |
| FFmpeg (CLI) | `ffmpeg -version` | |
| Librerías libav* | `ls /usr/lib/x86_64-linux-gnu/ \| grep -E 'libav(codec\|format\|util\|filter\|device)\|libsw(scale\|resample)'` | |
| OpenAL Soft | `ls /usr/lib/x86_64-linux-gnu/ \| grep libopenal` | |
| VAAPI (Intel) | `vainfo` | |
| Fuentes | `fc-list \| wc -l` | |

### Comandos para lo que falte

_Completar en la fase 0 con los comandos exactos y verificados para Mint 22._

```bash
# (Code agrega acá los comandos apt verificados)
```

### Compilar y correr

```bash
./build.sh            # (lo crea Code en la fase 0)
```

## Fedora KDE (Wayland)

_Completar cuando se pruebe en Fedora. Ojo: Fedora trae un FFmpeg más nuevo que Mint, así que los bindings de FFmpeg.AutoGen pueden necesitar otra versión. Además, el FFmpeg completo viene de RPM Fusion._

## Windows 11

_Completar: cómo instalar el SDK de .NET 10, de dónde bajar los binarios compartidos de FFmpeg (build "shared", la misma versión mayor que los bindings) y dónde ponerlos, y cómo conseguir OpenAL Soft._

```powershell
.\build.ps1           # (lo crea Code en la fase 0)
```
