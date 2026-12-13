using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;
using Lavalink4NET;
using Synapz.Bot.Music;

namespace Synapz.Bot.Services;

public sealed partial class Dashboard(Community community, DiscordSocketClient client, IConfiguration config,
    IAudioService audio, MusicLibrary library, IHttpClientFactory factory,
    ILogger<Dashboard> log) : BackgroundService
{
    private record Session(ulong User,DateTimeOffset Until);
    private readonly ConcurrentDictionary<string,Session> links = new();
    private readonly ConcurrentDictionary<string,Session> sessions = new();
    private readonly ulong guildId = config.GetValue<ulong>("Panel:Guild");
    private static string Key() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public Deal[] Offers { get; set; } = [];
    public string? Link(ulong guild, ulong user)
    {
        if (client.GetGuild(guild)==null || config["Panel:Url"] is not string url) return null;
        if (!url.StartsWith("https://",StringComparison.Ordinal)) return url;
        foreach (var dict in new[]{links,sessions})
            foreach (var entry in dict.Where(x => x.Value.Until <= DateTimeOffset.UtcNow))
                dict.TryRemove(entry.Key,out _);
        var key = Key();
        links[key] = new(user,DateTimeOffset.UtcNow.AddMinutes(2));
        return $"{url}/dashboard/#login={key}&guild={guild}";
    }

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        if (guildId == 0) return;
        using var server = new HttpListener();
        server.Prefixes.Add("http://127.0.0.1:5187/api/");
        try
        {
            server.Start();
            while (!token.IsCancellationRequested)
            {
                var ctx = await server.GetContextAsync().WaitAsync(token);
                using var response = ctx.Response;
                try
                {
                    response.ContentType="application/json";
                    response.Headers["Cache-Control"]="no-store";
                    var data = await Handle(ctx.Request,response,token);
                    var bytes = JsonSerializer.SerializeToUtf8Bytes(data,JsonSerializerOptions.Web);
                    await response.OutputStream.WriteAsync(bytes,token);
                }
                catch (Exception ex)
                {
                    log.LogWarning("Error del panel en {Path}: {Type} {Message}",ctx.Request.Url?.AbsolutePath,ex.GetType().Name,ex.Message);
                    try {response.StatusCode=ex is Discord.Net.HttpException ? 403 : 400;}
                    catch (InvalidOperationException) {}
                }
            }
        }
        catch (HttpListenerException ex) { log.LogError(ex,"No se pudo iniciar la API local del panel"); }
    }

    private readonly Dictionary<string,(string Verifier,DateTimeOffset Until)> pending=new();
    private static string B64(byte[] bytes)=>Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
    private async Task<object> Handle(HttpListenerRequest req,HttpListenerResponse res,CancellationToken token)
    {
        object Deny(int status) { res.StatusCode=status; return new { error=true }; }
        var path=req.Url?.AbsolutePath;
        var guild=client.GetGuild(guildId);
        if (path == "/api/summary" && req.HttpMethod == "GET")
            return community.Read(guildId,s => new {
                online=client.ConnectionState==ConnectionState.Connected && guild!=null,
                members=guild?.MemberCount ?? 0, plays=s.Songs.Values.Sum(x=>x.Count),
                tracks=s.Songs.Count, autoplay=s.Autoplay,
                top=s.Top(), offers=Offers.Select(x=>new { x.Store,x.Title,x.Url,x.Regular,x.Price,x.Discount,x.Currency })
            });
        if (config["Panel:Url"] is not string origin || !origin.StartsWith("https://") ||
            req.Headers["Origin"]!=origin || req.HttpMethod!="POST" || guild==null) return Deny(403);
        object Login(ulong userId)
        {
            var key=Key();
            sessions[key]=new(userId,DateTimeOffset.UtcNow.AddMinutes(30));
            res.Headers["Set-Cookie"]=$"__Host-synapz={key}; Path=/; HttpOnly; Secure; SameSite=Strict; Max-Age=1800";
            return new { ok=true };
        }
        if(path=="/api/login")
            return links.TryRemove(req.Headers["X-Panel-Key"] ?? "",out var link) && link.Until>DateTimeOffset.UtcNow
                ? Login(link.User) : Deny(401);
        var redirect=origin+"/dashboard/";
        if(path=="/api/oauth")
        {
            foreach(var expired in pending.Where(x=>x.Value.Until<DateTimeOffset.UtcNow).ToArray())pending.Remove(expired.Key);
            if(pending.Count>=256)return Deny(429);
            var state=Key();
            var verifier=Key();
            pending[state]=(verifier,DateTimeOffset.UtcNow.AddMinutes(5));
            var hash=B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            res.Headers["Set-Cookie"]=$"__Host-flow={state}; Path=/; HttpOnly; Secure; SameSite=Lax; Max-Age=300";
            return new { url=$"https://discord.com/oauth2/authorize?client_id={client.CurrentUser.Id}&response_type=code&scope=identify&redirect_uri={Uri.EscapeDataString(redirect)}&state={state}&code_challenge={hash}&code_challenge_method=S256" };
        }
        if(req.ContentLength64>8192 || req.ContentLength64<0)return Deny(400);
        var body=req.ContentLength64>0 ? await JsonNode.ParseAsync(req.InputStream,cancellationToken:token) : new JsonObject();
        if(path=="/api/callback")
        {
            var state=(string?)body?["state"];
            if(state==null || state!=req.Cookies["__Host-flow"]?.Value || !pending.Remove(state,out var flow) ||
                flow.Until<DateTimeOffset.UtcNow)return Deny(403);
            using var api=factory.CreateClient();
            api.Timeout=TimeSpan.FromSeconds(6);
            using var form=new FormUrlEncodedContent(new Dictionary<string,string>{
                ["client_id"]=client.CurrentUser.Id.ToString(),["code"]=(string)body!["code"]!,
                ["code_verifier"]=flow.Verifier,["grant_type"]="authorization_code",["redirect_uri"]=redirect});
            using var result=await api.PostAsync("https://discord.com/api/v10/oauth2/token",form,token);
            if(!result.IsSuccessStatusCode)return Deny(401);
            var access=(string)JsonNode.Parse(await result.Content.ReadAsStringAsync(token))!["access_token"]!;
            api.DefaultRequestHeaders.Authorization=new("Bearer",access);
            var me=JsonNode.Parse(await api.GetStringAsync("https://discord.com/api/v10/users/@me",token));
            return Login(ulong.Parse((string)me!["id"]!));
        }
        var cookie=req.Cookies["__Host-synapz"]?.Value ?? "";
        if (!sessions.TryGetValue(cookie,out var session) || session.Until<=DateTimeOffset.UtcNow) return Deny(401);
        if (path=="/api/logout") { sessions.TryRemove(cookie,out _); return new { ok=true }; }
        if(client.ConnectionState!=ConnectionState.Connected)return Deny(503);
        if(path=="/api/guilds")return client.Guilds.Where(g=>g.GetUser(session.User)?.GuildPermissions.ManageGuild==true)
            .Select(g=>new {id=g.Id.ToString(),g.Name});
        if(ulong.TryParse(req.QueryString["guild"],out var selected)) guild=client.GetGuild(selected);
        if(guild==null || !((IGuild)guild).Available)return Deny(403);
        var user=guild.GetUser(session.User);
        if (user==null || !user.GuildPermissions.ManageGuild) return Deny(403);
        var channels=guild.TextChannels.Where(c=>Perms(user,c).ViewChannel &&
            Perms(guild.CurrentUser,c) is { ViewChannel:true,SendMessages:true,EmbedLinks:true })
            .Select(c=>new { id=c.Id.ToString(), c.Name }).ToArray();
        if(path=="/api/admin")return Snapshot(guild,user,channels);
        if(path=="/api/player")return Player(guild,user);
        if(path!="/api/action" || body is not JsonObject input)return Deny(404);
        var action=(string)input["action"]!;
        if(!await ApplyAsync(guild,user,input,action,channels.Select(c=>c.id).ToArray(),token))return Deny(403);
        var target=(string?)input["id"] ?? (string?)input["role"] ?? (string?)input["name"] ?? guild.Name;
        if(input["reason"] is JsonValue reason)target+=$" · {reason}";
        community.Audit(guild.Id,user.DisplayName,action,target);
        return new { ok=true };
    }
}
