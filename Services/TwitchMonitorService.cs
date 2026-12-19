using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Synapz.Bot.Integrations.Twitch;

namespace Synapz.Bot.Services;

public class TwitchMonitorService : BackgroundService
{
    private readonly TwitchApiService _twitch;
    private readonly DiscordSocketClient _client;

    private readonly Community _community;

    private readonly Dictionary<string, string?> _lastStreams = new();

    public TwitchMonitorService(TwitchApiService twitch, DiscordSocketClient client, Community community)
    {
        _twitch = twitch;
        _client = client;
        _community=community;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (_client.ConnectionState == ConnectionState.Connected)
            foreach(var guild in _client.Guilds)
            {
                var settings=_community.Read(guild.Id,s=>s.Options);
                if(!ulong.TryParse(settings.Twitch,out var id) || guild.GetTextChannel(id) is not {} channel) continue;
                foreach (var username in settings.Streamers.Split(',',StringSplitOptions.RemoveEmptyEntries))
                {
                    try
                    {
                        await CheckStreamAsync(username, channel);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Se encontro un error consultando al streamer {username}. Error {ex.Message}");
                    }
                }

            }
            await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
        }
    }

    private async Task CheckStreamAsync(String username, SocketTextChannel channel)
    {
        var stream = await _twitch.GetStreamAsync(username);

        var key=$"{channel.Id}:{username}";
        if (!_lastStreams.TryGetValue(key, out var lastId))
        {
            _lastStreams[key] = stream?.Id;
            return;
        }

        if (stream is null || stream.Id == lastId)
            return;

        await SendNotificationAsync(stream, channel);

        _lastStreams[key] = stream.Id;
    }

    private async Task SendNotificationAsync(TwitchStream stream, SocketTextChannel channel)
    {
        var url = $"https://www.twitch.tv/{stream.UserLogin}";

        var embed = new EmbedBuilder()
            .WithAuthor($"¡{stream.UserName} acaba de iniciar directo!", "attachment://twitch.png", url)
            .WithTitle(stream.Title)
            .WithUrl(url)
            .WithColor(new Color(145, 70, 255))
            .WithImageUrl(
                $"https://static-cdn.jtvnw.net/previews-ttv/live_user_{stream.UserLogin}-640x360.jpg"
            )
            .AddField("Categoría", stream.GameName, true)
            .AddField("Plataforma", "Twitch", true)
            .WithFooter("Synapz • Stream Alerts")
            .WithCurrentTimestamp()
            .Build();

        var components = new ComponentBuilder()
            .WithButton(
                "Ver directo",
                style: ButtonStyle.Link,
                url: url
            )
            .Build();

        await channel.SendFileAsync(
            Path.Combine(AppContext.BaseDirectory, "Assets", "twitch.png"),
            embed: embed,
            components: components,
            allowedMentions: AllowedMentions.None
        );
    }

}
