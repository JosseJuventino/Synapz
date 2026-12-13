using System.Collections.Concurrent;
using Discord;
using Discord.WebSocket;
using Lavalink4NET;
using Lavalink4NET.Players.Queued;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Synapz.Bot.Music;

public sealed class EmptyVoiceChannelService(DiscordSocketClient client, IAudioService audio,
    MusicLibrary library, PlaybackAlerts alerts, ILogger<EmptyVoiceChannelService> log) : BackgroundService
{
    private readonly ConcurrentDictionary<ulong, long> emptySince = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    // Incluso una visita entre dos comprobaciones reinicia la espera.
    private Task VoiceChanged(SocketUser user, SocketVoiceState before, SocketVoiceState after)
    {
        if (before.VoiceChannel?.Id != after.VoiceChannel?.Id)
        {
            if (!user.IsBot && after.VoiceChannel is { } joined && joined.Guild.CurrentUser.VoiceChannel?.Id == joined.Id)
                emptySince.TryRemove(joined.Guild.Id, out _);
            if (user.Id == client.CurrentUser.Id && before.VoiceChannel is { } left)
                emptySince.TryRemove(left.Guild.Id, out _);
        }
        return Task.CompletedTask;
    }

    private bool Alone(SocketGuild guild, SocketVoiceChannel room) =>
        client.ConnectionState == ConnectionState.Connected && ((IGuild)guild).Available &&
        guild.CurrentUser.VoiceChannel?.Id == room.Id && !room.ConnectedUsers.Any(u => !u.IsBot);

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        client.UserVoiceStateUpdated += VoiceChanged;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                if (client.ConnectionState != ConnectionState.Connected)
                {
                    emptySince.Clear();
                    continue;
                }
                foreach (var guild in client.Guilds)
                {
                    try { await CheckAsync(guild); }
                    catch (Exception ex)
                    {
                        emptySince.TryRemove(guild.Id, out _);
                        log.LogWarning(ex, "No pude comprobar el canal de voz en {Guild}", guild.Id);
                    }
                }
            }
        }
        finally { client.UserVoiceStateUpdated -= VoiceChanged; }
    }

    private async Task CheckAsync(SocketGuild guild)
    {
        if (guild.CurrentUser?.VoiceChannel is not { } room || !Alone(guild, room))
        {
            emptySince.TryRemove(guild.Id, out _);
            return;
        }
        var start = emptySince.GetOrAdd(guild.Id, Environment.TickCount64);
        if (Environment.TickCount64 - start < Timeout.TotalMilliseconds) return;
        var gate = library.GuildLock(guild.Id);
        if (!gate.Wait(0)) return;
        try
        {
            if (!audio.Players.TryGetPlayer<QueuedLavalinkPlayer>(guild.Id, out var player) ||
                player?.VoiceChannelId != room.Id || !Alone(guild, room) ||
                !emptySince.TryRemove(new KeyValuePair<ulong, long>(guild.Id, start))) return;
            await player.DisconnectAsync();
            alerts.Forget(guild.Id);
            log.LogInformation("Salí de {Channel} tras dos minutos sin oyentes", room.Id);
        }
        finally { gate.Release(); }
    }
}
