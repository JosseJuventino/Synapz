using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace Synapz.Bot.Services;

public sealed class GameDealsService(DiscordSocketClient client, GameCatalog catalog, Dashboard dashboard, Community community,
    ExchangeRates rates, IConfiguration config, ILogger<GameDealsService> log) : BackgroundService
{
    public record History(DateTimeOffset Checked, Dictionary<string, decimal> Prices);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Synapz");
        var next=DateTimeOffset.MinValue;
        Deal[] deals=[];
        decimal? mxn=null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (client.ConnectionState == ConnectionState.Connected)
                {
                    if(DateTimeOffset.UtcNow>=next){
                        deals=await catalog.ReadAsync("SV",stoppingToken);
                        if(deals.Length==0)throw new InvalidDataException("Sin ofertas disponibles");
                        dashboard.Offers=Select(deals,new());
                        mxn=await rates.PesosAsync(stoppingToken);
                        next=DateTimeOffset.UtcNow.AddHours(6);
                    }
                    Directory.CreateDirectory(directory);
                    foreach(var guild in client.Guilds)
                    {
                    var settings=community.Read(guild.Id,s=>s.Options);
                    if(!ulong.TryParse(settings.Deals,out var channelId) || guild.GetTextChannel(channelId) is not {} channel ||
                        !guild.CurrentUser.GetPermissions(channel).SendMessages) continue;
                    var path = Path.Combine(directory, $"deals-SV-{channelId}.json");
                    var history = File.Exists(path)
                        ? JsonSerializer.Deserialize<History>(await File.ReadAllTextAsync(path, stoppingToken))
                        : null;
                    if (history == null || history.Checked.AddHours(6) <= DateTimeOffset.UtcNow)
                    {
                        var filtered=deals.Where(x=>x.Discount>=settings.Discount &&
                            settings.Stores.Split(',').Any(name=>x.Store.EndsWith(name,StringComparison.Ordinal)) &&
                            (x.Until==null || x.Until>DateTimeOffset.UtcNow)).ToArray();
                        var prices = history?.Prices ?? new();
                        var selected = Select(filtered, prices);
                        foreach (var game in filtered) prices[game.Url] = game.Price;
                        var state = JsonSerializer.Serialize(new History(DateTimeOffset.UtcNow, prices));
                        await File.WriteAllTextAsync(path + ".tmp", state, stoppingToken);
                        if (selected.Length > 0)
                            await channel.SendMessageAsync("**Ofertas de juegos** · El Salvador",
                                embeds: Render(selected, mxn, config["Panel:Url"]), allowedMentions: AllowedMentions.None);
                        File.Move(path + ".tmp", path, true);
                        log.LogInformation("Ofertas SV: {Count} consultadas, {Sent} anunciadas en {Channel}",
                            deals.Length, selected.Length, channelId);
                    }
                    }
                    await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
                    continue;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(ex, "Falló la publicación de ofertas");
                await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
            }
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }

    public static Deal[] Select(IEnumerable<Deal> deals, Dictionary<string, decimal> prices) =>
        deals.Where(x => !prices.TryGetValue(x.Url, out var previous) || x.Price < previous)
            .GroupBy(x => x.Store).SelectMany(g => g.OrderByDescending(x => x.Discount)
                .ThenBy(x => x.Price).Take(2)).OrderByDescending(x => x.Discount).ToArray();

    private static readonly Dictionary<string, (uint Color, string Icon)> Stores = new()
    {
        ["Steam"] = (0x1B2838, "steam"),
        ["Xbox"] = (0x107C10, "xbox"),
        ["Epic Games"] = (0x2A2A2A, "epic"),
    };


    public static Embed[] Render(Deal[] deals, decimal? mxn, string? site) => deals.Take(10).Select(x =>
    {
        var store = Stores.Keys.FirstOrDefault(name => x.Store.EndsWith(name, StringComparison.Ordinal)) ?? x.Store;
        var (color, icon) = Stores.GetValueOrDefault(store, (0x5865F2u, ""));
        var title = x.Title.ReplaceLineEndings(" ");
        if (title.Length > 120) title = title[..120] + "…";
        var pesos = mxn is { } rate && x.Currency == "USD" && x.Price > 0
            ? $"\n≈ {ExchangeRates.Pesos(x.Price, rate)}" : "";
        var price = x.Price == 0 ? "**Gratis**" :
            $"~~{x.Regular:F2}~~ **{x.Price:F2} {x.Currency}** · −{x.Discount}%{pesos}";
        var end = x.Until is { } date ? $"\nHasta <t:{date.ToUnixTimeSeconds()}:f>" : "";
        var embed = new EmbedBuilder()
            .WithColor(color)
            .WithAuthor(store, icon.Length > 0 && site?.StartsWith("https://", StringComparison.Ordinal) == true
                ? $"{site}/icons/{icon}.png" : null)
            .WithTitle(title)
            .WithDescription(price + end);
        if (Uri.TryCreate(x.Url, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps) embed.WithUrl(url.AbsoluteUri);
        if (Uri.TryCreate(x.Artwork, UriKind.Absolute, out var art) && art.Scheme == Uri.UriSchemeHttps) embed.WithThumbnailUrl(art.AbsoluteUri);
        return embed.Build();
    }).ToArray();
}
