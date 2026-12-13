using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Net;
using System.Text.RegularExpressions;

namespace Synapz.Bot.Music;

public sealed class SpotifyCatalog(IHttpClientFactory clients, IConfiguration config, ILogger<SpotifyCatalog> log)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTimeOffset _expires;

    public async Task<string?> FindAsync(string id)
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
                if (track is { Artists.Length: > 0 }) return $"{track.Name} {track.Artists[0].Name}";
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
            if (title.Length > 0 && artist.Length > 0) return $"{title} {artist}";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogDebug("Spotify no devolvió metadatos públicos para {Id}", id);
        }
        var url = Uri.EscapeDataString(page);
        using var result = await http.GetAsync($"https://open.spotify.com/oembed?url={url}");
        if (result.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        result.EnsureSuccessStatusCode();
        return (await result.Content.ReadFromJsonAsync<Embed>())?.Title;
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
    private record Track(string Name, Artist[] Artists);
    private record Embed(string Title);
}
