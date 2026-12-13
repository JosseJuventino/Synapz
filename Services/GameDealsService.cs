using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace Synapz.Bot.Services;

public sealed class GameDealsService(DiscordSocketClient client, GameCatalog catalog, Dashboard dashboard, Community community,
    ILogger<GameDealsService> log) : BackgroundService
{
    public record History(DateTimeOffset Checked, Dictionary<string, decimal> Prices);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Synapz");
        var next=DateTimeOffset.MinValue;
        Deal[] deals=[];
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
                            await channel.SendMessageAsync(Render(selected), allowedMentions: AllowedMentions.None);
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

    public static string Render(Deal[] deals)
    {
        var lines = deals.Select(x =>
        {
            var title = Format.Sanitize(x.Title.ReplaceLineEndings(" "));
            if (title.Length > 75) title = title[..75] + "…";
            var price = x.Price == 0 ? "**GRATIS**" :
                $"~~{x.Regular:F2}~~ → **{x.Price:F2} {x.Currency}** (−{x.Discount}%)";
            var end = x.Until is { } date ? $" · Hasta <t:{date.ToUnixTimeSeconds()}:f>" : "";
            return $"{x.Store} · **[{title}](<{x.Url}>)**\n{price}{end}";
        });
        return "🎮 **Ofertas de juegos · El Salvador 🇸🇻**\n\n" + string.Join("\n\n", lines);
    }
}
