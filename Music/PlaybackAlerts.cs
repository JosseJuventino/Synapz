using Discord;
using Discord.WebSocket;
using Lavalink4NET.Players;
using Lavalink4NET.Players.Queued;
using Lavalink4NET.Protocol.Payloads.Events;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using Synapz.Bot.Services;

namespace Synapz.Bot.Music;

public sealed class PlaybackAlerts(DiscordSocketClient client, ILogger<PlaybackAlerts> log,
    SongResolver resolver, MusicLibrary library, Community community, SongCard cards)
{
    private Community Stats => community;
    private bool HasListeners(ulong channel) => client.GetChannel(channel) is SocketVoiceChannel voice &&
        voice.ConnectedUsers.Any(u => !u.IsBot);
    private readonly ConcurrentDictionary<ulong, ulong> _channels = new();

    public void Listen(ulong guild, ulong channel) => _channels[guild] = channel;
    public void Forget(ulong guild) => _channels.TryRemove(guild, out _);

    public QueuedLavalinkPlayer Create(IPlayerProperties<QueuedLavalinkPlayer, QueuedLavalinkPlayerOptions> properties)
        => new MusicPlayer(properties, this, resolver, library, log);

    private async Task SendAsync(ulong guild, string text, Embed? embed = null, MessageComponent? controls = null)
    {
        if (!_channels.TryGetValue(guild, out var channelId) ||
            client.GetChannel(channelId) is not IMessageChannel channel) return;
        try
        {
            await channel.SendMessageAsync(text.Length > 1900 ? text[..1900] : text, embed: embed,
                allowedMentions: AllowedMentions.None, components: controls);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "No se pudo enviar el aviso de audio en {Guild}", guild);
        }
    }

    public MessageComponent Controls(SongItem song, bool paused) =>
        SongCard.Controls(song, paused, client.CurrentUser.Id);

    public Embed Card(ulong guild, ITrackQueueItem item, bool paused)
    {
        var id = (item as SongItem)?.RequestedBy ?? 0;
        IUser? requester = id == 0 ? null : client.GetGuild(guild)?.GetUser(id) ?? (IUser?)client.GetUser(id);
        var status = paused ? "En pausa" : "Sonando ahora";
        return cards.Build(item, requester, client.CurrentUser, status);
    }

    private sealed class MusicPlayer(IPlayerProperties<QueuedLavalinkPlayer, QueuedLavalinkPlayerOptions> properties,
        PlaybackAlerts alerts, SongResolver songs, MusicLibrary library, ILogger logger) : QueuedLavalinkPlayer(properties)
    {
        private readonly Queue<string> recent = new();
        protected override async ValueTask NotifyTrackStartedAsync(ITrackQueueItem track,
            CancellationToken cancellationToken = default)
        {
            await base.NotifyTrackStartedAsync(track, cancellationToken);
            if (track.Track is not { } playing) return;
            if (track is not SongItem { Request.Source: SongSource.Radio })
            {
                recent.Enqueue(playing.Identifier);
                if (recent.Count > 12) recent.Dequeue();
                try { alerts.Stats.Record(GuildId, $"{playing.SourceName}:{playing.Identifier}",
                    playing.Title, playing.Author, (track as SongItem)?.RequestedBy ?? 0); }
                catch (Exception ex) { logger.LogError(ex,"No se guardó el ranking"); }
            }
            if (track is not SongItem { Quiet: true } && alerts.Stats.Read(GuildId,s=>s.Options.Announce))
            {
                var paused = State == PlayerState.Paused;
                await alerts.SendAsync(GuildId, "", alerts.Card(GuildId, track, paused),
                    track is SongItem song ? alerts.Controls(song, paused) : null);
            }
        }

        // Se decide antes del avance automático para no interrumpir la siguiente canción.
        protected override async ValueTask NotifyTrackEndedAsync(ITrackQueueItem item, TrackEndReason reason,
            CancellationToken cancellationToken = default)
        {
            if (reason != TrackEndReason.LoadFailed)
            {
                await base.NotifyTrackEndedAsync(item, reason, cancellationToken);
                if (reason == TrackEndReason.Finished && CurrentTrack == null && Queue.IsEmpty &&
                    RepeatMode == TrackRepeatMode.None && item.Track is { IsLiveStream:false } last &&
                    alerts.HasListeners(VoiceChannelId) && alerts.Stats.Read(GuildId,s => s.Autoplay))
                {
                    try
                    {
                        var next = await songs.RelatedAsync(last, new Queue<string>(recent), cancellationToken);
                        var mutex = library.GuildLock(GuildId);
                        await mutex.WaitAsync(cancellationToken);
                        try
                        {
                            if (CurrentTrack != null || !Queue.IsEmpty || State == PlayerState.Destroyed ||
                                !alerts.HasListeners(VoiceChannelId) || !alerts.Stats.Read(GuildId,s => s.Autoplay)) return;
                            if (next != null) await PlayAsync(next, enqueue:false, cancellationToken:cancellationToken);
                            else await alerts.SendAsync(GuildId,"Autoplay no encontró otro tema del artista.");
                        }
                        finally { mutex.Release(); }
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                    { logger.LogWarning(ex,"Autoplay falló en {Guild}",GuildId); }
                }
                return;
            }

            var gate = library.GuildLock(GuildId);
            await gate.WaitAsync(cancellationToken);
            try
            {
                if (CurrentTrack != null || State == PlayerState.Destroyed) return;
                if (item is SongItem failed)
                {
                    try
                    {
                        var next = await songs.RetryAsync(failed);
                        if (next != null)
                        {
                            await PlayAsync(next, enqueue: false, cancellationToken: cancellationToken);
                            await alerts.SendAsync(GuildId, $"Probando otra versión en {next.Track.SourceName} · {next.Track.Title}");
                            return;
                        }
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        logger.LogWarning(ex, "Falló el intento alternativo de audio en {Guild}", GuildId);
                    }
                }

                // Una pista que no se puede cargar no debe quedar atrapada en /loop.
                var previous = RepeatMode;
                RepeatMode = TrackRepeatMode.None;
                try { await base.NotifyTrackEndedAsync(item, reason, cancellationToken); }
                finally { RepeatMode = previous; }
                await alerts.SendAsync(GuildId, $"No pude reproducir «{item.Track?.Title}». Omití esa pista.");
            }
            finally { gate.Release(); }
        }
    }
}
