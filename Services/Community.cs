using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace Synapz.Bot.Services;

public record SongCount(string Title, string Artist, int Count);
public record MemberStats(string? Birthday = null, int YearSent = 0, int Requests = 0);
public record GuildOptions(
    string Greeting = "¡Hola, {usuario}! Usá **/perfil** para ver tus estadísticas, **/play** para poner música y **/search** para encontrar juegos.",
    string Celebration = "🎂 ¡Feliz cumpleaños, {usuario}! Que hoy te sobren buenas partidas y buena música.",
    string Deals = "0", string Stores = "Steam,Xbox,Epic Games", int Discount = 1,
    string Twitch = "0", string Streamers = "", bool Announce = true, string TikTok = "");
public record EventEntry(DateTimeOffset Date,string Actor,string Action,string Target);
public record DayStats(int Members,int Plays);
public sealed class GuildStats
{
    public int StreamerListVersion { get; set; }
    public GuildOptions Options { get; set; } = new();
    public List<EventEntry> Events { get; set; } = [];
    public Dictionary<string,DayStats> Days { get; set; } = new();
    public ulong Welcome { get; set; }
    public ulong Birthdays { get; set; }
    public bool Autoplay { get; set; }
    public Dictionary<string, SongCount> Songs { get; set; } = new();
    public Dictionary<ulong, MemberStats> People { get; set; } = new();
    public MemberStats Member(ulong id) => People.GetValueOrDefault(id) ?? new();
    public SongCount[] Top() => Songs.Values.OrderByDescending(x => x.Count).ThenBy(x => x.Title).Take(10).ToArray();
}

public sealed class Community(DiscordSocketClient client, IConfiguration config, ILogger<Community> log) : BackgroundService
{
    private readonly string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Synapz");
    private readonly object gate = new();
    private readonly Dictionary<ulong, GuildStats> cache = new();
    private string PathFor(ulong id) => Path.Combine(directory, $"community-{id}.json");

    public T Read<T>(ulong id, Func<GuildStats,T> read)
    {
        lock (gate)
        {
            if (!cache.TryGetValue(id, out var data))
            {
                var file = PathFor(id);
                var primary = id.ToString() == config["Panel:Guild"];
                var initial = primary ? new GuildOptions(Deals:config["Deals:ChannelId"] ?? "0",
                    Twitch:config["Discord:StreamChannelId"] ?? "0",Streamers:"josseb10,gus_rmro") : new GuildOptions();
                data = primary ? new GuildStats {
                        Welcome = config.GetValue<ulong>("Panel:Welcome"),
                        Birthdays = config.GetValue<ulong>("Panel:Birthdays") } : new GuildStats();
                data.Options=initial;
                if(File.Exists(file))
                {
                    var raw=File.ReadAllText(file);
                    data=JsonSerializer.Deserialize<GuildStats>(raw)!;
                    if(!raw.Contains("\"Options\":",StringComparison.Ordinal)) data.Options=initial;
                }
                if (primary && data.StreamerListVersion < 1)
                {
                    const string login = "rz____12";
                    var streamers = data.Options.Streamers.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (!streamers.Contains(login, StringComparer.OrdinalIgnoreCase))
                        data.Options = data.Options with { Streamers = string.Join(",", streamers.Append(login)) };
                    data.StreamerListVersion = 1;
                }
                cache.Add(id,data);
            }
            return read(data);
        }
    }

    public void Update(ulong id, Action<GuildStats> change) => Read(id, data =>
    {
        Directory.CreateDirectory(directory);
        var file = PathFor(id);
        var next = new GuildStats { StreamerListVersion=data.StreamerListVersion,
            Welcome=data.Welcome, Birthdays=data.Birthdays, Autoplay=data.Autoplay,
            Songs=new(data.Songs), People=new(data.People), Options=data.Options, Events=[..data.Events], Days=new(data.Days) };
        change(next);
        File.WriteAllText(file+".tmp", JsonSerializer.Serialize(next));
        File.Move(file+".tmp",file,true);
        cache[id]=next;
        return true;
    });

