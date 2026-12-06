using Discord;
using Discord.Interactions;
using Synapz.Bot.Integrations.Twitch;

[Group("twitch", "Comandos relacionados con Twitch")]
public class TwitchModule : InteractionModuleBase<SocketInteractionContext>
{
    private readonly TwitchApiService _twitch;

    public TwitchModule(TwitchApiService twitch)
    {
        _twitch = twitch;
    }

    [SlashCommand("estado", "Consulta si un streamer está en directo")]
    public async Task StatusAsync([Summary("usuario", "Nombre del streamer")] string username = "josseb10"){
        await DeferAsync(); // Aceptar el comando y dar tiempo para procesarlo

        var stream = await _twitch.GetStreamAsync(username);

        if (stream is null)
        {
            await FollowupAsync($"El streamer {username} no está en directo.");
            return;
        }

        var embed = new EmbedBuilder()
            .WithTitle($"🔴 {stream.UserName} está en directo")
            .WithDescription(stream.Title)
            .WithColor(new Color(145, 70, 255))
            .WithUrl($"https://www.twitch.tv/{stream.UserLogin}")
            .AddField("Categoría", stream.GameName, true)
            .AddField("Espectadores", stream.ViewerCount, true)
            .WithFooter("Synapz • Twitch")
            .Build();
            
        await FollowupAsync(embed: embed);
    }
}