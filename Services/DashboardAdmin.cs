using Discord;
using Discord.WebSocket;
using Lavalink4NET.Players;
using Synapz.Bot.Music;
using Lavalink4NET.Players.Queued;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Synapz.Bot.Services;

public sealed partial class Dashboard
{
    private static bool Above(SocketGuildUser actor,int position) =>
        actor.Id==actor.Guild.OwnerId || actor.Hierarchy>position;

    private static bool CanTarget(SocketGuildUser actor, SocketGuildUser target) =>
        actor.Id!=target.Id && target.Id!=actor.Guild.OwnerId && target.Id!=actor.Guild.CurrentUser.Id &&
        Above(actor,target.Hierarchy) && Above(actor.Guild.CurrentUser,target.Hierarchy);

    private static bool CanRole(SocketGuildUser actor,SocketRole role) =>
        !role.IsEveryone && !role.IsManaged && actor.GuildPermissions.ManageRoles &&
        actor.Guild.CurrentUser.GuildPermissions.ManageRoles &&
        Above(actor,role.Position) && Above(actor.Guild.CurrentUser,role.Position) &&
        (actor.GuildPermissions.Administrator || (role.Permissions.RawValue & ~actor.GuildPermissions.RawValue)==0);

    // Discord.Net lanza excepciones con hilos y tipos de canal que no modela (foros, medios, etc.).
    private static ChannelPermissions Perms(SocketGuildUser user,IGuildChannel channel)
    {
        try { return user.GetPermissions(channel); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return ChannelPermissions.None; }
    }

    private static bool Visible(SocketGuildUser user,SocketGuildChannel channel) =>
        Perms(user,channel).ViewChannel && Perms(user.Guild.CurrentUser,channel).ViewChannel;

    private object Player(SocketGuild guild,SocketGuildUser user)
    {
        if(!audio.Players.TryGetPlayer<QueuedLavalinkPlayer>(guild.Id,out var p) || p==null ||
            guild.GetVoiceChannel(p.VoiceChannelId) is not {} voice || !Visible(user,voice))
            return new { connected=false };
        return new { connected=true,channel=voice.Name, title=p.CurrentTrack is null ? null : SongItem.Describe(p.CurrentItem).Title,
            artist=p.CurrentTrack is null ? null : SongItem.Describe(p.CurrentItem).Artist,
            paused=p.State==PlayerState.Paused,volume=(int)Math.Round(p.Volume*100),
            position=p.Position?.RelativePosition.TotalSeconds,duration=p.CurrentTrack?.Duration.TotalSeconds,
            queue=p.Queue.Take(30).Select(q=>SongItem.Describe(q).Title).ToArray() };
    }

    private object Snapshot(SocketGuild g,SocketGuildUser u,object channels)
    {
        var a=u.GuildPermissions;
        var b=g.CurrentUser.GuildPermissions;
        var stats=community.Read(g.Id,s=>s);
        return new {
            g.Name, id=g.Id.ToString(), me=u.DisplayName, g.MemberCount, latency=client.Latency,
            channels, stats.Options, stats.Autoplay, welcome=stats.Welcome.ToString(), birthday=stats.Birthdays.ToString(),
            permissions=new { kick=a.KickMembers&&b.KickMembers,ban=a.BanMembers&&b.BanMembers,
                timeout=a.ModerateMembers&&b.ModerateMembers,roles=a.ManageRoles&&b.ManageRoles,
                channels=a.ManageChannels&&b.ManageChannels,access=a.ManageRoles&&b.ManageRoles },
            members=g.Users.OrderBy(x=>x.DisplayName).Select(x=>new {
                id=x.Id.ToString(),name=x.DisplayName,username=x.Username,bot=x.IsBot,avatar=x.GetAvatarUrl(size:64)??x.GetDefaultAvatarUrl(),
                joined=x.JoinedAt,roles=x.Roles.Where(r=>!r.IsEveryone).Select(r=>r.Id.ToString()),
                canTarget=CanTarget(u,x),admin=x.GuildPermissions.Administrator,timeout=x.TimedOutUntil,
                birthday=stats.Member(x.Id).Birthday,plays=stats.Member(x.Id).Requests }),
            roles=g.Roles.OrderByDescending(r=>r.Position).Select(r=>new{
                id=r.Id.ToString(),r.Name,color=$"#{r.Colors.PrimaryColor.RawValue:X6}",edit=CanRole(u,r),r.IsEveryone,
                permissions=r.Permissions.ToList().Select(p=>p.ToString()) }),
            rooms=g.Channels.Where(c=>c is not SocketThreadChannel && Visible(u,c)).OrderBy(c=>c.Position).Select(c=>new {
                id=c.Id.ToString(),c.Name,kind=c is SocketCategoryChannel?"Categoría":c is SocketVoiceChannel?"Voz":"Texto",
                category=(c as INestedChannel)?.CategoryId?.ToString(),
                edit=Perms(u,c).ManageChannel && Perms(g.CurrentUser,c).ManageChannel,
                access=Perms(u,c).ManageRoles && Perms(g.CurrentUser,c).ManageRoles,
                overrides=c.PermissionOverwrites.Where(o=>o.TargetType==PermissionTarget.Role)
                    .Select(o=>new{id=o.TargetId.ToString(),view=o.Permissions.ViewChannel.ToString(),send=o.Permissions.SendMessages.ToString()}) }),
            days=stats.Days,top=stats.Top(),plays=stats.Songs.Values.Sum(x=>x.Count),events=stats.Events,
            player=Player(g,u)
        };
    }

