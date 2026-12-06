using Discord.Interactions;
using Discord.WebSocket;

namespace Synapz.Bot.Commands;

public class GeneralModule : InteractionModuleBase<SocketInteractionContext>
{
    private readonly DiscordSocketClient _client;

    public GeneralModule(DiscordSocketClient client)
    {
        _client = client;
    }
    
    [SlashCommand("ping", "Shows the bot's latency")]
    public async Task PingAsync()
    {
        await RespondAsync($"Pong! {_client.Latency} ms");
    }

    [SlashCommand("hello", "Says hello to the user")]
    public async Task HelloAsync()
    {
        await RespondAsync($"Hello, {Context.User.Mention}!");
    }
}