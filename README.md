# Rhythm Desktop

Reproductor de música local para Windows, desarrollado con WPF y .NET 8.

## Requisitos
- Windows x64
- .NET 8 SDK
- FFmpeg para decodificar formatos de audio

## FFmpeg
La reproducción usa FFmpeg para convertir el audio a PCM mientras se reproduce. Esto amplía la compatibilidad con Opus/Ogg, MP3, AAC/M4A, FLAC, WAV y otros formatos.

Descarga una compilación de FFmpeg para Windows desde [gyan.dev](https://www.gyan.dev/ffmpeg/builds/) (por ejemplo, la versión essentials). Coloca `ffmpeg.exe` junto a `RhythmDesktop.exe`, o instala FFmpeg y agrega su carpeta `bin` al PATH de Windows. El ejecutable de FFmpeg no se incluye en este repositorio; se obtiene por separado de su distribuidor.

## Compilar y ejecutar
```powershell
dotnet restore
dotnet build
dotnet run
```

## Publicar
```powershell
dotnet publish -c Release -r win-x64 --self-contained true
```

Después de publicar, copia `ffmpeg.exe` a `bin\Release\net8.0-windows\win-x64\publish\` junto a `RhythmDesktop.exe`.

## Créditos
Este proyecto para escritorio se inspira en **Rhythm**, el reproductor de música para Android de [cromaguy](https://github.com/cromaguy/Rhythm). El proyecto Android original y este cliente WPF son proyectos distintos. Créditos por la inspiración y el concepto original a cromaguy.

## Notas
- FFmpeg decodifica a PCM estéreo de 48 kHz y 16 bits en tiempo real; NAudio mantiene la salida de audio y el ecualizador.
- La conversión a PCM no vuelve a comprimir ni modifica el archivo original.
- TagLibSharp lee y edita metadatos; la compatibilidad de etiquetas depende del contenedor y formato.
