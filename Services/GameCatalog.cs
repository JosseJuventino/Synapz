using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Synapz.Bot.Services;

public sealed record Deal(string Store, string Title, string Url, decimal Regular, decimal Price, string Currency,
    DateTimeOffset? Until = null, string? Artwork = null)
{
    public int Discount => Price == 0 ? 100 : (int)Math.Round(100 * (Regular - Price) / Regular);
}

public sealed class GameCatalog(IHttpClientFactory clients, ILogger<GameCatalog> log)
{
    public record Match(string Store, string Title, string Url, string Price, string? Artwork = null, decimal? Usd = null);

    public async Task<(Match[] Games, string[] Failed)> SearchAsync(string query, CancellationToken token)
    {
        var term = Uri.EscapeDataString(query);
        using var http = clients.CreateClient();
        http.Timeout = TimeSpan.FromSeconds(12);
        static string Normalize(string value) => string.Join(' ', System.Text.RegularExpressions.Regex
            .Matches(value.ToLowerInvariant(), @"[\p{L}\p{N}]+").Select(m => m.Value));
        var key = Normalize(query);
        var words = key.Split(' ');
        static string Price(decimal regular, decimal price, string currency) =>
            price == 0 ? "**Gratis**" : regular > price
                ? $"**{price:F2} {currency}**  `−{Math.Round(100 * (regular - price) / regular)}%`  ~~{regular:F2}~~"
                : $"**{price:F2} {currency}**";
        static Match FromDeal(Deal game) => new(game.Store, game.Title, game.Url,
            Price(game.Regular, game.Price, game.Currency), game.Artwork, game.Currency == "USD" ? game.Price : null);
        static IEnumerable<Match> SteamMatches(string body)
        {
            foreach (var game in JsonNode.Parse(body)!["items"]!.AsArray())
            {
                if ((string?)game?["type"] != "app" || (bool?)game?["streamingvideo"] == true) continue;
                var p = game!["price"];
                yield return new("🔵 Steam", (string)game["name"]!, $"https://store.steampowered.com/app/{(int)game["id"]!}/",
                    p?["final"] == null ? "Consultar precio" :
                    Price((decimal)p["initial"]! / 100, (decimal)p["final"]! / 100, (string)p["currency"]!),
                    (string?)game["tiny_image"],
                    p?["final"] != null && (string?)p["currency"] == "USD" ? (decimal)p["final"]! / 100 : null);
            }
        }
        async Task<(Match[] Games, string? Error)> Fetch(string store, string url, Func<string, IEnumerable<Match>> parse)
        {
            try
            {
                var body = await http.GetStringAsync(url, token);
                var games = parse(body).Select(x => (Game: x, Name: Normalize(x.Title)))
                    .Where(x => words.All(w => x.Name.Contains(w, StringComparison.Ordinal)))
                    .OrderByDescending(x => x.Name == key).ThenByDescending(x => x.Name.StartsWith(key, StringComparison.Ordinal))
                    .ThenBy(x => x.Name.Length)
                    .Where(x => x.Name == key || !new[] { "soundtrack", "starter pack", "season pass", "artbook", "demo", "dlc" }
                        .Any(extra => x.Name.Contains(extra) && !key.Contains(extra)))
                    .DistinctBy(x => (x.Name, x.Game.Price)).Select(x => x.Game).Take(2).ToArray();
                return (games, null);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                log.LogWarning(ex, "Falló la búsqueda en {Store}", store);
                return ([], store);
            }
        }
        async Task<(Match[] Games, string? Error)> EpicCatalog()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            var ct = timeout.Token;
            try
            {
                using var api = clients.CreateClient();
                api.BaseAddress = new Uri("https://api.egdata.app/");
                api.DefaultRequestHeaders.UserAgent.ParseAdd("Synapz/1.0 (https://github.com/JosseJuventino/Synapz)");
                var body = new JsonObject { ["title"] = query, ["offerType"] = "BASE_GAME", ["limit"] = 10 };
                using var content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
                using var response = await api.PostAsync("search/v2/search?country=SV", content, ct);
                response.EnsureSuccessStatusCode();
                var data = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
                var candidates = data!["offers"]!.AsArray().OfType<JsonObject>()
                    .Where(g => (string?)g["offerType"] == "BASE_GAME" && g["price"] != null &&
                        words.All(w => Normalize((string)g["title"]!).Contains(w, StringComparison.Ordinal)))
                    .OrderByDescending(g => Normalize((string)g["title"]!) == key).Take(4);
                async Task<Match?> Details(JsonObject game)
                {
                    var id = (string)game["id"]!;
                    if (!Guid.TryParseExact(id, "N", out _)) return null;
                    var details = JsonNode.Parse(await api.GetStringAsync($"offers/{id}?country=SV", ct));
                    if (details?["categories"] is not JsonArray categories || !categories.Any(x => (string?)x == "games") ||
                        (DateTimeOffset?)details["expiryDate"] <= DateTimeOffset.UtcNow) return null;
                    var slug = (string?)details["offerMappings"]?.AsArray().FirstOrDefault()?["pageSlug"]
                        ?? (string?)details["productSlug"];
                    if (string.IsNullOrWhiteSpace(slug) || slug == "[]") return null;
                    var p = game["price"]!;
                    if ((string?)p["currencyCode"] != "USD" || (decimal?)p["discountPrice"] is not decimal amount ||
                        (decimal?)p["originalPrice"] is not decimal regular || amount < 0 ||
                        (string?)p["region"] != "LATAM" && (string?)p["country"] != "SV") return null;
                    var divisor = (decimal)Math.Pow(10, (int?)p["precision"] ?? 2);
                    return new("⬛ Epic Games", (string)game["title"]!,
                        $"https://store.epicgames.com/es-ES/p/{Uri.EscapeDataString(slug.Split('/')[0])}",
                        Price(regular / divisor, amount / divisor, "USD"),
                        (string?)game["keyImages"]?.AsArray().FirstOrDefault(x => (string?)x?["type"] == "Thumbnail")?["url"],
                        amount / divisor);
                }
                var matches = await Task.WhenAll(candidates.Select(Details));
                return (matches.OfType<Match>().ToArray(), null);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                log.LogWarning(ex, "Falló el catálogo regional de Epic Games");
                return ([], "catálogo de Epic Games");
            }
        }
        var results = await Task.WhenAll(
            Fetch("Steam", $"https://store.steampowered.com/api/storesearch/?term={term}&cc=SV&l=spanish", SteamMatches),
            Fetch("Xbox", $"https://www.xbox.com/es-SV/search/results?q={term}", body => Xbox(body, "es-SV", false).Select(FromDeal)),
            Fetch("promociones de Epic", "https://store-site-backend-static.ak.epicgames.com/freeGamesPromotions?locale=en-US&country=SV&allowCountries=SV",
                body => Epic(body).Select(FromDeal)), EpicCatalog());
        var games = results.SelectMany(x => x.Games).GroupBy(x => x.Store)
            .SelectMany(g => g.DistinctBy(x => x.Url).DistinctBy(x => Normalize(x.Title)).Take(2)).ToArray();
        return (games, results.Select(x => x.Error).OfType<string>().ToArray());
    }

    public async Task<Deal[]> ReadAsync(string country, CancellationToken token)
    {
        using var http = clients.CreateClient();
        http.Timeout = TimeSpan.FromSeconds(20);
        var locale = country == "US" ? "en-US" : $"es-{country}";
        async Task<Deal[]> Fetch(string url, Func<string, IEnumerable<Deal>> parse)
        {
            try
            {
                var body = await http.GetStringAsync(url, token);
                return parse(body).Where(x => (x.Regular > x.Price || x.Until != null && x.Price == 0)
                    && x.Price >= 0 && x.Discount > 0)
                    .DistinctBy(x => x.Url).ToArray();
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                log.LogWarning(ex, "No se pudo consultar {Store}", new Uri(url).Host);
                return [];
            }
        }
        var results = await Task.WhenAll(
            Fetch($"https://store.steampowered.com/api/featuredcategories?cc={country}&l=spanish", Steam),
            Fetch($"https://www.xbox.com/{locale}/games/browse/DynamicChannel.GameDeals", body => Xbox(body, locale)),
            Fetch($"https://store-site-backend-static.ak.epicgames.com/freeGamesPromotions?locale=en-US&country={country}&allowCountries={country}", Epic));
        return results.SelectMany(x => x).ToArray();
    }

    internal static IEnumerable<Deal> Steam(string body)
    {
        foreach (var game in JsonNode.Parse(body)!["specials"]!["items"]!.AsArray())
        {
            if ((int?)game?["type"] != 0 || (bool?)game?["discounted"] != true) continue;
            if ((long?)game?["discount_expiration"] <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) continue;
            yield return new("🔵 Steam", (string)game!["name"]!,
                $"https://store.steampowered.com/app/{(int)game["id"]!}/",
                (decimal)game["original_price"]! / 100, (decimal)game["final_price"]! / 100, (string)game["currency"]!,
                Artwork: (string?)game["header_image"]);
        }
    }

    internal static IEnumerable<Deal> Xbox(string body, string locale, bool discountsOnly = true)
    {
        const string marker = "__PRELOADED_STATE__ = ";
        var start = body.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) throw new InvalidDataException("Falta el catálogo de Xbox");
        start += marker.Length;
        var end = body.IndexOf("</script>", start, StringComparison.Ordinal);
        var json = body[start..end];
        var state = ReadState(json);
        if ((string?)state["appContext"]?["marketInfo"]?["market"] != locale[3..]) yield break;
        var products = state["core2"]!["products"]!;
        foreach (var (id, game) in products["productSummaries"]!.AsObject())
        {
            if ((string?)game?["productKind"] != "Game") continue;
            var sku = (string?)game!["optimalSkuId"];
            if (sku == null || products["availabilitySummaries"]?[id]?[sku] is not JsonObject offers) continue;
            foreach (var offer in offers)
            {
                var p = offer.Value?["price"];
                if ((string?)p?["eligibilityInfo"]?["eligibility"] != "None" ||
                    p?["msrp"] == null || p["listPrice"] == null ||
                    (discountsOnly && (decimal)p["msrp"]! <= (decimal)p["listPrice"]!)) continue;
                yield return new("🟩 Xbox", (string)game["title"]!, $"https://www.xbox.com/{locale}/games/store/-/{id}",
                    (decimal)p["msrp"]!, (decimal)p["listPrice"]!, (string)p["currency"]!,
                    Artwork: (string?)game["images"]?["boxArt"]?["url"]);
                break;
            }
        }
    }

    private static JsonNode ReadState(string json)
    {
        var reader = new System.Text.Json.Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(json));
        return JsonNode.Parse(ref reader)!;
    }

    internal static IEnumerable<Deal> Epic(string body)
    {
        foreach (var game in JsonNode.Parse(body)!["data"]!["Catalog"]!["searchStore"]!["elements"]!.AsArray())
        {
            var price = game?["price"]?["totalPrice"];
            if (price?["originalPrice"] == null || (decimal?)price["discountPrice"] != 0 ||
                game?["promotions"]?["promotionalOffers"] is not JsonArray { Count: > 0 } groups) continue;
            var now = DateTimeOffset.UtcNow;
            var offer = groups.SelectMany(g => g!["promotionalOffers"]!.AsArray()).FirstOrDefault(o =>
                (int?)o?["discountSetting"]?["discountPercentage"] == 0 &&
                (DateTimeOffset)o!["startDate"]! <= now && (DateTimeOffset)o["endDate"]! > now);
            if (offer == null) continue;
            var slug = (string?)game["catalogNs"]?["mappings"]?.AsArray().FirstOrDefault()?["pageSlug"]
                ?? (string?)game["productSlug"];
            if (string.IsNullOrWhiteSpace(slug) || slug == "[]") continue;
            var divisor = (decimal)Math.Pow(10, (int?)price["currencyInfo"]?["decimals"] ?? 2);
            yield return new("⬛ Epic Games", (string)game["title"]!,
                $"https://store.epicgames.com/es-ES/p/{Uri.EscapeDataString(slug.Split('/')[0])}",
                (decimal)price["originalPrice"]! / divisor, 0, (string)price["currencyCode"]!, (DateTimeOffset)offer["endDate"]!,
                (string?)game["keyImages"]?.AsArray().FirstOrDefault(x => (string?)x?["type"] == "Thumbnail")?["url"]);
        }
    }
}
