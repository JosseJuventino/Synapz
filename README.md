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
| /autoplay | Consultá el estado o elegí activar verdadero/falso desde voz. Busca otro tema del artista al finalizar la cola, si hay oyentes y no hay repetición. |
| /topmusic | Diez pistas más reproducidas desde que se habilitó el contador. No incluye radio. |
| /perfil | Pedidos reproducidos y fecha de ingreso. Acepta un miembro opcional. |
| /cumpleaños poner, borrar y lista | Guardá o actualizá tu fecha en DD/MM, quitala o mirá los cumpleaños del servidor ordenados por el más próximo. Con Administrar servidor se puede indicar el miembro para cambiar la fecha de otra persona. No guarda el año. |
| /comunidad | Con permiso Administrar servidor, seleccioná un aviso y su canal. Omití el canal para desactivarlo. |
| /panel | Abrí el dashboard. Administradores reciben por Discord un enlace privado de un uso válido 2 minutos, con sesión de 30 minutos. |
| /search juego | Buscá juegos de pago y gratuitos en Steam, Xbox y Epic Games. Los precios regionales de Epic se consultan en EGData y las promociones gratuitas directamente en Epic. |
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

Al iniciar cada pista, Synapz anuncia el título y la fuente en el último canal de texto donde recibió un pedido de música. Por ejemplo, 🟢 Spotify → 🔴 YouTube indica el origen del pedido y la plataforma que aporta el audio. Las nuevas listas conservan el enlace original de Spotify.

Para enlaces de canciones de Spotify, Synapz busca el título y el artista en la Web API si configuraste Spotify:ClientId y Spotify:ClientSecret. Si no están disponibles, consulta los metadatos públicos de la canción y, como último recurso, el título de oEmbed. El audio se busca en YouTube o SoundCloud y puede ser otra versión.

Si YouTube rechaza la consulta directa, Synapz busca el identificador del video y comprueba que coincida antes de buscar por título. El cliente TV con OAuth puede reproducir videos cuyos metadatos obtiene otro cliente de Lavalink.

## Ofertas de videojuegos

Configurá la variable de entorno `Deals__ChannelId` con el ID de un canal de texto o anuncios y reiniciá Synapz. El bot necesita ver el canal y enviar mensajes. Si el canal bloquea los envíos para @everyone, permití «Enviar mensajes» en una excepción para Synapz. No necesita administrador. Sin la variable, los avisos quedan desactivados.

Al iniciar y cada seis horas, Synapz consulta las ofertas destacadas de Steam y Xbox y las promociones gratuitas de Epic Games para El Salvador. Publica hasta dos por tienda en un solo resumen si hay novedades o precios menores. Guarda los últimos precios consultados en la carpeta local de datos de Synapz. Los avisos no abarcan todo el catálogo.

## Comunidad y dashboard

Los archivos community-*.json se guardan en el directorio local de datos de Synapz y no deben servirse como archivos web. Las felicitaciones se verifican cada cinco minutos desde las 09:00 de El Salvador. En años no bisiestos, el 29 de febrero se celebra el 28.

Para bienvenidas habilitá Server Members Intent en Discord antes de activar Community__Members=true. Panel__Guild selecciona el servidor. Panel__Welcome y Panel__Birthdays indican los canales iniciales. Los cambios posteriores se guardan por servidor. Usá Panel__Url con el origen HTTPS sin barra final.

Desde dashboard ejecutá npm ci y npm run build. Publicá únicamente dist y reenviá /api/ al servicio local http://127.0.0.1:5187/api/ conservando el encabezado Origin. La vista pública muestra miembros totales, ranking, reproducciones, estado de autoplay y ofertas. Se actualiza cada 30 segundos.

La administración privada está en /dashboard/. Para entrar desde la web, habilitá Public Client en Discord y registrá el origen HTTPS seguido de /dashboard/ como URL de retorno de OAuth2. Synapz usa PKCE y el alcance identify. También se puede entrar mediante /panel. No registres las cadenas de consulta de la URL de retorno en el proxy. Las sesiones duran 30 minutos y se invalidan al reiniciar el bot.

El selector incluye los servidores compartidos con Synapz donde el usuario tiene Administrar servidor. Las acciones de moderación, roles y canales requieren permisos adicionales del usuario y del bot y respetan la jerarquía de roles. La administración de permisos de canales cubre ver y enviar mensajes por rol. El registro conserva los últimos 250 ingresos y acciones del panel. La gráfica conserva hasta 90 días y muestra los últimos 30 días registrados. El calendario muestra únicamente día y mes de los miembros que registraron su cumpleaños.

## Diagnóstico

- Si falla la restauración con NU1301, comprobá el acceso a api.nuget.org. La instalación del nodo también necesita api.github.com y las descargas de GitHub.
- Si el nodo falla, revisá Lavalink\stdout.log y Lavalink\stderr.log. Dejá libre el puerto 2333. El gestor de YouTube integrado se desactiva para usar youtube-plugin.
- Si el bot entra pero no suena, revisá los permisos del canal, que no esté silenciado por el servidor y probá /radio con la cola vacía para aislar problemas de SoundCloud.
- Para ejecutar sin el script, iniciá Lavalink en su carpeta con SYNAPZ_AUDIO_PASSWORD y configurá Lavalink__Password en el proceso del bot con el mismo valor. Definí DISCORD_TOKEN antes de ejecutar dotnet run.
