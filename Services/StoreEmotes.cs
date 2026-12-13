using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;

namespace Synapz.Bot.Services;

// Logos oficiales como emojis de la aplicación: se ven en línea en cualquier servidor sin ocupar espacios del servidor.
public sealed class StoreEmotes(DiscordSocketClient client, ILogger<StoreEmotes> log)
{
    private static readonly string[] Names = ["steam", "xbox", "epic"];
    private readonly Dictionary<string, string> emotes = new();

    // Devuelve el emoji de la tienda (por ejemplo "<:synapz_steam:123> ") o vacío si no está disponible.
    public string For(string store)
    {
        var key = store.EndsWith("Steam", StringComparison.Ordinal) ? "steam"
            : store.EndsWith("Xbox", StringComparison.Ordinal) ? "xbox"
            : store.EndsWith("Epic Games", StringComparison.Ordinal) ? "epic" : null;
        lock (emotes) return key != null && emotes.TryGetValue(key, out var emote) ? emote + " " : "";
    }

    public async Task EnsureAsync()
    {
        try
        {
            var existing = await client.GetApplicationEmotesAsync();
            foreach (var name in Names)
            {
                var emote = existing.FirstOrDefault(e => e.Name == $"synapz_{name}");
                if (emote == null)
                {
                    await using var file = typeof(StoreEmotes).Assembly.GetManifestResourceStream($"Synapz.icons.{name}.png");
                    if (file == null) continue;
                    emote = await client.CreateApplicationEmoteAsync($"synapz_{name}", new Image(file));
                }
                lock (emotes) emotes[name] = emote.ToString();
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "No se pudieron preparar los emojis de las tiendas");
        }
    }
}
