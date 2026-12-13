# Synapz

Synapz is a self-hosted Discord bot for listening to music together and managing a server. Members share a playback queue, save personal playlists, compare game prices, and register birthdays. Server managers can configure announcements and manage members, roles, and channels through an optional Astro dashboard.

[Quick start](#quick-start) · [Commands](#commands) · [Architecture](#architecture) · [Configuration](#configuration) · [Add a feature](#add-a-feature) · [Contribute](#contribute)

## Quick start

Use a separate Discord application and a test server for development. Synapz registers commands in each server the bot joins.

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), Java 17 or later, and Git. Make sure `java` and `dotnet` are on your PATH.
2. Create a bot in the [Discord Developer Portal](https://discord.com/developers/applications). Keep the bot token private. The dashboard and third-party API keys are optional.
3. In Windows PowerShell, run the following from your development directory.

```powershell
git clone https://github.com/JosseJuventino/Synapz.git
cd Synapz
dotnet restore
.\iniciar.ps1
```

The launcher builds the bot, downloads Lavalink 4.2.2 on first use, verifies the download, and starts it on `127.0.0.1:2333` with a generated password. Enter your bot token at the hidden prompt if `DISCORD_TOKEN` is unset.

4. Open the invite link printed in the console. Give the bot **View Channel**, **Send Messages**, **Embed Links**, **Connect**, and **Speak** in the test channels.
5. Run `/ping` in a text channel. Join a regular voice channel, run `/play url:lofi hip hop`, then request a second track. Check `/queue` and try **Siguiente** on the player card. Press Ctrl+C in PowerShell to stop the bot and its audio process.

**Running without PowerShell** — Start Lavalink 4.2.2 from [Lavalink/](Lavalink/application.yml) with `SYNAPZ_AUDIO_PASSWORD` set. In a second terminal, set `Lavalink__Password` to that same value and `DISCORD_TOKEN` to your development token. Run `dotnet run --project Synapz.csproj` from the repository root. Keep the audio port private.

## Commands

Most Discord prompts and replies are in Spanish. Use the command names below as written.

| Task | Commands | What to expect |
| --- | --- | --- |
| Start listening | `/play`, `/join`, `/radio` | Search by artist and title, paste a YouTube, Spotify, or SoundCloud track link, or stream SomaFM Groove Salad. |
| Control playback | `/player`, `/pause`, `/resume`, `/skip`, `/leave` | Show the current track and controls. Leaving clears the active queue. |
| Plan the next track | `/queue`, `/shuffle`, `/loop`, `/autoplay` | See up to ten upcoming tracks. Autoplay looks for another track by the artist when the queue ends, repeat is off, and listeners remain. |
| Keep favorites | `/playlist`, `/lyrics`, `/topmusic` | Save up to 50 tracks per playlist, search Genius, or view the server’s ten most played tracks. Radio plays are excluded. |
| Meet members | `/perfil`, `/cumpleaños poner`, `/cumpleaños lista`, `/cumpleaños borrar` | View a profile or manage a birthday in `DD/MM` format. Synapz stores no birth year. |
| Find deals | `/search juego:Forza Horizon` | Compare free and paid games across Steam, Xbox, and Epic Games for El Salvador. Availability varies by store. |
| Manage the server | `/comunidad`, `/panel` | Choose announcement channels or open the dashboard. Administrative actions require appropriate Discord permissions. |
| Check a stream | `/estado` | Look up a Twitch stream when the integration is configured. |

Music controls require the same voice channel as the bot. Synapz joins self-deafened and disconnects after **two continuous minutes without human listeners**, even during playback. A returning listener resets the timer. Save a playlist before leaving if you want to keep the queue.

## Architecture

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/architecture-dark.png">
  <img src="docs/architecture.png" alt="Discord sends a play command to the .NET bot, which controls Lavalink. Lavalink looks up audio on YouTube. The bot also reads Spotify metadata, stores local JSON, and serves the Astro dashboard API.">
</picture>

[Downloadable offline diagram](docs/architecture.html) · [Light PNG](docs/architecture.png) · [Dark PNG](docs/architecture-dark.png)

Follow a Spotify request through the code to see where to make a change.

1. [MusicModule](Commands/MusicModule.cs) checks the caller’s voice channel and serializes playback operations per server.
2. [SongResolver](Music/SongResolver.cs) uses [SpotifyCatalog](Music/SpotifyCatalog.cs) to identify the track. Spotify supplies metadata. Lavalink looks for playable audio on YouTube or SoundCloud, so the recording can differ from the linked version.
3. [PlaybackAlerts](Music/PlaybackAlerts.cs) handles track events, playback counts, retries, and autoplay. [SongCard](Music/SongCard.cs) builds the Discord player UI.
4. [Community](Services/Community.cs) persists server settings and statistics. The [dashboard API](Services/Dashboard.cs) exposes public data separately from [administrative operations](Services/DashboardAdmin.cs).

The active queue and dashboard sessions live in memory. Playlists, community records, and deal history live under the runtime account’s local application data directory (`%LOCALAPPDATA%\Synapz` on Windows). Back up that directory separately and keep it outside the web root.

## Configuration

Set environment variables before starting the bot. Double underscores map to nested .NET configuration keys. Keep tokens and secrets out of Git, screenshots, and logs.

| Environment variables | Purpose |
| --- | --- |
| `DISCORD_TOKEN`, `Lavalink__Password` | Bot authentication and Lavalink access. The Windows launcher handles both interactively or automatically. |
| `Spotify__ClientId`, `Spotify__ClientSecret` | Enable Spotify Web API lookups. Public metadata is the fallback. |
| `Panel__Guild`, `Panel__Url` | Primary Discord server ID and public HTTPS origin, such as `https://bot.example.com` without a trailing slash. |
| `Community__Members` | Enable **Server Members Intent** in the Discord application before setting this to `true` for welcomes and member data. |
| `Panel__Welcome`, `Panel__Birthdays` | Initial text channel IDs for welcomes and birthday greetings. |
| `Deals__ChannelId` | Initial channel for selected new deals and price drops. The service checks offers every six hours. |
| `Twitch__ClientId`, `Twitch__ClientSecret`, `Discord__StreamChannelId` | Enable Twitch monitoring and choose the initial notification channel. |

Channel defaults apply to the server identified by `Panel__Guild` when its settings are first created. To change saved settings, use the dashboard or `/comunidad` for supported announcements. Birthday checks start at 09:00 in El Salvador. February 29 birthdays fall on February 28 in non-leap years.

### Dashboard

Install Node.js 22.23.4 or later and npm. From the repository root, run the following to work on the pages.

```sh
cd dashboard
npm ci
npm run dev
```

The Astro dev server previews the UI. For live data and sign-in, run Synapz with the panel settings above and serve the frontend and API on the same HTTPS origin.

1. Run `npm run build` inside `dashboard/`. Serve only `dashboard/dist/`. Proxy `/api/` to `http://127.0.0.1:5187/api/`, preserving the path and the `Origin` header.
2. In Discord OAuth2 settings, enable **Public Client** and register the exact redirect URL, including the trailing slash, for example `https://bot.example.com/dashboard/`. The web login uses PKCE and the `identify` scope. Avoid logging callback query strings.
3. Open `/` for public statistics or `/dashboard/` for administration. Managers can also request a private, single-use link with `/panel`. The link expires after two minutes and sessions expire after 30 minutes or a restart.

The server selector requires **Manage Server**. Role changes, moderation, and channel edits also depend on the user’s permissions, the bot’s permissions, and role hierarchy.

## Add a feature

For a first change, try adding a read-only `/about` command. Put this method inside [GeneralModule](Commands/GeneralModule.cs), alongside `PingAsync`.

```csharp
[SlashCommand("about", "Conocé las funciones de Synapz.")]
public async Task AboutAsync()
{
    await RespondAsync("Usá /play para escuchar música o /search para buscar juegos.",
        ephemeral: true);
}
```

Restart the development bot and run `/about` in your test server. Only the caller should see the response. [DiscordBotService](Services/DiscordBotService.cs) discovers interaction modules in the assembly and registers their commands per server. Registration uses `deleteMissing: false`, so removing a command from the code can leave an old registration in Discord.

For a larger change, choose the entry point that matches the behavior.

| Change | Start here | Check before submitting |
| --- | --- | --- |
| New command or button | [Commands/](Commands/) | Keep interaction handlers small. Check permissions and handle stale button clicks. |
| Playback or queue logic | [Music/](Music/) | Reuse the server lock and voice checks. Test with two listeners, an empty queue, and a listener in another channel. |
| Store integration | [GameCatalog](Services/GameCatalog.cs) and [GameDealsService](Services/GameDealsService.cs) | Check regional prices, missing results, duplicates, and price drops. |
| Background task | [Services/](Services/) | Register it in [DependencyInjection](Infraestructure/DependencyInjection.cs). Honor cancellation and isolate each server’s state. |
| Dashboard feature | [Astro pages](dashboard/src/pages/) and [DashboardAdmin](Services/DashboardAdmin.cs) | Enforce permissions in the API. Test both an authorized manager and a member without access. |

## Contribute

1. Fork the repository if you need write access, clone your fork, and branch from an up-to-date `main`.
2. Keep the change focused. Include reproduction steps for a bug or describe the user-visible behavior for a feature.
3. Run the checks below from the repository root. Run the npm steps for dashboard changes. Exercise the affected commands in a test server and document the results.
4. Review `git status` and `git diff`. Stage only the intended files, commit, and push the branch to your fork.
5. Open a [pull request against main](https://github.com/JosseJuventino/Synapz/compare). Include the motivation, configuration or permission changes, test results, and redacted screenshots for UI changes.

```sh
git switch -c feature/short-description
# Make your changes, then run the checks.
dotnet build -c Release
npm --prefix dashboard ci
npm --prefix dashboard run build
git diff --check
```

## Troubleshooting

| Symptom | First check |
| --- | --- |
| Restore fails with `NU1301` | Check connectivity to NuGet. The launcher also needs GitHub and Lavalink’s Maven repository. |
| Lavalink fails to start | Check Java, port 2333, and `Lavalink/stdout.log` and `Lavalink/stderr.log`. Manual launches need matching passwords. |
| Bot connects but stays silent | Check Speak permission, server mute, and outbound UDP. Try `/radio` with an empty queue to distinguish voice issues from track lookup failures. |
| Discord rejects `redirect_uri` | Compare the scheme, hostname, port, path, and final slash against the OAuth2 redirect registered for the same application. |
| Windows Server deployment | For a fresh x64 installation, run [instalar-servidor.ps1](instalar-servidor.ps1) as administrator. Check the Synapz scheduled task and `C:\Program Files\Synapz\logs\bot.log`. Avoid running a second instance with the same token. |
