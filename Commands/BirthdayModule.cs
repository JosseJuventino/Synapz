using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using System.Globalization;
using Synapz.Bot.Services;

namespace Synapz.Bot.Commands;

[RequireContext(ContextType.Guild)]
[Group("cumpleaños", "Registrá, actualizá o consultá los cumpleaños del servidor.")]
public sealed class BirthdayModule(Community community) : InteractionModuleBase<SocketInteractionContext>
{
    private static readonly string[] Months =
        ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];

    [SlashCommand("poner", "Guardá o actualizá un cumpleaños. Sin miembro se guarda el tuyo.")]
    public Task SetAsync(
        [Summary("fecha", "Día y mes, por ejemplo 15/08")] string fecha,
        [Summary("miembro", "Solo administradores: la persona a quien le ponés la fecha")] SocketGuildUser? miembro = null)
    {
        if (Target(miembro) is not { } user) return Denied();
        if (Parse(fecha) is not { } date)
            return RespondAsync("Usá día y mes en formato DD/MM, por ejemplo 09/12.", ephemeral: true);
        if (user.IsBot) return RespondAsync("Los bots no cumplen años.", ephemeral: true);

        var previous = community.Read(Context.Guild.Id, s => s.Member(user.Id).Birthday);
        community.Update(Context.Guild.Id, s => s.People[user.Id] = s.Member(user.Id) with
        {
            Birthday = date,
            // Con una fecha nueva vuelve a felicitarse este año; con la misma no se repite.
            YearSent = previous == date ? s.Member(user.Id).YearSent : 0
        });

        var own = user.Id == Context.User.Id;
        var verb = previous == null ? "Guardé" : "Actualicé";
        var who = own ? "tu cumpleaños" : $"el cumpleaños de {user.Mention}";
        var note = community.Read(Context.Guild.Id, s => s.Birthdays) == 0
            ? "\nFalta elegir el canal de avisos con /comunidad." : "";
        return RespondAsync($"{verb} {who}: **{Show(date)}**.{note}", ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("borrar", "Quitá un cumpleaños. Sin miembro se borra el tuyo.")]
    public Task DeleteAsync(
        [Summary("miembro", "Solo administradores: la persona cuya fecha querés quitar")] SocketGuildUser? miembro = null)
    {
        if (Target(miembro) is not { } user) return Denied();
        if (community.Read(Context.Guild.Id, s => s.Member(user.Id).Birthday) == null)
            return RespondAsync("No había ninguna fecha guardada.", ephemeral: true);
        community.Update(Context.Guild.Id, s => s.People[user.Id] = s.Member(user.Id) with { Birthday = null });
        return RespondAsync(user.Id == Context.User.Id ? "Borré tu cumpleaños." : $"Borré el cumpleaños de {user.Mention}.",
            ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("lista", "Mirá los cumpleaños del servidor, del más próximo al más lejano.")]
    public Task ListAsync()
    {
        var today = DateTime.UtcNow.AddHours(-6).Date;
        var people = community.Read(Context.Guild.Id, s => s.People
                .Where(x => x.Value.Birthday != null).Select(x => (Id: x.Key, Date: x.Value.Birthday!)).ToArray())
            .Where(x => Context.Guild.GetUser(x.Id) is { IsBot: false })
            .Select(x => (x.Id, x.Date, Days: DaysUntil(x.Date, today)))
            .OrderBy(x => x.Days).ThenBy(x => x.Date).ToArray();

        var embed = new EmbedBuilder().WithColor(0x9274FF).WithTitle($"Cumpleaños · {Context.Guild.Name}");
        if (people.Length == 0)
            return RespondAsync(embed: embed.WithDescription("Todavía no hay fechas. Usá `/cumpleaños poner` para agregar la tuya.").Build());

        const int max = 40;
        var lines = people.Take(max).Select(x =>
        {
            var when = x.Days switch { 0 => "**¡hoy!**", 1 => "mañana", _ => $"en {x.Days} días" };
            return $"`{Show(x.Date),-6}`  <@{x.Id}>  ·  {when}";
        }).ToList();
        if (people.Length > max) lines.Add($"y {people.Length - max} más…");
        var count = people.Length == 1 ? "1 fecha registrada" : $"{people.Length} fechas registradas";
        return RespondAsync(embed: embed.WithDescription(string.Join("\n", lines))
            .WithFooter($"{count} · Felicitaciones desde las 9:00 de El Salvador").Build(),
            allowedMentions: AllowedMentions.None);
    }

    // Quien no administra el servidor solo puede tocar su propia fecha.
    private SocketGuildUser? Target(SocketGuildUser? member)
    {
        var self = (SocketGuildUser)Context.User;
        if (member == null || member.Id == self.Id) return self;
        return self.GuildPermissions.ManageGuild ? member : null;
    }

    private Task Denied() => RespondAsync("Necesitás el permiso Administrar servidor para cambiar la fecha de otra persona.", ephemeral: true);

    // Acepta 15/08, 15-8, 5/8 y similares. Se guarda como "dd-MM".
    private static string? Parse(string text)
    {
        var parts = text.Trim().Split('/', '-', '.', ' ');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var day) || !int.TryParse(parts[1], out var month) ||
            month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(2000, month)) return null;
        return $"{day:00}-{month:00}";
    }

    private static string Show(string date) =>
        $"{int.Parse(date[..2])} {Months[int.Parse(date[3..]) - 1]}";

    private static int DaysUntil(string date, DateTime today)
    {
        int day = int.Parse(date[..2]), month = int.Parse(date[3..]);
        DateTime Next(int year) => new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));
        var next = Next(today.Year);
        if (next < today) next = Next(today.Year + 1);
        return (next - today).Days;
    }
}
