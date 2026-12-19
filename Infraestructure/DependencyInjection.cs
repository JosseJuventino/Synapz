using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Lavalink4NET.Extensions;
using Microsoft.Extensions.Configuration;
using Synapz.Bot.Music;
using Microsoft.Extensions.DependencyInjection;
using Synapz.Bot.Integrations.Twitch;
using Synapz.Bot.Services;

namespace Synapz.Bot.Infrastructure;

public static class DependencyInjection
{   
    // Coleccion de servicios
    public static IServiceCollection AddBotServices(
        this IServiceCollection services, IConfiguration configuration)
    {
        // Servicios de Discord, singleton no necesitamos abrir una conexion nueva.
        services.AddSingleton<DiscordSocketClient>(_ =>
            new DiscordSocketClient(new DiscordSocketConfig
            {
                AlwaysDownloadUsers = configuration.GetValue<bool>("Community:Members"),
                // Gateway Intents eventos que debe recibir el bot.
                GatewayIntents = GatewayIntents.Guilds | GatewayIntents.GuildVoiceStates |
                    (configuration.GetValue<bool>("Community:Members") ? GatewayIntents.GuildMembers : GatewayIntents.None)
            })
        );

        services.AddSingleton<InteractionService>(sp =>
        {
            var client = sp.GetRequiredService<DiscordSocketClient>(); // cliente rest de discord

            return new InteractionService(client.Rest); // Ademas del gateway, necesitamos el cliente rest para registrar los comandos.
        });

        // AddHostedService es un servicio que se ejecuta en segundo plano, en este caso el bot de discord.
        services.AddSingleton<Community>();
        services.AddHostedService(sp => sp.GetRequiredService<Community>());
        services.AddHostedService<DiscordBotService>();
        services.AddLavalink();
        services.AddSingleton<SpotifyCatalog>();
        services.AddSingleton<SongResolver>();
        services.AddSingleton<PlaybackAlerts>();
        services.AddHostedService<EmptyVoiceChannelService>();
        services.AddSingleton<SongCard>();
        services.AddSingleton<StoreEmotes>();
        services.AddSingleton<ExchangeRates>();
        services.ConfigureLavalink(options =>
        {
            options.BaseAddress = new Uri("http://127.0.0.1:2333");
            options.Passphrase = configuration["Lavalink:Password"]
                ?? throw new InvalidOperationException("Configurá Lavalink__Password o usá iniciar.ps1.");
            options.ReadyTimeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton(new MusicLibrary(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Synapz", "playlists")));

        // Registra IHttpClientFactory, que TwitchApiService recibe en su constructor.
        services.AddHttpClient();
        services.AddSingleton<GameCatalog>();
        services.AddSingleton<Dashboard>();
        services.AddHostedService(sp => sp.GetRequiredService<Dashboard>());
        services.AddHostedService<GameDealsService>();
        services.AddHostedService<TikTokMonitorService>();

        if (!string.IsNullOrWhiteSpace(configuration["Twitch:ClientId"]) &&
            !string.IsNullOrWhiteSpace(configuration["Twitch:ClientSecret"]))
        {
            services.AddSingleton<TwitchApiService>();
            services.AddHostedService<TwitchMonitorService>();
        }

        return services;
    }
}
