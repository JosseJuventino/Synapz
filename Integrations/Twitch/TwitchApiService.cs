using Microsoft.Extensions.Configuration;
using System.Net.Http.Json;

namespace Synapz.Bot.Integrations.Twitch;

public class TwitchApiService
{
    private readonly IHttpClientFactory _httpClientFactory; // Administrar la creación de clientes HTTP.
    private readonly string _clientId;
    private readonly string _clientSecret;

    private TwitchTokenResponse? _cachedToken;
    private DateTimeOffset _tokenExpiration;

    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    public TwitchApiService(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _clientId = configuration["Twitch:ClientId"] ?? throw new Exception("Twitch Client ID not configured");
        _clientSecret = configuration["Twitch:ClientSecret"] ?? throw new Exception("Twitch Client Secret not configured");
    }

    private async Task<TwitchTokenResponse> RequestTokenAsync()
    {
        using var client = _httpClientFactory.CreateClient();
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            { "client_id", _clientId },
            { "client_secret", _clientSecret },
            { "grant_type", "client_credentials" }
        });

        using var response = await client.PostAsync("https://id.twitch.tv/oauth2/token", content);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<TwitchTokenResponse>()
            ?? throw new Exception("Failed to deserialize Twitch token response");
    }


    private async Task<TwitchTokenResponse> GetTokenTwitchAsync()
    {
        await _tokenLock.WaitAsync();

        try
        {
            if (_cachedToken is not null &&
                DateTimeOffset.UtcNow < _tokenExpiration)
            {
                return _cachedToken;
            }

            _cachedToken = await RequestTokenAsync();

            _tokenExpiration = DateTimeOffset.UtcNow
                .AddSeconds(_cachedToken.ExpiresIn - 60);

            return _cachedToken;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    public async Task<TwitchStream?> GetStreamAsync(String username)
    {
        var token = await GetTokenTwitchAsync();

        using var client = _httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Add("Client-Id", _clientId);
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {token.AccessToken}");

        var url = "https://api.twitch.tv/helix/streams" + $"?user_login={Uri.EscapeDataString(username)}";

        using var response = await client.GetAsync(url);

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<TwitchStreamsResponse>()
            ?? throw new Exception("Failed to deserialize Twitch streams response");

        return result?.Data.FirstOrDefault();
    }
}