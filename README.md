# Synapz

Synapz es un bot de Discord que hosteás vos mismo, para escuchar música en grupo y administrar tu server. Los miembros comparten una cola de reproducción, guardan sus playlists, comparan precios de juegos y registran su cumpleaños. Si querés, también podés usar un dashboard en Astro para configurar anuncios y manejar miembros, roles y canales.

[Arrancar rápido](#arrancar-rápido) · [Comandos](#comandos) · [Arquitectura](#arquitectura) · [Configuración](#configuración) · [Agregar una feature](#agregar-una-feature) · [Contribuir](#contribuir)

## Arrancar rápido

Para desarrollar, usá una aplicación de Discord aparte y un server de prueba. Synapz registra los comandos en cada server al que entra.

1. Instalá el [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), Java 17 o más nuevo, y Git. Asegurate de que `java` y `dotnet` estén en el PATH.
2. Creá un bot en el [Discord Developer Portal](https://discord.com/developers/applications). No compartás el token con nadie. El dashboard y las API keys de terceros son opcionales.
3. Desde PowerShell en Windows, corré esto en tu carpeta de desarrollo:

```powershell
git clone https://github.com/JosseJuventino/Synapz.git
cd Synapz
dotnet restore
.\iniciar.ps1
```

El launcher compila el bot, baja Lavalink 4.2.2 la primera vez, verifica la descarga y lo levanta en `127.0.0.1:2333` con una contraseña generada. Si no tenés `DISCORD_TOKEN` seteado, te lo pide (no se ve lo que escribís).

4. Abrí el link de invitación que sale en la consola. Dale al bot **View Channel**, **Send Messages**, **Embed Links**, **Connect** y **Speak** en los canales de prueba.
5. Corré `/ping` en un canal de texto. Metete a un canal de voz normal, tirá `/play url:lofi hip hop` y pedí otra canción. Revisá `/queue` y probá **Siguiente** en la tarjeta del player. Para apagar el bot y el audio, Ctrl+C en PowerShell.

**Sin PowerShell**: levantá Lavalink 4.2.2 desde [Lavalink/](Lavalink/application.yml) con `SYNAPZ_AUDIO_PASSWORD` seteado. En otra terminal, poné `Lavalink__Password` con ese mismo valor y `DISCORD_TOKEN` con tu token de desarrollo. Después `dotnet run --project Synapz.csproj` desde la raíz del repo. No expongás el puerto de audio.

## Comandos

Casi todo lo que dice el bot en Discord está en español. Los nombres de los comandos usalos tal cual aparecen abajo.

| Para qué | Comandos | Qué hace |
| --- | --- | --- |
| Poner música | `/play`, `/join`, `/radio` | Buscá por artista y canción, pegá un link de YouTube, Spotify o SoundCloud, o poné SomaFM Groove Salad. |
| Controlar lo que suena | `/player`, `/pause`, `/resume`, `/skip`, `/leave` | Muestra la canción actual y los controles. Si lo sacás, se borra la cola. |
| Ver qué sigue | `/queue`, `/shuffle`, `/loop`, `/autoplay` | Muestra hasta diez canciones en cola. Autoplay busca otra del mismo artista cuando se acaba la cola, si el repeat está apagado y todavía hay gente escuchando. |
| Guardar favoritas | `/playlist`, `/lyrics`, `/topmusic` | Hasta 50 canciones por playlist, letras de Genius y el top 10 del server. La radio no cuenta. |
| Conocer a la gente | `/perfil`, `/cumpleaños poner`, `/cumpleaños lista`, `/cumpleaños borrar` | Ver perfiles y manejar tu cumple en formato `DD/MM`. No se guarda el año. |
| Buscar ofertas | `/search juego:Forza Horizon` | Compara juegos gratis y de pago en Steam, Xbox y Epic Games para El Salvador. Lo que aparece depende de cada tienda. |
| Administrar el server | `/comunidad`, `/panel` | Elegí los canales de anuncios o abrí el dashboard. Lo administrativo pide los permisos de Discord correspondientes. |
| Ver un stream | `/estado` | Busca un stream de Twitch, si la integración está configurada. |

Para controlar la música tenés que estar en el mismo canal de voz que el bot. Synapz entra ensordecido y se sale después de **dos minutos seguidos sin nadie escuchando**, aunque esté sonando algo. Si alguien vuelve, el contador se reinicia. Si querés conservar la cola, guardala como playlist antes de salir.

## Arquitectura

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/architecture-dark.png">
  <img src="docs/architecture.png" alt="Discord le manda un comando de play al bot en .NET, que controla Lavalink. Lavalink busca el audio en YouTube. El bot también lee metadata de Spotify, guarda JSON local y sirve la API del dashboard en Astro.">
</picture>

[Diagrama descargable offline](docs/architecture.html) · [PNG claro](docs/architecture.png) · [PNG oscuro](docs/architecture-dark.png)

Seguí una petición de Spotify por el código para ver dónde tocar:

1. [MusicModule](Commands/MusicModule.cs) revisa el canal de voz de quien lo llamó y pone en fila las operaciones de reproducción por server.
2. [SongResolver](Music/SongResolver.cs) usa [SpotifyCatalog](Music/SpotifyCatalog.cs) para identificar la canción. Spotify da la metadata; Lavalink busca el audio en YouTube o SoundCloud, así que la versión que suena puede no ser la misma del link.
3. [PlaybackAlerts](Music/PlaybackAlerts.cs) maneja los eventos de las canciones, los conteos, los reintentos y el autoplay. [SongCard](Music/SongCard.cs) arma la UI del player en Discord.
4. [Community](Services/Community.cs) guarda la config y las estadísticas del server. La [API del dashboard](Services/Dashboard.cs) expone los datos públicos aparte de las [operaciones de admin](Services/DashboardAdmin.cs).

La cola activa y las sesiones del dashboard viven en memoria. Las playlists, los datos de la comunidad y el historial de ofertas se guardan en la carpeta de datos locales de la cuenta que corre el bot (`%LOCALAPPDATA%\Synapz` en Windows). Hacé backup de esa carpeta por aparte y no la metás en el web root.

## Configuración

Seteá las variables de entorno antes de arrancar el bot. Los dobles guiones bajos se mapean a llaves anidadas de configuración de .NET. Nada de tokens ni secretos en Git, capturas o logs.

| Variables | Para qué |
| --- | --- |
| `DISCORD_TOKEN`, `Lavalink__Password` | Autenticación del bot y acceso a Lavalink. El launcher de Windows se encarga de las dos, pidiéndolas o generándolas. |
| `Spotify__ClientId`, `Spotify__ClientSecret` | Activan las búsquedas con la Web API de Spotify. Si no están, usa la metadata pública. |
| `Panel__Guild`, `Panel__Url` | ID del server principal y el origen HTTPS público, tipo `https://bot.example.com` sin slash al final. |
| `Community__Members` | Antes de ponerlo en `true` para bienvenidas y datos de miembros, activá **Server Members Intent** en la app de Discord. |
| `Panel__Welcome`, `Panel__Birthdays` | IDs iniciales de los canales de bienvenida y de cumpleaños. |
| `Deals__ChannelId` | Canal inicial para ofertas nuevas y bajadas de precio. Revisa cada seis horas. |
| `Twitch__ClientId`, `Twitch__ClientSecret`, `Discord__StreamChannelId` | Activan el monitoreo de Twitch y el canal inicial de avisos. |

Los canales por defecto aplican al server de `Panel__Guild` solo cuando se crea su configuración por primera vez. Para cambiar algo ya guardado, usá el dashboard o `/comunidad` para los anuncios que lo soportan. Los cumpleaños se revisan desde las 09:00 hora de El Salvador. Si cumplís el 29 de febrero, en años no bisiestos te toca el 28.

### Dashboard

Necesitás Node.js 22.23.4 o más nuevo y npm. Para trabajar en las páginas, desde la raíz del repo:

```sh
cd dashboard
npm ci
npm run dev
```

El dev server de Astro te deja ver la UI. Para datos reales y login, corré Synapz con la config del panel de arriba y serví el frontend y la API en el mismo origen HTTPS.

1. Corré `npm run build` dentro de `dashboard/`. Serví solo `dashboard/dist/`. Hacé proxy de `/api/` a `http://127.0.0.1:5187/api/`, manteniendo el path y el header `Origin`.
2. En la config de OAuth2 de Discord, activá **Public Client** y registrá el redirect exacto, con todo y el slash final, por ejemplo `https://bot.example.com/dashboard/`. El login usa PKCE y el scope `identify`. No logueés los query strings del callback.
3. Entrá a `/` para ver las estadísticas públicas o a `/dashboard/` para administrar. Los admins también pueden pedir un link privado de un solo uso con `/panel`. El link vence en dos minutos y la sesión en 30 minutos o al reiniciar el bot.

Para el selector de servers necesitás **Manage Server**. Cambiar roles, moderar y editar canales también depende de tus permisos, los del bot y la jerarquía de roles.

## Agregar una feature

Para empezar, probá agregar un comando `/about` de solo lectura. Poné este método dentro de [GeneralModule](Commands/GeneralModule.cs), al lado de `PingAsync`:

```csharp
[SlashCommand("about", "Conocé las funciones de Synapz.")]
public async Task AboutAsync()
{
    await RespondAsync("Usá /play para escuchar música o /search para buscar juegos.",
        ephemeral: true);
}
```

Reiniciá el bot de desarrollo y corré `/about` en tu server de prueba. La respuesta solo la ve quien la pidió. [DiscordBotService](Services/DiscordBotService.cs) encuentra los módulos de interacción en el assembly y registra sus comandos por server. Como el registro usa `deleteMissing: false`, si borrás un comando del código puede quedar registrado en Discord.

Para algo más grande, arrancá desde donde toca según lo que querés cambiar:

| Cambio | Empezá en | Revisá antes de mandarlo |
| --- | --- | --- |
| Comando o botón nuevo | [Commands/](Commands/) | Handlers pequeños. Revisá permisos y manejá clicks en botones viejos. |
| Lógica de reproducción o cola | [Music/](Music/) | Reusá el lock por server y las validaciones de voz. Probá con dos personas, con la cola vacía y con alguien en otro canal. |
| Integración con tiendas | [GameCatalog](Services/GameCatalog.cs) y [GameDealsService](Services/GameDealsService.cs) | Revisá precios regionales, resultados vacíos, duplicados y bajadas de precio. |
| Tarea en segundo plano | [Services/](Services/) | Registrala en [DependencyInjection](Infraestructure/DependencyInjection.cs). Respetá la cancelación y aislá el estado de cada server. |
| Feature del dashboard | [Páginas de Astro](dashboard/src/pages/) y [DashboardAdmin](Services/DashboardAdmin.cs) | Validá los permisos en la API. Probá con un admin y con un miembro sin acceso. |

## Contribuir

1. Si no tenés permiso de escritura, hacé fork, cloná tu fork y sacá una rama desde `main` actualizado.
2. Que el cambio sea puntual. Si es un bug, poné cómo reproducirlo; si es una feature, explicá qué va a ver el usuario.
3. Corré los checks de abajo desde la raíz del repo (los de npm si tocaste el dashboard). Probá los comandos afectados en un server de prueba y anotá los resultados.
4. Revisá `git status` y `git diff`. Agregá solo los archivos que tocan, hacé commit y pusheá la rama a tu fork.
5. Abrí un [pull request contra main](https://github.com/JosseJuventino/Synapz/compare). Poné el porqué, cualquier cambio de config o permisos, los resultados de las pruebas y capturas (sin datos sensibles) si hay cambios de UI.

```sh
git switch -c feature/short-description
# Hacé tus cambios y después corré los checks.
dotnet build -c Release
npm --prefix dashboard ci
npm --prefix dashboard run build
git diff --check
```

## Problemas comunes

| Qué pasa | Revisá primero |
| --- | --- |
| El restore falla con `NU1301` | La conexión a NuGet. El launcher también necesita GitHub y el repo Maven de Lavalink. |
| Lavalink no levanta | Java, el puerto 2333, y `Lavalink/stdout.log` y `Lavalink/stderr.log`. Si lo levantás a mano, las contraseñas tienen que coincidir. |
| El bot se conecta pero no suena | El permiso Speak, si está muteado en el server y el UDP de salida. Probá `/radio` con la cola vacía para saber si es la voz o la búsqueda de canciones. |
| Discord rechaza el `redirect_uri` | Compará esquema, hostname, puerto, path y slash final con el redirect registrado en esa misma app. |
| Deploy en Windows Server | En una instalación x64 limpia, corré [instalar-servidor.ps1](instalar-servidor.ps1) como administrador. Revisá la tarea programada de Synapz y `C:\Program Files\Synapz\logs\bot.log`. No corrás dos instancias con el mismo token. |
## Avisos de TikTok LIVE

Con Node.js 24 o superior disponible en el PATH del servicio, ejecuta desde la raíz del proyecto y también desde la carpeta publicada tras cada despliegue limpio:

```sh
npm ci --prefix Integrations/TikTok --omit=dev --ignore-scripts
```

En **Directos**, elige el canal compartido con Twitch y guarda hasta 20 usuarios de TikTok separados por comas. Una lista vacía desactiva las consultas. El conector no oficial consulta cada minuto y puede verse afectado por cambios o bloqueos de TikTok. El bot recuerda la última sala avisada por cuenta y servidor en memoria. Al reiniciar puede volver a anunciar un directo activo.

Logos de [Twitch](https://img.icons8.com/color/96/twitch.png) y [TikTok](https://img.icons8.com/color/96/tiktok.png) de [Icons8](https://icons8.com/).
