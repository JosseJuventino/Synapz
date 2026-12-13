using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Synapz.Bot.Integrations.Twitch;
using Synapz.Bot.Commands;

namespace Synapz.Bot.Services;

public class DiscordBotService : BackgroundService
{
    private readonly DiscordSocketClient _client;
    private readonly InteractionService _interactions;
    private readonly IServiceProvider _services;

    public DiscordBotService(
        DiscordSocketClient client,
        InteractionService interactions,
        IServiceProvider services)
    {
        _client = client;
        _interactions = interactions;
        _services = services;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        _client.Ready += OnReadyAsync;
        _client.JoinedGuild += RegisterGuildAsync;
        _client.InteractionCreated += OnInteractionAsync;

        if (_services.GetService<TwitchApiService>() is not null)
            await _interactions.AddModulesAsync(typeof(GeneralModule).Assembly, _services);
        else
        {
            await _interactions.AddModuleAsync<GeneralModule>(_services);
            await _interactions.AddModuleAsync<MusicModule>(_services);
            await _interactions.AddModuleAsync<GameModule>(_services);
            await _interactions.AddModuleAsync<CommunityModule>(_services);
            await _interactions.AddModuleAsync<BirthdayModule>(_services);
        }

        var token = Environment.GetEnvironmentVariable("DISCORD_TOKEN")
            ?? throw new Exception("Token no configurado");

        await _client.LoginAsync(TokenType.Bot, token);
        await _client.StartAsync();

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    // Registrar los comandos en cada servidor al que el bot se une
    private async Task OnReadyAsync()
    {
        var permissions = new GuildPermissions(viewChannel: true, sendMessages: true, connect: true, speak: true);
        _ = _services.GetRequiredService<StoreEmotes>().EnsureAsync();
        Console.WriteLine($"Invitar Synapz: https://discord.com/oauth2/authorize?client_id={_client.CurrentUser.Id}&scope=bot%20applications.commands&permissions={permissions.RawValue}");
        foreach (var guild in _client.Guilds)
            await RegisterGuildAsync(guild);
    }

    private async Task RegisterGuildAsync(SocketGuild guild)
    {
        await _interactions.RegisterCommandsToGuildAsync(guild.Id, deleteMissing: false);
        Console.WriteLine($"Comandos registrados en {guild.Name}");
    }

    private async Task OnInteractionAsync(SocketInteraction interaction)
    {
        var context = new SocketInteractionContext(
            _client,
            interaction
        );

        var result = await _interactions.ExecuteCommandAsync(
            context,
            _services
        );

        if (!result.IsSuccess)
        {
            Console.WriteLine(result.ErrorReason);
        }
    }

    // Apagar el bot
    public override async Task StopAsync(
        CancellationToken cancellationToken)
    {
        // Base para acceder a la clase padre, BackgroundService, y ejecutar su StopAsync
        await base.StopAsync(cancellationToken);

        _client.Ready -= OnReadyAsync;
        _client.JoinedGuild -= RegisterGuildAsync;
        _client.InteractionCreated -= OnInteractionAsync;

        await _client.StopAsync();
        await _client.LogoutAsync();
    }
}