    private async Task<bool> ApplyAsync(SocketGuild g,SocketGuildUser u,JsonObject input,string action,
        string[] allowed,CancellationToken token)
    {
        string Field(string key)=>((string?)input[key]??"").Trim();
        bool Flag(string key)=>(bool?)input[key]??false;
        ulong Id(string key)=>ulong.TryParse(Field(key),out var id)?id:0;
        var target=Id("id")==0?null:g.GetUser(Id("id"));
        var role=Id("role")==0?null:g.GetRole(Id("role"));
        var channel=Id("id")==0?null:g.GetChannel(Id("id"));
        if(Field("id").Length>20 || Field("role").Length>20)return false;
        var name=Field("name");
        var a=u.GuildPermissions;
        var b=g.CurrentUser.GuildPermissions;
        var reason=Field("reason");
        if(reason.Length>200 || name.Length>90 || name.Any(char.IsControl))return false;
        var request=new RequestOptions { AuditLogReason=$"Synapz · {u.Id} · {action} {reason}" };
        if(action=="settings")
        {
            var old=community.Read(g.Id,s=>s);
            bool Valid(string key,string previous)=>Field(key)==previous || Field(key)=="0" || allowed.Contains(Field(key));
            if(!Valid("welcome",old.Welcome.ToString()) || !Valid("birthday",old.Birthdays.ToString()) ||
               !Valid("deals",old.Options.Deals) || !Valid("twitch",old.Options.Twitch) ||
               !int.TryParse(Field("discount"),out int discount) || discount is <1 or >100 ||
               Field("greeting").Length is <1 or >500 || Field("celebration").Length is <1 or >500 ||
               Field("stores").Split(',').Any(x=>x is not ("Xbox" or "Steam" or "Epic Games")))return false;
            var streamers=Field("streamers").ToLowerInvariant().Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
            if(streamers.Length>20 || streamers.Any(x=>!Regex.IsMatch(x,"^[a-z0-9_]{1,25}$")))return false;
            var tiktok = (input["tikTok"] is null ? old.Options.TikTok : Field("tikTok"))
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.TrimStart('@').ToLowerInvariant()).Distinct().ToArray();
            if (tiktok.Length > 20 || tiktok.Any(x => !Regex.IsMatch(x, @"^[a-z0-9_.]{1,24}\z") || x.EndsWith('.')))
                return false;
            community.Update(g.Id,s=>{
                s.Welcome=Id("welcome");s.Birthdays=Id("birthday");s.Autoplay=Flag("autoplay");
                s.Options=new(Field("greeting"),Field("celebration"),Field("deals"),Field("stores"),discount,
                    Field("twitch"),string.Join(',',streamers),Flag("announce"),string.Join(',',tiktok));
            });
            return true;
        }
        if(action is "pause" or "resume" or "skip" or "volume")
        {
            var gate=library.GuildLock(g.Id);
            if(!await gate.WaitAsync(1000,token))return false;
            try{
                if(!audio.Players.TryGetPlayer<QueuedLavalinkPlayer>(g.Id,out var player) || player==null ||
                    g.GetVoiceChannel(player.VoiceChannelId) is not {} voice || !Visible(u,voice))return false;
                if(action=="pause")await player.PauseAsync(token);
                if(action=="resume")await player.ResumeAsync(token);
                if(action=="skip")await player.SkipAsync(cancellationToken:token);
                if(action=="volume"){
                    if(!int.TryParse(Field("volume"),out var volume)||volume is <0 or >100)return false;
                    await player.SetVolumeAsync(volume/100f,token);
                }
                return true;
            }finally{gate.Release();}
        }
        if(!Flag("confirmed"))return false;
        if(action=="role-create" && a.ManageRoles && b.ManageRoles && name.Length>0)
        {
            await g.CreateRoleAsync(name,GuildPermissions.None,options:request);
            return true;
        }
        if(action=="channel-create" && a.ManageChannels && b.ManageChannels && name.Length>0)
        {
            if(Field("kind")=="category")await g.CreateCategoryChannelAsync(name,options:request);
            else if(Field("kind")=="voice")await g.CreateVoiceChannelAsync(name,options:request);
            else await g.CreateTextChannelAsync(name,options:request);
            return true;
        }
        if(action.StartsWith("channel-") && channel!=null && Visible(u,channel) &&
            Perms(u,channel).ManageChannel && Perms(g.CurrentUser,channel).ManageChannel)
        {
            if(action=="channel-rename" && name.Length>0)await channel.ModifyAsync(p=>p.Name=name,request);
            else if(action=="channel-delete")await channel.DeleteAsync(request);
            else if(action=="channel-access" && role!=null && (role.IsEveryone || CanRole(u,role)) &&
                Perms(u,channel).ManageRoles && Perms(g.CurrentUser,channel).ManageRoles)
            {
                var current=channel.GetPermissionOverwrite(role)??OverwritePermissions.InheritAll;
                var view=Enum.Parse<PermValue>(Field("view"));
                var send=Enum.Parse<PermValue>(Field("send"));
                if(!Enum.IsDefined(view)||!Enum.IsDefined(send)||
                    send==PermValue.Allow && (!Perms(u,channel).SendMessages||!Perms(g.CurrentUser,channel).SendMessages))return false;
                await channel.AddPermissionOverwriteAsync(role,current.Modify(viewChannel:view,sendMessages:send),request);
            }
            else return false;
            return true;
        }
        if(role!=null && CanRole(u,role))
        {
            if(action=="role-delete"){await role.DeleteAsync(request);return true;}
            if(action=="role-edit" && name.Length>0 && Regex.IsMatch(Field("color"),"^#[a-fA-F0-9]{6}$")){
                await role.ModifyAsync(p=>{p.Name=name;p.Color=new Color(Convert.ToUInt32(Field("color")[1..],16));},request);
                return true;
            }
        }
        if(target==null || !CanTarget(u,target))return false;
        if(action is "assign" or "revoke" && role!=null && CanRole(u,role)){
            if(action=="assign")await target.AddRoleAsync(role,request);else await target.RemoveRoleAsync(role,request);
            return true;
        }
        if(reason.Length==0)return false;
        if(action=="kick" && a.KickMembers && b.KickMembers)await target.KickAsync(reason,request);
        else if(action=="ban" && a.BanMembers && b.BanMembers)await g.AddBanAsync(target,0,reason,request);
        else if(a.ModerateMembers && b.ModerateMembers && !target.GuildPermissions.Administrator){
            if(action=="timeout" && int.TryParse(Field("minutes"),out int minutes) && minutes is >=1 and <=40320)
                await target.SetTimeOutAsync(TimeSpan.FromMinutes(minutes),request);
            else if(action=="untimeout")await target.RemoveTimeOutAsync(request);
            else return false;
        }
        else return false;
        return true;
    }
}
