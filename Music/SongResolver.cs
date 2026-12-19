using Lavalink4NET;
using Lavalink4NET.Players;
using Lavalink4NET.Rest.Entities.Tracks;
using Lavalink4NET.Tracks;
using Microsoft.Extensions.Logging;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace Synapz.Bot.Music;

// Cada pedido conserva sus propios intentos, incluso si se repite el mismo tema en la cola.
public sealed record SongMeta(string Title, string Artist, string? Cover, string? Url);

public sealed record SongItem(LavalinkTrack Track, string Query, int Next, string[] Tried) : ITrackQueueItem
{
    public TrackReference Reference => new(Track);
    public SongRequest? Request { get; init; }
    public ulong RequestedBy { get; init; }
    public string ControlId { get; } = Guid.NewGuid().ToString("N");

    // Datos que ve el usuario: los de Spotify cuando el pedido vino de ahí, si no los de la pista.
    public SongMeta? Meta { get; init; }
    // La respuesta de /play ya muestra la tarjeta, así que el aviso automático se omite.
    public bool Quiet { get; init; }

    public static SongMeta Describe(ITrackQueueItem? item)
    {
        var track = item?.Track;
        var cover = track?.ArtworkUri?.AbsoluteUri ??
            (track?.SourceName == "youtube" ? $"https://i.ytimg.com/vi/{track.Identifier}/hqdefault.jpg" : null);
        if ((item as SongItem)?.Request?.Source == SongSource.Radio)
            return new("Groove Salad", "SomaFM", null, "https://somafm.com/groovesalad/");
        if ((item as SongItem)?.Meta is { } meta)
            return meta with { Artist = meta.Artist.Length > 0 ? meta.Artist : track?.Author ?? "", Cover = meta.Cover ?? cover };
        return new(track?.Title ?? "Sin pista", track?.Author ?? "", cover, track?.Uri?.AbsoluteUri);
    }

    // Plataforma desde la que se pidió la canción, sin mostrar por dónde se obtiene el audio.
    public static string Source(ITrackQueueItem? item) => (item as SongItem)?.Request?.Source switch
    {
        SongSource.Spotify => "Spotify",
        SongSource.Radio => "SomaFM",
        _ => item?.Track?.SourceName?.ToLowerInvariant() switch
        {
            "youtube" => "YouTube",
            "soundcloud" => "SoundCloud",
            _ => "Audio"
        }
    };

    public static string SaveUrl(ITrackQueueItem? item) =>
        item is SongItem { Request: { Source: SongSource.Spotify } request }
            ? $"https://open.spotify.com/track/{request.Value}" : item?.Track?.Uri?.AbsoluteUri ?? "";
}

