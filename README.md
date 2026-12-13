# Synapz

Bot de Discord con música compartida por servidor y avisos opcionales de Twitch.

## Arranque en Windows

1. Instalá el SDK de .NET 10 y Java 17 o posterior. Abrí PowerShell en la carpeta de Synapz.csproj.
2. Ejecutá `.\iniciar.ps1`. El script compila, descarga Lavalink 4.2.2 de GitHub la primera vez, verifica el SHA-256 y espera a que responda en 127.0.0.1:2333. La contraseña de audio se genera en cada arranque.
3. Si no existe la variable DISCORD_TOKEN, ingresá el token del bot en el campo oculto de PowerShell. No lo guardés en el repositorio. El script usa el entorno Development por defecto para cargar los secretos de Twitch.
4. Si Synapz todavía no está en el servidor, abrí el enlace de invitación que aparece en la consola y elegí tu servidor. Verificá que pueda ver el canal, enviar mensajes, conectarse y hablar.
5. Entrá a un canal de voz normal y probá `/play url:lofi hip hop`. Para comprobar la cola, agregá otra canción, ejecutá `/queue` y después `/skip`. Usá Ctrl+C en la consola para cerrar el bot y su proceso de audio.

## Primera instalación en Windows Server x64

1. Instalá el SDK .NET 10 y Java 17 o posterior para todos los usuarios. Java debe estar en el PATH del sistema. El servidor necesita acceso a NuGet, GitHub, maven.lavalink.dev, Discord, las fuentes de música y salida UDP para voz.
2. Extraé el paquete y abrí PowerShell como administrador en esa carpeta. Ejecutá `.\instalar-servidor.ps1` e ingresá el token del bot cuando se solicite. Se guarda cifrado con DPAPI de la máquina y permisos restringidos. El instalador se detiene si ya existe Synapz en Program Files o una tarea del mismo nombre.
3. Revisá la tarea programada Synapz y el archivo `C:\Program Files\Synapz\logs\bot.log`. El instalador espera la conexión a Discord. El proceso corre como Servicio local y arranca al encender Windows. No iniciés otra copia del bot con el mismo token.
4. Probá en Discord primero una canción por nombre y después `/play url:https://youtu.be/dQw4w9WgXcQ` y `/play url:https://open.spotify.com/track/4uLU6hMCjMI75M1A2tKUQC`. Verificá el audio y el orden con `/queue` y `/skip`.

La instalación no copia secretos locales de Twitch o Spotify. Para usar las integraciones opcionales configurá los valores de producción en appsettings.Production.json en la carpeta protegida del bot y reiniciá la tarea. Twitch utiliza Twitch:ClientId, Twitch:ClientSecret y Discord:StreamChannelId.

## Comandos

| Comando | Uso |
| --- | --- |
| /join y /leave | Entrar o salir y descartar la cola. /play también conecta automáticamente. |
| /play url | Buscar por nombre en YouTube y después en SoundCloud, o pegar un enlace HTTPS de YouTube, Spotify o SoundCloud. Se admite una canción por pedido. |
| /pause y /resume | Pausar y continuar. |
| /skip | Pasar a la siguiente pista. |
| /queue | Mostrar la canción actual y las siguientes 10. |
| /shuffle | Mezclar las pistas pendientes. |
| /loop | Repetir la canción, repetir la cola o desactivar la repetición. |
| /playlist | Guardar la pista actual y la cola con un nombre, ver las listas propias o agregar una lista a la cola. El mismo nombre reemplaza la lista. |
| /lyrics | Abrir una búsqueda en Genius por título o por pista actual. |
| /radio | Agregar Groove Salad de SomaFM. Al ser una transmisión continua, usá /skip para pasar al siguiente tema. |

Los controles son para quienes están en el mismo canal de voz. Cada lista admite hasta 50 pistas y se guarda en %LOCALAPPDATA%\Synapz\playlists por servidor y usuario. La cola activa es temporal.

Para enlaces de canciones de Spotify, Synapz busca el título y el artista en la Web API si configuraste Spotify:ClientId y Spotify:ClientSecret. Si no están disponibles, consulta los metadatos públicos de la canción y, como último recurso, el título de oEmbed. El audio se busca en YouTube o SoundCloud y puede ser otra versión. Las playlists guardan la versión encontrada.

Si YouTube rechaza la consulta directa, Synapz busca el identificador del video y comprueba que coincida antes de buscar por título. El cliente TV con OAuth puede reproducir videos cuyos metadatos obtiene otro cliente de Lavalink.

## Diagnóstico

- Si falla la restauración con NU1301, comprobá el acceso a api.nuget.org. La instalación del nodo también necesita api.github.com y las descargas de GitHub.
- Si el nodo falla, revisá Lavalink\stdout.log y Lavalink\stderr.log. Dejá libre el puerto 2333. El gestor de YouTube integrado se desactiva para usar youtube-plugin.
- Si el bot entra pero no suena, revisá los permisos del canal, que no esté silenciado por el servidor y probá /radio con la cola vacía para aislar problemas de SoundCloud.
- Para ejecutar sin el script, iniciá Lavalink en su carpeta con SYNAPZ_AUDIO_PASSWORD y configurá Lavalink__Password en el proceso del bot con el mismo valor. Definí DISCORD_TOKEN antes de ejecutar dotnet run.
