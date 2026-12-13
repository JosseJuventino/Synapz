using Discord;
using Discord.WebSocket;
using Lavalink4NET;
using Lavalink4NET.Events.Players;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace Synapz.Bot.Music;

// Lavalink puede informar un fallo después de que Discord ya confirmó la solicitud.
public sealed class PlaybackAlerts(IAudioService audio, DiscordSocketClient client, ILogger<PlaybackAlerts> log)
    : IHostedService
{
    private readonly ConcurrentDictionary<ulong, ulong> _channels = new();

    public void Listen(ulong guild, ulong channel) => _channels[guild] = channel;
    public void Forget(ulong guild) => _channels.TryRemove(guild, out _);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        audio.TrackException += OnErrorAsync;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        audio.TrackException -= OnErrorAsync;
        return Task.CompletedTask;
    }

    private async Task OnErrorAsync(object sender, TrackExceptionEventArgs args)
    {
        var guild = args.Player.GuildId;
        if (!_channels.TryGetValue(guild, out var channelId) ||
            client.GetChannel(channelId) is not IMessageChannel channel) return;
        try
        {
            var title = args.Track.Title;
            if (title.Length > 150) title = title[..150];
            await channel.SendMessageAsync($"Encontré «{title}», pero la fuente no dejó reproducirla. Probá otro enlace.",
                allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "No se pudo notificar el fallo de audio en {Guild}", guild);
        }
    }
}
