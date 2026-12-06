using System.Text.Json.Serialization;

namespace Synapz.Bot.Integrations.Twitch;

public record TwitchTokenResponse(
    [property: JsonPropertyName("access_token")]
    string AccessToken,

    [property: JsonPropertyName("expires_in")]
    int ExpiresIn,

    [property: JsonPropertyName("token_type")]
    string TokenType
);