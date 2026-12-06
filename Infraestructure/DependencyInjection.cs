using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.Extensions.DependencyInjection;
using Synapz.Bot.Integrations.Twitch;
using Synapz.Bot.Services;

namespace Synapz.Bot.Infrastructure;

public static class DependencyInjection
{   
    // Coleccion de servicios
    public static IServiceCollection AddBotServices(
        this IServiceCollection services)
    {
        // Servicios de Discord, singleton no necesitamos abrir una conexion nueva.
        services.AddSingleton<DiscordSocketClient>(_ =>
            new DiscordSocketClient(new DiscordSocketConfig
            {
                // Gateway Intents eventos que debe recibir el bot.
                GatewayIntents = GatewayIntents.Guilds
            })
        );

        services.AddSingleton<InteractionService>(sp =>
        {
            var client = sp.GetRequiredService<DiscordSocketClient>(); // cliente rest de discord

            return new InteractionService(client.Rest); // Ademas del gateway, necesitamos el cliente rest para registrar los comandos.
        });

        // AddHostedService es un servicio que se ejecuta en segundo plano, en este caso el bot de discord.
        services.AddHostedService<DiscordBotService>();

        // Registra IHttpClientFactory, que TwitchApiService recibe en su constructor.
        services.AddHttpClient();

        services.AddSingleton<TwitchApiService>();

        // La que revisa cada cierto tiempo si un streamer inicio stream
        services.AddHostedService<TwitchMonitorService>();

        return services;
    }
}