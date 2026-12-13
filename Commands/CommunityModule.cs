using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using System.Globalization;
using Synapz.Bot.Services;

namespace Synapz.Bot.Commands;

[RequireContext(ContextType.Guild)]
public sealed class CommunityModule(Community community, Dashboard dashboard) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("panel","Abrí el panel del servidor.")]
    public Task PanelAsync()
    {
        var admin = ((SocketGuildUser)Context.User).GuildPermissions.ManageGuild;
        var link = dashboard.Link(Context.Guild.Id,Context.User.Id);
        if (link == null) return RespondAsync("Panel sin configurar en este servidor.",ephemeral:true);
        if (!admin) link = link.Split('#')[0];
        return RespondAsync(link.Contains('#') ? "Acceso privado de un solo uso. Caduca en 2 minutos. No compartas el enlace." :
            "Consultá las estadísticas y ofertas del servidor.",components:new ComponentBuilder()
            .WithButton("Abrir Synapz",style:ButtonStyle.Link,url:link).Build(),ephemeral:true);
    }
    [SlashCommand("topmusic","Las diez pistas más reproducidas del servidor.")]
    public Task TopAsync() => ShowTopAsync(false);

    private Task ShowTopAsync(bool ephemeral)
    {
        var top = community.Read(Context.Guild.Id,s => s.Top());
        var rows = top.Select((song,i) =>
            $"**{i+1:00}**  {Format.Sanitize(song.Title.Length > 110 ? song.Title[..110]+"…" : song.Title)} · **{song.Count}×**");
        return RespondAsync(embed:new EmbedBuilder().WithTitle("Top music · " + Context.Guild.Name)
            .WithDescription(top.Length == 0 ? "Todavía no hay reproducciones. Empezá con /play." : string.Join("\n\n",rows))
            .WithColor(0x9274FF).WithFooter("Reproducciones desde la activación del ranking").Build(),ephemeral:ephemeral);
    }

    [SlashCommand("perfil","Mirá tu tarjeta de miembro o la de otra persona.")]
    public Task ProfileAsync(SocketGuildUser? miembro = null)
    {
        var user = miembro ?? (SocketGuildUser)Context.User;
        var guild = Context.Guild;
        var (requests, rank) = community.Read(guild.Id, s =>
        {
            var count = s.Member(user.Id).Requests;
            return (count, 1 + s.People.Values.Count(member => member.Requests > count));
        });
        var role = user.Id == guild.OwnerId ? "Propietario" : user.IsBot ? "Bot" :
            user.Roles.Where(r => !r.IsEveryone && !r.IsManaged).MaxBy(r => r.Position)?.Name ?? "Miembro";
        var avatar = user.GetGuildAvatarUrl(size: 256) ?? user.GetAvatarUrl(size: 256) ?? user.GetDefaultAvatarUrl();
        var card = BuildProfile(user.DisplayName, user.Username, avatar, guild.Name, role,
            user.JoinedAt, requests, rank, user.Id == Context.User.Id);
        return RespondAsync(components: card, flags: MessageFlags.ComponentsV2, allowedMentions: AllowedMentions.None);
    }

    internal static MessageComponent BuildProfile(string display, string username, string avatar,
        string guild, string role, DateTimeOffset? joined, int requests, int rank, bool own)
    {
        static string Clean(string value) => Format.Sanitize(value.ReplaceLineEndings(" "));
        var header = $"## {Clean(display)}\n@{Clean(username)}\n**{Clean(role)}** · {Clean(guild)}";
        var card = new ContainerBuilder().WithAccentColor(new Color(0x9274FF))
            .WithSection(new SectionBuilder(new ThumbnailBuilder(new UnfurledMediaItemProperties(avatar),
                $"Avatar de {display}"), [new TextDisplayBuilder(header)]));
        if (joined is { } date)
        {
            var local = date.ToOffset(TimeSpan.FromHours(-6));
            var days = Math.Max(0, (DateTime.UtcNow.AddHours(-6).Date - local.Date).Days);
            var since = local.ToString("d 'de' MMMM 'de' yyyy", CultureInfo.GetCultureInfo("es-SV"));
            var duration = days switch { 0 => "Se unió hoy", 1 => "1 día en el servidor", _ => $"{days:N0} días en el servidor" };
            card.WithSeparator().WithTextDisplay($"**{duration}**\nMiembro desde el {since}");
        }
        var activity = requests == 0
            ? own ? "Pedí tu primera canción con `/play` para entrar al ranking." : "Todavía no tiene pedidos reproducidos."
            : $"**{requests:N0}** {(requests == 1 ? "pedido reproducido" : "pedidos reproducidos")}  ·  Puesto **#{rank}** del servidor";
        card.WithSeparator().WithTextDisplay($"### Actividad musical\n{activity}")
            .WithActionRow(new ActionRowBuilder().WithButton("Ver top de canciones", "profile:top", ButtonStyle.Secondary)
                .WithButton("Ver avatar", style: ButtonStyle.Link, url: avatar));
        return new ComponentBuilderV2().WithContainer(card).Build();
    }

    [ComponentInteraction("profile:top")]
    public Task ProfileTopAsync() => ShowTopAsync(true);

    [SlashCommand("cumpleaños","Registrá día y mes para recibir una felicitación pública, consultalos o borralos.")]
    public Task BirthdayAsync([Summary("fecha","DD/MM para registrar o borrar para eliminar. Sin fecha para consultar.")] string? fecha = null)
    {
        var guild = Context.Guild.Id;
        var id = Context.User.Id;
        if (fecha == null)
            return RespondAsync(community.Read(guild,s => s.Member(id).Birthday) is { } d ?
                $"Tu cumpleaños es el {d.Replace('-','/')}. Usá /cumpleaños fecha:borrar para quitarlo." :
                "Usá /cumpleaños fecha:15/08 para recibir tu felicitación pública.",ephemeral:true);
        var erase = fecha.Trim().Equals("borrar",StringComparison.OrdinalIgnoreCase);
        if (!erase && !DateOnly.TryParseExact(fecha.Trim()+"/2000","dd/MM/yyyy",System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out _))
            return RespondAsync("Usá día y mes en formato DD/MM, por ejemplo 09/12.",ephemeral:true);
        community.Update(guild,s => s.People[id] = s.Member(id) with { Birthday=erase ? null : fecha.Trim().Replace('/','-') });
        return RespondAsync(erase ? "Borré tu cumpleaños." : community.Read(guild,s => s.Birthdays) == 0 ?
            "Fecha guardada. Falta configurar el canal con /comunidad." : "Fecha guardada. Te felicitaremos en el servidor a partir de las 9 de la mañana de El Salvador.",ephemeral:true);
    }

    [SlashCommand("comunidad","Configurá o desactivá los avisos del servidor.")]
    [RequireUserPermission(GuildPermission.ManageGuild)]
    [DefaultMemberPermissions(GuildPermission.ManageGuild)]
    public Task ConfigureAsync([Choice("Bienvenidas","welcome"),Choice("Cumpleaños","birthday")] string aviso,
        [Summary("canal","Dejá vacío para desactivar este aviso.")] ITextChannel? canal=null)
    {
        if (canal != null && (canal.GuildId != Context.Guild.Id || canal is not SocketTextChannel text ||
            Context.Guild.CurrentUser.GetPermissions(text) is not { ViewChannel:true, SendMessages:true, EmbedLinks:true }))
            return RespondAsync("Elegí un canal donde pueda ver, enviar mensajes e insertar enlaces.",ephemeral:true);
        community.Update(Context.Guild.Id,s =>
        {
            if (aviso == "welcome") s.Welcome=canal?.Id ?? 0;
            else s.Birthdays=canal?.Id ?? 0;
        });
        return RespondAsync(canal == null ? "Aviso desactivado." : $"Aviso activado en <#{canal.Id}>.",ephemeral:true);
    }
}
