using System.Web;
using System.Text.RegularExpressions;

namespace Synapz.Bot.Music;

public enum SongSource { Search, YouTube, SoundCloud, Spotify, Radio, SpotifyPlaylist }

public sealed record SongRequest(SongSource Source, string Value)
{
    public static SongRequest? Parse(string text)
    {
        var input = text.Trim();
        if (input == MusicLibrary.Radio) return new(SongSource.Radio, input);
        if (input.Length is 0 or > 2048 || input.Any(char.IsControl) || input.Contains('\\')) return null;

        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri))
            return input.Length <= 200 && !input.Contains("://") && !input.StartsWith("//")
                ? new(SongSource.Search, input) : null;

        if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0) return null;
        var path = uri.AbsolutePath.Trim('/').Split('/');
        switch (uri.Host)
        {
            case "open.spotify.com":
                if (path.Length == 3 && path[0].StartsWith("intl-")) path = path[1..];
                return path is ["track" or "playlist", var id] && Regex.IsMatch(id, "^[A-Za-z0-9]{22}$")
                    ? new(path[0] == "playlist" ? SongSource.SpotifyPlaylist : SongSource.Spotify, id) : null;

            case "youtu.be":
            case "youtube.com":
            case "www.youtube.com":
            case "m.youtube.com":
            case "music.youtube.com":
                var video = uri.Host == "youtu.be" ? path[0] : path switch
                {
                    ["watch"] => HttpUtility.ParseQueryString(uri.Query)["v"],
                    ["shorts" or "live" or "embed", var key] => key,
                    _ => null
                };
                return video != null && Regex.IsMatch(video, @"\A[A-Za-z0-9_-]{11}\z")
                    ? new(SongSource.YouTube, "https://www.youtube.com/watch?v=" + video) : null;

            case "on.soundcloud.com" when path is [{ Length: > 0 }]:
            case "soundcloud.com" or "www.soundcloud.com" or "m.soundcloud.com"
                when path.Length >= 2 && path[1] != "sets":
                return new(SongSource.SoundCloud, uri.AbsoluteUri);
            default:
                return null;
        }
    }

    public static bool CanSave(string url) => Parse(url) is { Source: not (SongSource.Search or SongSource.SpotifyPlaylist) };
}