    public void Record(ulong id, string key, string title, string artist, ulong requestedBy)
    {
        Update(id, data =>
        {
            data.Songs[key] = new(title, artist, (data.Songs.GetValueOrDefault(key)?.Count ?? 0)+1);
            if (requestedBy == 0) return;
            var user = data.Member(requestedBy);
            data.People[requestedBy] = user with { Requests = user.Requests+1 };
        });
    }

    public void Audit(ulong id,string actor,string action,string target) => Update(id,s=>{
        s.Events.Insert(0,new(DateTimeOffset.UtcNow,actor,action,target));
        if(s.Events.Count>250)s.Events.RemoveAt(250);
    });

    private static string Render(string template, IGuildUser user) =>
        template.Replace("{servidor}",user.Guild.Name).Replace("{usuario}",user.Mention);

    private async Task WelcomeAsync(SocketGuildUser user)
    {
        if (user.IsBot) return;
        try
        {
            Audit(user.Guild.Id,"Discord","Ingreso",user.DisplayName);
            var channel = user.Guild.GetTextChannel(Read(user.Guild.Id, s => s.Welcome));
            if (channel == null) return;
            var card = new EmbedBuilder().WithColor(0x9274FF).WithTitle($"¡Bienvenido a {user.Guild.Name}!")
                .WithThumbnailUrl(user.GetAvatarUrl() ?? user.GetDefaultAvatarUrl())
                .WithDescription(Render(Read(user.Guild.Id,s=>s.Options.Greeting),user)).Build();
            await channel.SendMessageAsync(embed:card, allowedMentions:AllowedMentions.None);
        }
        catch (Exception ex) { log.LogError(ex,"Error al dar la bienvenida en {Guild}",user.Guild.Id); }
    }

    private async Task CelebrateAsync(SocketGuild guild)
    {
        var today = DateTime.UtcNow.AddHours(-6);
        if (today.Hour < 9) return;
        var (channelId,users) = Read(guild.Id,s => (s.Birthdays,s.People.Where(x =>
            x.Value.YearSent != today.Year && (x.Value.Birthday == today.ToString("dd-MM") ||
            (today.Month == 2 && today.Day == 28 && !DateTime.IsLeapYear(today.Year) && x.Value.Birthday == "29-02")))
            .Select(x => x.Key).ToArray()));
        if (guild.GetTextChannel(channelId) is not { } channel) return;
        foreach (var id in users)
        {
            var user = await ((IGuild)guild).GetUserAsync(id);
            if (user == null || Read(guild.Id,s => s.Member(id).Birthday) == null) continue;
            await channel.SendMessageAsync(Render(Read(guild.Id,s=>s.Options.Celebration),user),
                allowedMentions:new AllowedMentions { UserIds = new List<ulong> { id } });
            Update(guild.Id,s => s.People[id] = s.Member(id) with { YearSent=today.Year });
        }
    }

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        client.UserJoined += WelcomeAsync;
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (client.ConnectionState == ConnectionState.Connected)
                    foreach (var guild in client.Guilds)
                        try {
                            var day=DateTime.UtcNow.AddHours(-6).ToString("yyyy-MM-dd");
                            if(Read(guild.Id,s=>s.Days.GetValueOrDefault(day)!=new DayStats(guild.MemberCount,s.Songs.Values.Sum(x=>x.Count))))
                                Update(guild.Id,s=>{
                                    s.Days[day]=new(guild.MemberCount,s.Songs.Values.Sum(x=>x.Count));
                                    if(s.Days.Count>90)s.Days.Remove(s.Days.Keys.Min()!);
                                });
                            await CelebrateAsync(guild);
                        }
                        catch (Exception ex) { log.LogWarning(ex,"Error de cumpleaños en {Guild}",guild.Id); }
                await Task.Delay(TimeSpan.FromMinutes(5),token);
            }
        }
        finally { client.UserJoined -= WelcomeAsync; }
    }
}
