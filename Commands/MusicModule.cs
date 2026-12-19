using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Lavalink4NET;
using Lavalink4NET.DiscordNet;
using Lavalink4NET.Players;
using Lavalink4NET.Players.Queued;
using Lavalink4NET.Tracks;
using Microsoft.Extensions.Logging;
using Synapz.Bot.Music;
using Synapz.Bot.Services;

namespace Synapz.Bot.Commands;

[RequireContext(ContextType.Guild)]
public sealed class MusicModule(IAudioService audio, MusicLibrary library, SongResolver resolver, SpotifyCatalog spotify,
    PlaybackAlerts alerts, ILogger<MusicModule> logger, Community community, SongCard cards)
    : InteractionModuleBase<SocketInteractionContext>
{
    private sealed record PlayerCard(Embed Embed, MessageComponent Controls);

    private PlayerCard ActiveCard(QueuedLavalinkPlayer player, SongItem item)
    {
        var paused = player.State == PlayerState.Paused;
        return new(alerts.Card(Context.Guild.Id, item, paused), alerts.Controls(item, paused));
    }

    [SlashCommand("play", "Reproducí una canción o una lista pública de Spotify (hasta 50 canciones).", runMode: RunMode.Async)]
    public Task PlayAsync([Summary("url", "Nombre y artista o enlace de YouTube, Spotify o SoundCloud")] string url) =>
        PlayOneAsync(url);

    [SlashCommand("radio", "Agregá la radio Groove Salad de SomaFM a la cola.", runMode: RunMode.Async)]
    public Task RadioAsync() => PlayOneAsync(MusicLibrary.Radio);

    private Task PlayOneAsync(string query) => RunAsync<object>(async () =>
    {
        var song = SongRequest.Parse(query);
        if (song is null)
            return "Escribí el nombre o pegá un enlace HTTPS de YouTube, SoundCloud o Spotify (canción o lista pública).";
        if (song.Source == SongSource.SpotifyPlaylist)
            return await PlaySpotifyPlaylistAsync(song.Value);
        var track = await resolver.ResolveAsync(song);
        if (track is null) return "No encontré esa canción. Probá con el título y el artista o con otro enlace.";
        var player = await PlayerAsync(join: true);
        if (player is null) return JoinError;
        alerts.Listen(Context.Guild.Id, Context.Channel.Id);
        var idle = player.CurrentTrack is null && player.Queue.IsEmpty;
        var item = track with { RequestedBy = Context.User.Id, Quiet = idle };
        var position = await player.PlayAsync(item);
        if (position == 0) return ActiveCard(player, item);
        return cards.Build(item, Context.User, Context.Client.CurrentUser, $"En cola · #{position}");
    });

    private async Task<string> PlaySpotifyPlaylistAsync(string id)
    {
        if (await spotify.PlaylistAsync(id) is not { } list)
            return "No pude leer la lista de Spotify. Revisá que sea pública y que el enlace siga vigente.";
        if (list.Tracks.Count == 0) return "La lista no contiene canciones disponibles.";

        QueuedLavalinkPlayer? player = null;
        var added = 0;
        // Resolve small batches concurrently, but enqueue in the original Spotify order.
        foreach (var batch in list.Tracks.Chunk(3))
        {
            var items = await Task.WhenAll(batch.Select(x => resolver.ResolveAsync(x.Song, x.Info)));
            foreach (var item in items)
            {
                if (item is null) continue;
                if (player is null)
                {
                    player = await PlayerAsync(join: true);
                    if (player is null) return JoinError;
                    alerts.Listen(Context.Guild.Id, Context.Channel.Id);
                }
                await player.PlayAsync(item with { RequestedBy = Context.User.Id });
                added++;
            }
        }
        var limit = list.Count > MusicLibrary.MaxTracks ? $" Solo busqué las primeras {MusicLibrary.MaxTracks}." : "";
        return $"Agregué {added} de {list.Count} pistas de {list.Name}.{limit}";
    }

    [SlashCommand("autoplay", "Continuá con música similar al terminar la cola.", runMode: RunMode.Async)]
    public Task AutoplayAsync(bool? activar = null) => RunAsync(() =>
    {
        var id = Context.Guild.Id;
        if (activar.HasValue) community.Update(id,s => s.Autoplay = activar.Value);
        return Task.FromResult(community.Read(id,s => s.Autoplay)
            ? "Autoplay activo. Al terminar la cola buscaré otro tema del artista."
            : "Autoplay desactivado. Usá /autoplay activar:True para encenderlo.");
    });

    [SlashCommand("join", "Conectá a Synapz a tu canal de voz.", runMode: RunMode.Async)]
    public Task JoinAsync() => RunAsync(async () =>
        await PlayerAsync(join: true) is null ? JoinError : "Conectado. Usá /play para poner música.");

    [SlashCommand("leave", "Desconectá a Synapz y vaciá la cola.", runMode: RunMode.Async)]
    public Task LeaveAsync() => ControlAsync(async player =>
    {
        await player.DisconnectAsync();
        alerts.Forget(Context.Guild.Id);
        return "Salí del canal de voz.";
    });

    [SlashCommand("pause", "Pausá la canción actual.", runMode: RunMode.Async)]
    public Task PauseAsync() => ControlAsync(PausePlayerAsync);
    private static async Task<string> PausePlayerAsync(QueuedLavalinkPlayer player)
    {
        if (player.CurrentTrack is null) return Empty;
        if (player.State == PlayerState.Paused) return "Ya está en pausa.";
        await player.PauseAsync();
        return "⏸️ En pausa.";
    }

    [SlashCommand("resume", "Continuá la reproducción.", runMode: RunMode.Async)]
    public Task ResumeAsync() => ControlAsync(ResumePlayerAsync);
    private static async Task<string> ResumePlayerAsync(QueuedLavalinkPlayer player)
    {
        if (player.State != PlayerState.Paused) return "No hay música en pausa.";
        await player.ResumeAsync();
        return "▶️ Reproducción reanudada.";
    }

    [SlashCommand("skip", "Saltá a la siguiente canción.", runMode: RunMode.Async)]
    public Task SkipAsync() => ControlAsync(SkipPlayerAsync);
    private static async Task<string> SkipPlayerAsync(QueuedLavalinkPlayer player)
    {
        if (player.CurrentTrack is null) return Empty;
        await player.SkipAsync();
        return player.CurrentTrack is { } track ? $"▶️ {Title(track)}" : "Se terminó la cola.";
    }

    [SlashCommand("queue", "Mirá qué está sonando y qué sigue.", runMode: RunMode.Async)]
    public Task QueueAsync() => ControlAsync(ShowQueueAsync);
    private static Task<string> ShowQueueAsync(QueuedLavalinkPlayer player)
    {
        static string Line(ITrackQueueItem? item) => SongItem.Describe(item) is var m
            ? Format.Sanitize(Limit(m.Artist.Length > 0 ? $"{m.Title} · {m.Artist}" : m.Title, 120)) : "";
        var next = player.Queue.Take(10).Select((item, i) => $"`{i + 1}.` {Line(item)}");
        return Task.FromResult($"**Sonando** {Line(player.CurrentItem)}\n" +
            (player.Queue.Count == 0 ? "La cola está vacía." : $"**Siguen** ({player.Queue.Count})\n" + string.Join("\n", next)));
    }

    [SlashCommand("player", "Mostrá la canción actual y sus controles.", runMode: RunMode.Async)]
    public Task PlayerCardAsync() => RunAsync<object>(async () =>
    {
        var player = await PlayerAsync();
        if (player?.CurrentItem is not SongItem current) return Empty;
        return ActiveCard(player, current);
    });

    [ComponentInteraction("music:*:*", runMode: RunMode.Async)]
    public Task MusicButtonAsync(string action, string id) => RunAsync<string>(async () =>
    {
        var player = await PlayerAsync();
        if (player?.CurrentItem is not SongItem current) return Empty;
        if (action == "queue") return await ShowQueueAsync(player);
        if (current.ControlId != id) return "Esa canción ya terminó. Usá /player para ver la actual.";
        switch (action)
        {
            case "toggle":
            case "pause":
            case "resume":
                if (action == "resume" || (action == "toggle" && player.State == PlayerState.Paused))
                    await ResumePlayerAsync(player);
                else await PausePlayerAsync(player);
                break;
            case "skip": return await SkipPlayerAsync(player);
            default: return "Control desconocido.";
        }
        var card = ActiveCard(player, current);
        await Context.Interaction.ModifyOriginalResponseAsync(m =>
        {
            m.Embed = card.Embed;
            m.Components = card.Controls;
        });
        return string.Empty;
    }, privateReply: true);

    [SlashCommand("shuffle", "Mezclá las canciones pendientes.", runMode: RunMode.Async)]
    public Task ShuffleAsync() => ControlAsync(async player =>
    {
        if (player.Queue.Count < 2) return "Necesitás al menos dos canciones pendientes.";
        await player.Queue.ShuffleAsync();
        return "🔀 Cola mezclada.";
    });

    [SlashCommand("loop", "Elegí qué querés repetir.", runMode: RunMode.Async)]
    public Task LoopAsync([Choice("Canción", "cancion"), Choice("Cola", "cola"), Choice("Desactivar", "off")] string modo)
        => ControlAsync(player =>
        {
            player.RepeatMode = modo switch
            {
                "cancion" => TrackRepeatMode.Track,
                "cola" => TrackRepeatMode.Queue,
                _ => TrackRepeatMode.None
            };
            return Task.FromResult($"🔁 Repetición · {modo}");
        });

    [SlashCommand("lyrics", "Buscá la letra en Genius por título o por la canción actual.", runMode: RunMode.Async)]
    public Task LyricsAsync(string? cancion = null)
    {
        static string Link(string text) => $"[Buscar letra en Genius](https://genius.com/search?q={Uri.EscapeDataString(text)})";
        if (!string.IsNullOrWhiteSpace(cancion))
            return RespondAsync(Link(Limit(cancion.Trim(), 140)), ephemeral: true);
        return ControlAsync(player => Task.FromResult(player.CurrentTrack is { } track ? Link(Title(track)) : Empty));
    }

    [SlashCommand("playlist", "Guardá la canción y la cola, consultá tus listas o agregá una a la cola.", runMode: RunMode.Async)]
    public Task PlaylistAsync(
        [Choice("Guardar o reemplazar", "guardar"), Choice("Reproducir", "reproducir"), Choice("Ver listas", "ver")] string accion,
        string? nombre = null) => RunAsync(async () =>
    {
        var guild = Context.Guild.Id;
        var user = Context.User.Id;
        var lists = await library.ReadAsync(guild, user);
        if (accion == "ver")
            return lists.Count == 0 ? "Todavía no tenés listas." : string.Join("\n", lists.Select(x => $"{x.Key} ({x.Value.Length})"));
        var name = nombre?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(name) || name.Length > 40) return "Dale un nombre de hasta 40 caracteres.";
        if (accion == "guardar")
        {
            var player = await PlayerAsync();
            if (player?.CurrentTrack is not { } current) return Empty;
            if (player.Queue.Count >= MusicLibrary.MaxTracks) return "La lista admite hasta 50 canciones.";
            var urls = player.Queue.Select(SongItem.SaveUrl)
                .Prepend(SongItem.SaveUrl(player.CurrentItem)).ToArray();
            if (urls.Any(url => !SongRequest.CanSave(url)))
                return "Hay una pista sin enlace guardable.";
            await library.SaveAsync(guild, user, name, urls);
            return $"Guardé {name} con {urls.Length} pistas.";
        }

        if (!lists.TryGetValue(name, out var tracks)) return "No encontré esa lista.";
        QueuedLavalinkPlayer? target = null;
        var added = 0;
        foreach (var url in tracks.Take(MusicLibrary.MaxTracks))
        {
            if (SongRequest.Parse(url) is not { Source: not SongSource.Search } song) continue;
            var track = await resolver.ResolveAsync(song);
            if (track is null) continue;
            target ??= await PlayerAsync(join: true);
            if (target is null) return JoinError;
            alerts.Listen(guild, Context.Channel.Id);
            await target.PlayAsync(track with { RequestedBy = Context.User.Id });
            added++;
        }
        return $"Agregué {added} de {tracks.Length} pistas de {name}.";
    });

    private const string Empty = "No hay música sonando. Usá /play.";
    private const string JoinError = "No pude entrar. Revisá que siga en tu canal y tenga permiso para conectar y hablar.";
    private static string Limit(string value, int max) => value.Length <= max ? value : value[..max] + "…";
    private static string Title(LavalinkTrack? track) => track is null ? "Sin pista" : Limit($"{track.Title} · {track.Author}", 130);

    private Task ControlAsync(Func<QueuedLavalinkPlayer, Task<string>> action) =>
        RunAsync(async () => await PlayerAsync() is { } player ? await action(player) : Empty);

    private async Task<QueuedLavalinkPlayer?> PlayerAsync(bool join = false)
    {
        var channel = (Context.User as SocketGuildUser)?.VoiceChannel;
        if (channel is null || Context.Guild.CurrentUser.VoiceChannel is { } room && room.Id != channel.Id)
            return null;
        var options = new PlayerRetrieveOptions(ChannelBehavior: join ? PlayerChannelBehavior.Join : PlayerChannelBehavior.None);
        var factory = PlayerFactory.Create<QueuedLavalinkPlayer, QueuedLavalinkPlayerOptions>(alerts.Create);
        var result = await audio.Players.RetrieveAsync(Context, factory, static voice =>
        {
            voice.SelfDeaf = true;
            voice.SelfMute = false;
        }, options);
        return result.IsSuccess && result.Player.VoiceChannelId == channel.Id ? result.Player : null;
    }

    private Task RunAsync(Func<Task<string>> action) => RunAsync<object>(async () => await action());

    // La acción devuelve texto o una tarjeta (Embed).
    private async Task RunAsync<T>(Func<Task<T>> action, bool privateReply = false)
    {
        if (privateReply && Context.Interaction is SocketMessageComponent component)
            await component.DeferAsync();
        else await DeferAsync();
        var gate = library.GuildLock(Context.Guild.Id);
        object message;
        if (!await gate.WaitAsync(TimeSpan.FromSeconds(60)))
            message = "Sigo procesando otra solicitud. Probá en unos segundos.";
        else
        {
            try
            {
                var channel = (Context.User as SocketGuildUser)?.VoiceChannel;
                if (channel is null || channel is SocketStageChannel)
                    message = "Entrá primero a un canal de voz normal.";
                else if (Context.Guild.CurrentUser.VoiceChannel is { } room && room.Id != channel.Id)
                    message = "Entrá al canal donde estoy reproduciendo música.";
                else if (Context.Guild.CurrentUser.GetPermissions(channel) is not { ViewChannel: true, Connect: true, Speak: true })
                    message = "Necesito permisos para ver el canal, conectar y hablar.";
                else
                    message = (await action())!;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error de música en {GuildId}", Context.Guild.Id);
                message = "No pude completar el comando. Revisá Lavalink y la disponibilidad de la pista.";
            }
            finally { gate.Release(); }
        }
        if (message is "") return;
        if (message is PlayerCard active)
            await FollowupAsync(embed: active.Embed, components: active.Controls, allowedMentions: AllowedMentions.None);
        else if (message is Embed card) await FollowupAsync(embed: card, allowedMentions: AllowedMentions.None);
        else await FollowupAsync(Limit((string)message, 1950), ephemeral: privateReply, allowedMentions: AllowedMentions.None);
    }
}
