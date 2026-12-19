using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Net;
using System.Text.RegularExpressions;

namespace Synapz.Bot.Music;

public sealed record SpotifyTrack(string Title, string Artist, string? Cover)
{
    public string Query => $"{Title} {Artist}".Trim();
}

public sealed class SpotifyCatalog(IHttpClientFactory clients, IConfiguration config, ILogger<SpotifyCatalog> log)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTimeOffset _expires;

    public async Task<(string Name, List<(SongRequest Song, SpotifyTrack Info)> Tracks, int Count)?> PlaylistAsync(string id)
    {
        using var http = clients.CreateClient("spotify");
        http.Timeout = TimeSpan.FromSeconds(10);
        try
        {
            // The public player exposes track metadata without requiring a user's Spotify session.
            var html = await http.GetStringAsync($"https://open.spotify.com/embed/playlist/{id}");
            var match = Regex.Match(html, """<script id="__NEXT_DATA__"[^>]*>(.*?)</script>""", RegexOptions.Singleline);
            if (!match.Success) return null;
            using var doc = JsonDocument.Parse(match.Groups[1].Value);
            var entity = doc.RootElement.GetProperty("props").GetProperty("pageProps")
                .GetProperty("state").GetProperty("data").GetProperty("entity");
            var list = entity.GetProperty("trackList");
            var tracks = new List<(SongRequest, SpotifyTrack)>();
            foreach (var item in list.EnumerateArray().Take(MusicLibrary.MaxTracks))
            {
                const string prefix = "spotify:track:";
                if (!item.TryGetProperty("uri", out var uri) || uri.GetString() is not string value ||
                    !value.StartsWith(prefix, StringComparison.Ordinal) ||
                    !Regex.IsMatch(value[prefix.Length..], @"\A[a-zA-Z0-9]{22}\z") ||
                    !item.TryGetProperty("title", out var title) || title.GetString() is not { Length: > 0 } name)
                    continue;
                var artist = item.TryGetProperty("subtitle", out var subtitle) ? subtitle.GetString() : null;
                tracks.Add((new(SongSource.Spotify, value[prefix.Length..]), new(name, artist ?? "", null)));
            }
            return (entity.GetProperty("title").GetString() ?? "Spotify", tracks, list.GetArrayLength());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
            or KeyNotFoundException or InvalidOperationException)
        {
            log.LogWarning("No se pudo leer la lista pública de Spotify {Id}", id);
            return null;
        }
    }

    public async Task<SpotifyTrack?> FindAsync(string id)
    {
        using var http = clients.CreateClient("spotify");
        http.Timeout = TimeSpan.FromSeconds(7);
        var client = config["Spotify:ClientId"];
        var secret = config["Spotify:ClientSecret"];
        if (!string.IsNullOrWhiteSpace(client) && !string.IsNullOrWhiteSpace(secret))
        {
            try
            {
                var token = await TokenAsync(http, client, secret);
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    $"https://api.spotify.com/v1/tracks/{id}?market=SV");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await http.SendAsync(request);
                response.EnsureSuccessStatusCode();
                var track = await response.Content.ReadFromJsonAsync<Track>();
                if (track is { Artists.Length: > 0 })
                    return new(track.Name, track.Artists[0].Name, track.Album?.Images?.FirstOrDefault()?.Url);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                log.LogWarning("Spotify Web API no respondió. Intentando obtener el título con oEmbed.");
            }
        }

        var page = $"https://open.spotify.com/track/{id}";
        try
        {
            var html = await http.GetStringAsync(page);
            string Meta(string key) => WebUtility.HtmlDecode(Regex.Match(html,
                $"""<meta\s+(?:property|name)="{Regex.Escape(key)}"\s+content="([^"]+)"\s*/?>""",
                RegexOptions.IgnoreCase).Groups[1].Value).Trim();
            var title = Meta("og:title");
            var artist = Meta("music:musician_description");
            var cover = Meta("og:image");
            if (title.Length > 0 && artist.Length > 0) return new(title, artist, cover.Length > 0 ? cover : null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogDebug("Spotify no devolvió metadatos públicos para {Id}", id);
        }
        var url = Uri.EscapeDataString(page);
        using var result = await http.GetAsync($"https://open.spotify.com/oembed?url={url}");
        if (result.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        result.EnsureSuccessStatusCode();
        var embed = await result.Content.ReadFromJsonAsync<Embed>();
        return embed?.Title is { Length: > 0 } name ? new(name, "", embed.ThumbnailUrl) : null;
    }

    private async Task<string> TokenAsync(HttpClient http, string client, string secret)
    {
        await _gate.WaitAsync();
        try
        {
            if (_token != null && _expires > DateTimeOffset.UtcNow) return _token;
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://accounts.spotify.com/api/token");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{client}:{secret}")));
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
                { ["grant_type"] = "client_credentials" });
            using var response = await http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadFromJsonAsync<JsonElement>();
            var token = data.GetProperty("access_token").GetString() ?? throw new JsonException();
            _expires = DateTimeOffset.UtcNow.AddSeconds(data.GetProperty("expires_in").GetInt32() - 60);
            return _token = token;
        }
        finally { _gate.Release(); }
    }

    private record Artist(string Name);
    private record Image(string Url);
    private record Album(Image[]? Images);
    private record Track(string Name, Artist[] Artists, Album? Album);
    private record Embed(string? Title,
        [property: System.Text.Json.Serialization.JsonPropertyName("thumbnail_url")] string? ThumbnailUrl);
}
