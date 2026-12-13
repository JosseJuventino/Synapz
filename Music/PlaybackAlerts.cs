using Discord;
using Discord.WebSocket;
using Lavalink4NET.Players;
using Lavalink4NET.Players.Queued;
using Lavalink4NET.Protocol.Payloads.Events;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace Synapz.Bot.Music;

public sealed class PlaybackAlerts(DiscordSocketClient client, ILogger<PlaybackAlerts> log,
    SongResolver resolver, MusicLibrary library)
{
    private readonly ConcurrentDictionary<ulong, ulong> _channels = new();

    public void Listen(ulong guild, ulong channel) => _channels[guild] = channel;
    public void Forget(ulong guild) => _channels.TryRemove(guild, out _);

    public QueuedLavalinkPlayer Create(IPlayerProperties<QueuedLavalinkPlayer, QueuedLavalinkPlayerOptions> properties)
        => new MusicPlayer(properties, this, resolver, library, log);

    private async Task SendAsync(ulong guild, string text)
    {
        if (!_channels.TryGetValue(guild, out var channelId) ||
            client.GetChannel(channelId) is not IMessageChannel channel) return;
        try
        {
            await channel.SendMessageAsync(text.Length > 1900 ? text[..1900] : text,
                allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "No se pudo enviar el aviso de audio en {Guild}", guild);
        }
    }

    private sealed class MusicPlayer(IPlayerProperties<QueuedLavalinkPlayer, QueuedLavalinkPlayerOptions> properties,
        PlaybackAlerts alerts, SongResolver songs, MusicLibrary library, ILogger logger) : QueuedLavalinkPlayer(properties)
    {
        // Se decide antes del avance automático para no interrumpir la siguiente canción.
        protected override async ValueTask NotifyTrackEndedAsync(ITrackQueueItem item, TrackEndReason reason,
            CancellationToken cancellationToken = default)
        {
            if (reason != TrackEndReason.LoadFailed)
            {
                await base.NotifyTrackEndedAsync(item, reason, cancellationToken);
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
