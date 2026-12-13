using Discord;
using Discord.Interactions;
using Synapz.Bot.Services;

namespace Synapz.Bot.Commands;

[RequireContext(ContextType.Guild)]
public sealed class GameModule(GameCatalog catalog, StoreEmotes emotes, ExchangeRates rates) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("search", "Buscá un juego y compará precios para El Salvador.", runMode: RunMode.Async)]
    public async Task SearchAsync([Summary("juego", "Nombre del juego, por ejemplo Forza Horizon")] string juego)
    {
        var name = juego.Trim();
        if (name.Length is 0 or > 80 || !name.Any(char.IsLetterOrDigit) || name.Any(char.IsControl))
        {
            await RespondAsync("Escribí un nombre de juego de hasta 80 caracteres.", ephemeral: true);
            return;
        }
        await DeferAsync();
        var search = catalog.SearchAsync(name, CancellationToken.None);
        var mxn = await rates.PesosAsync();
        var (games, failed) = await search;
        await FollowupAsync(components: BuildResults(name, games, failed, emotes.For, mxn),
            flags: MessageFlags.ComponentsV2, allowedMentions: AllowedMentions.None);
    }

    internal static MessageComponent BuildResults(string name, GameCatalog.Match[] games, string[] failed,
        Func<string, string>? icon = null, decimal? mxn = null)
    {
        var term = Uri.EscapeDataString(name);
        var groups = games.GroupBy(g => g.Title.Trim(), StringComparer.OrdinalIgnoreCase).ToArray();
        var count = groups.Length == 1 ? "1 título" : $"{groups.Length} títulos";
        var card = new ContainerBuilder().WithAccentColor(new Color(0x9274FF))
            .WithTextDisplay($"## {Format.Sanitize(name)}\n-# El Salvador  ·  USD  ·  {count}")
            .WithSeparator();
        if (games.Length == 0)
            card.WithTextDisplay(failed.Length == 4 ? "Las tiendas no respondieron. Probá de nuevo más tarde."
                : "No encontré coincidencias. Probá con menos palabras o buscá directamente en las tiendas.");
        foreach (var group in groups)
        {
            var title = group.Key.Length > 120 ? group.Key[..120] + "…" : group.Key;
            var prices = group.Select(g => $"{icon?.Invoke(g.Store)}[{g.Store[(g.Store.IndexOf(' ') + 1)..]}]({g.Url})  ·  {g.Price}" +
                (g.Usd is > 0 && mxn is { } rate ? $"\n-# ≈ {ExchangeRates.Pesos(g.Usd.Value, rate)}" : ""));
            var text = $"**{Format.Sanitize(title)}**\n" + string.Join("\n", prices);
            var image = group.Select(g => g.Artwork).FirstOrDefault(url =>
                Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https");
            if (image == null) card.WithTextDisplay(text);
            else card.WithSection(new SectionBuilder(new ThumbnailBuilder(new UnfurledMediaItemProperties(image), title),
                [new TextDisplayBuilder(text)]));
        }
        var status = failed.Length == 0 ? "" : $"Sin respuesta de {string.Join(", ", failed)}. ";
        card.WithSeparator().WithTextDisplay($"-# {status}Epic Games · Precios regionales vía EGData" +
            (mxn is { } r ? $"  ·  1 USD ≈ {r:0.00} MXN" : ""));
        var links = new ActionRowBuilder()
            .WithButton("Steam", style: ButtonStyle.Link, url: $"https://store.steampowered.com/search/?term={term}&cc=SV")
            .WithButton("Xbox", style: ButtonStyle.Link, url: $"https://www.xbox.com/es-SV/search/results?q={term}")
            .WithButton("Epic Games", style: ButtonStyle.Link, url: $"https://store.epicgames.com/es-ES/browse?q={term}");
        return new ComponentBuilderV2().WithContainer(card).WithActionRow(links).Build();
    }
}
