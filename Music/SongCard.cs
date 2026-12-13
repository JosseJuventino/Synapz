using Discord;
using Lavalink4NET.Players;
using Microsoft.Extensions.Configuration;

namespace Synapz.Bot.Music;

// Tarjeta de canción: quién la pidió arriba, la canción con su portada y la plataforma abajo.
public sealed class SongCard(IConfiguration config)
{
    public static MessageComponent Controls(SongItem item, bool paused, ulong botId)
    {
        // Los emojis de aplicación solo están disponibles para el bot que los creó.
        Emote? Icon(string value) => botId == 1579077644341870644 ? Emote.Parse(value) : null;
        return new ComponentBuilder()
            .WithButton(paused ? "Reanudar" : "Pausar", $"music:toggle:{item.ControlId}", ButtonStyle.Primary,
                Icon(paused ? "<:synapz_play:1581759482386448624>" : "<:synapz_pause:1581759480180510891>"))
            .WithButton("Siguiente", $"music:skip:{item.ControlId}", ButtonStyle.Secondary,
                Icon("<:synapz_skip:1581759484391329862>"))
            .WithButton("Cola", $"music:queue:{item.ControlId}", ButtonStyle.Secondary,
                Icon("<:synapz_queue:1581759486165786867>"))
            .Build();
    }

    private static readonly Dictionary<string, (uint Color, string? Icon)> Brands = new()
    {
        ["Spotify"] = (0x1DB954, "spotify"),
        ["YouTube"] = (0xFF0033, "youtube"),
        ["SoundCloud"] = (0xFF5500, "soundcloud"),
        ["SomaFM"] = (0x5865F2, null),
        ["Audio"] = (0x5865F2, null),
    };

    public Embed Build(ITrackQueueItem item, IUser? requester, IUser bot, string status)
    {
        var meta = SongItem.Describe(item);
        var source = SongItem.Source(item);
        var (color, icon) = Brands[source];
        var site = config["Panel:Url"];
        var track = item.Track;
        var length = track is null || track.IsLiveStream || source == "SomaFM" ? "En vivo" : Duration(track.Duration);

        var who = requester ?? bot;
        var name = requester switch
        {
            null => "Autoplay",
            IGuildUser member => member.DisplayName,
            _ => requester.GlobalName ?? requester.Username,
        };
        var avatar = (who as IGuildUser)?.GetGuildAvatarUrl(size: 64) ?? who.GetDisplayAvatarUrl(size: 64);

        var embed = new EmbedBuilder()
            .WithColor(color)
            .WithAuthor(name, avatar)
            .WithTitle(Limit(meta.Title, 200))
            .WithDescription(Format.Sanitize(Limit(meta.Artist.Length > 0 ? $"{meta.Artist} · {length}" : length, 300)))
            .WithFooter($"{source} · {status}",
                icon != null && site?.StartsWith("https://", StringComparison.Ordinal) == true ? $"{site}/icons/{icon}.png" : null);
        if (Uri.TryCreate(meta.Url, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps) embed.WithUrl(url.AbsoluteUri);
        if (Uri.TryCreate(meta.Cover, UriKind.Absolute, out var cover) && cover.Scheme == Uri.UriSchemeHttps) embed.WithThumbnailUrl(cover.AbsoluteUri);
        return embed.Build();
    }

    private static string Duration(TimeSpan time) =>
        time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    private static string Limit(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
}
