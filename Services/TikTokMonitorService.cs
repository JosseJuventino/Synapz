using System.Diagnostics;
using System.Text.Json;
using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Synapz.Bot.Services;

public sealed class TikTokMonitorService(DiscordSocketClient client, Community community,
    ILogger<TikTokMonitorService> log) : BackgroundService
{
    private readonly Dictionary<(ulong Guild, string Login), string> announced = new();

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                if (client.ConnectionState == ConnectionState.Connected)
                    await PollAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogWarning(ex, "No se pudo consultar TikTok"); }
        } while (await timer.WaitForNextTickAsync(token));
    }

    private async Task PollAsync(CancellationToken token)
    {
        var targets = new Dictionary<(ulong Guild, string Login), SocketTextChannel>();
        foreach (var guild in client.Guilds)
        {
            var settings = community.Read(guild.Id, s => s.Options);
            if (!ulong.TryParse(settings.Twitch, out var id) || guild.GetTextChannel(id) is not {} channel)
                continue;
            foreach (var login in settings.TikTok.Split(',', StringSplitOptions.RemoveEmptyEntries))
                targets[(guild.Id, login)] = channel;
        }
        foreach (var key in announced.Keys.Except(targets.Keys).ToArray()) announced.Remove(key);
        if (targets.Count == 0) return;

        var rooms = await CheckAsync(targets.Keys.Select(k => k.Login).Distinct().ToArray(), token);
        foreach (var (key, channel) in targets)
        {
            if (!rooms.TryGetValue(key.Login, out var room)) continue;
            if (room is null)
            {
                log.LogWarning("TikTok no respondió para @{Login}", key.Login);
                continue;
            }
            try
            {
                await NotifyOnceAsync(key, room, () =>
                {
                    var url = $"https://www.tiktok.com/@{key.Login}/live";
                    var embed = new EmbedBuilder()
                        .WithAuthor($"¡@{key.Login} está en directo en TikTok!", "attachment://tiktok.png", url)
                        .WithTitle("Ver directo en TikTok")
                        .WithUrl(url)
                        .WithColor(new Color(254, 44, 85))
                        .WithFooter("Synapz • Stream Alerts")
                        .WithCurrentTimestamp()
                        .Build();
                    return channel.SendFileAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "tiktok.png"),
                        embed: embed, allowedMentions: AllowedMentions.None);
                });
            }
            catch (Exception ex) { log.LogWarning(ex, "Error enviando alerta de TikTok a {Channel}", channel.Id); }
        }
    }

    internal async Task NotifyOnceAsync((ulong Guild, string Login) key, string room, Func<Task> send)
    {
        if (announced.GetValueOrDefault(key) == room) return;
        await send();
        announced[key] = room;
    }

    internal static async Task<Dictionary<string,string?>> CheckAsync(string[] users, CancellationToken token)
    {
        const string script = "Integrations/TikTok/check.mjs";
        var path = Path.Combine(AppContext.BaseDirectory, script);
        var node = Path.Combine(AppContext.BaseDirectory, "Integrations", "TikTok", "node");
        var start = new ProcessStartInfo(File.Exists(node) ? node : "node")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(File.Exists(path) ? path : Path.GetFullPath(script));
        using var process = Process.Start(start)!;
        await process.StandardInput.WriteAsync(JsonSerializer.Serialize(users));
        process.StandardInput.Close();
        var json = await process.StandardOutput.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        if (process.ExitCode != 0) throw new InvalidOperationException("Revisa Node.js y npm ci en Integrations/TikTok");
        return JsonSerializer.Deserialize<Dictionary<string,string?>>(json)!;
    }
}