public sealed class SongResolver(IAudioService audio, SpotifyCatalog spotify, IHttpClientFactory clients,
    ILogger<SongResolver> log)
{
    private static readonly TrackSearchMode[] Modes =
        [TrackSearchMode.YouTube, TrackSearchMode.YouTubeMusic, TrackSearchMode.YouTube, TrackSearchMode.SoundCloud];

    public async Task<SongItem?> ResolveAsync(SongRequest song, SpotifyTrack? info = null)
    {
        if (song.Source == SongSource.SpotifyPlaylist) return null;
        if (song.Source == SongSource.Spotify && (info ??= await spotify.FindAsync(song.Value)) is null) return null;
        var result = await ResolveTrackAsync(song, info?.Query);
        return result is null ? null : result with { Request = song,
            Meta = info is null ? null : new(info.Title, info.Artist, info.Cover, $"https://open.spotify.com/track/{song.Value}") };
    }

    private async Task<SongItem?> ResolveTrackAsync(SongRequest song, string? spotifyQuery)
    {
        var query = song.Value;
        string? preferred = null;
        if (song.Source == SongSource.Spotify)
            query = spotifyQuery ?? "";
        else if (song.Source != SongSource.Search)
        {
            var direct = await FindAsync(query, TrackSearchMode.None);
            if (direct != null)
            {
                var youtube = song.Source == SongSource.YouTube;
                return new(direct, Describe(direct), youtube ? 1 : Modes.Length, [direct.Identifier]);
            }
            if (song.Source != SongSource.YouTube) return null;

            // La consulta directa puede fallar aunque la búsqueda devuelva el mismo video.
            preferred = song.Value.Split('=').Last();
            // TV con OAuth puede reproducir la pista aunque no proporcione metadatos.
            var exact = await FindAsync(preferred, TrackSearchMode.YouTube, [], preferred, preferred);
            if (exact != null)
                return new(exact, Describe(exact), 1, [exact.Identifier]);
            try
            {
                using var http = clients.CreateClient();
                http.Timeout = TimeSpan.FromSeconds(6);
                var url = "https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString(song.Value);
                var info = await http.GetFromJsonAsync<VideoInfo>(url);
                query = info?.Title ?? preferred;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                log.LogWarning("No se pudo leer el título de YouTube para {Id}", preferred);
                return null;
            }
        }
        return await SearchAsync(query, 0, [], preferred);
    }

    public async Task<SongItem?> RetryAsync(SongItem song)
    {
        var result = await SearchAsync(song.Query, song.Next, song.Tried, null);
        return result is null ? null : result with { Request = song.Request, RequestedBy = song.RequestedBy, Meta = song.Meta };
    }

    public async Task<SongItem?> RelatedAsync(LavalinkTrack previous, Queue<string> recent, CancellationToken token)
    {
        var artist = Regex.Replace(previous.Author, @"( - Topic|VEVO)$", "", RegexOptions.IgnoreCase).Trim();
        if (string.IsNullOrWhiteSpace(artist)) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        foreach (var mode in new[] { TrackSearchMode.YouTubeMusic, TrackSearchMode.YouTube })
        {
            var result = await audio.Tracks.LoadTracksAsync(artist, mode, cancellationToken: timeout.Token);
            if (!result.HasMatches) continue;
            var options = result.Tracks.Where(t => !t.IsLiveStream && t.Duration.TotalMinutes is > 1 and < 12
                && t.Identifier != previous.Identifier && !recent.Contains(t.Identifier)
                && !Similar(previous.Title,t.Title) && Similar(artist,Describe(t))).Take(6).ToArray();
            if (options.Length == 0) continue;
            var pick = options[Random.Shared.Next(options.Length)];
            return new(pick,Describe(pick),1,[pick.Identifier]);
        }
        return null;
    }

    private async Task<SongItem?> SearchAsync(string query, int start, string[] tried, string? preferred)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        for (var i = start; i < Modes.Length; i++)
        {
            var text = i == 2 ? query + " audio" : query;
            var match = await FindAsync(text, Modes[i], tried, preferred,
                i > 0 || preferred != null ? query : null);
            if (match == null) continue;
            var title = query == preferred ? Describe(match) : query;
            return new(match, title, i + 1, [..tried, match.Identifier]);
        }
        return null;
    }

    private async Task<LavalinkTrack?> FindAsync(string query, TrackSearchMode mode,
        string[]? tried = null, string? preferred = null, string? matchTitle = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            if (mode == TrackSearchMode.None)
                return await audio.Tracks.LoadTrackAsync(query, mode, cancellationToken: timeout.Token);

            var result = await audio.Tracks.LoadTracksAsync(query, mode, cancellationToken: timeout.Token);
            if (!result.HasMatches) return null;
            var candidates = result.Tracks.Where(t => !tried!.Contains(t.Identifier)).Take(10).ToArray();
            if (preferred != null)
            {
                var exact = candidates.FirstOrDefault(t => t.Identifier == preferred);
                if (exact != null || preferred == matchTitle) return exact;
            }
            return candidates.FirstOrDefault(t => matchTitle == null || Similar(matchTitle, Describe(t)));
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Falló la carga de música con {Mode}", mode);
            return null;
        }
    }

    private static string Describe(LavalinkTrack track) => $"{track.Title} {track.Author}";

    internal static bool Similar(string query, string candidate)
    {
        static HashSet<string> Words(string text) => Regex.Matches(text.ToLowerInvariant(), @"[\p{L}\p{N}]+")
            .Select(m => m.Value).Except(["official", "video", "audio", "lyrics", "lyric", "topic", "hd", "4k"])
            .ToHashSet();
        var wanted = Words(query);
        var found = Words(candidate);
        return wanted.Count > 0 && wanted.Count(found.Contains) * 4 >= wanted.Count * 3;
    }

    private record VideoInfo(string Title);
}
