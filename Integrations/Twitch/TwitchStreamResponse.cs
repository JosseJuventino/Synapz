using System.Text.Json.Serialization;

namespace Synapz.Bot.Integrations.Twitch;

public record TwitchStreamsResponse(
    [property: JsonPropertyName("data")]
    List<TwitchStream> Data
);