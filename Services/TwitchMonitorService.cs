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

    private readonly ulong _channelId;

    private readonly string[] _streamers =
    {
        "josseb10",
        "gus_rmro"
    };

    private readonly Dictionary<string, string?> _lastStreams = new();

    public TwitchMonitorService(TwitchApiService twitch, DiscordSocketClient client, IConfiguration config)
    {
        _twitch = twitch;
        _client = client;
        _channelId = ulong.Parse(config["Discord:StreamChannelId"] ?? throw new Exception("Canal no configurado"));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (_client.ConnectionState == ConnectionState.Connected && _client.GetChannel(_channelId) is SocketTextChannel channel)
            {
                foreach (var username in _streamers)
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

                await Task.Delay(
                    TimeSpan.FromSeconds(60),
                    stoppingToken
                );
            }
        }
    }

    private async Task CheckStreamAsync(String username, SocketTextChannel channel)
    {
        var stream = await _twitch.GetStreamAsync(username);

        if (!_lastStreams.TryGetValue(username, out var lastId))
        {
            _lastStreams[username] = stream?.Id;
            return;
        }

        if (stream is null || stream.Id == lastId)
            return;

        await SendNotificationAsync(stream, channel);

        _lastStreams[username] = stream.Id;
    }

    private async Task SendNotificationAsync(TwitchStream stream, SocketTextChannel channel)
    {
        var url = $"https://www.twitch.tv/{stream.UserLogin}";

        var embed = new EmbedBuilder()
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

        await channel.SendMessageAsync(
            text: $"🔴 ¡{stream.UserName} acaba de iniciar directo!",
            embed: embed,
            components: components,
            allowedMentions: AllowedMentions.None
        );
    }

}