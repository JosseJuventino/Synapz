using System.Text.Json.Serialization;

namespace Synapz.Bot.Integrations.Twitch;

public record TwitchStream(
    [property: JsonPropertyName("id")]
    string Id,

    [property: JsonPropertyName("user_login")]
    string UserLogin,

    [property: JsonPropertyName("user_name")]
    string UserName,

    [property: JsonPropertyName("title")]
    string Title,

    [property: JsonPropertyName("game_name")]
    string GameName,

    [property: JsonPropertyName("viewer_count")]
    int ViewerCount,

    [property: JsonPropertyName("started_at")]
    DateTimeOffset StartedAt
);