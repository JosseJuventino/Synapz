using Lavalink4NET;
using Lavalink4NET.Rest.Entities.Tracks;
using Lavalink4NET.Tracks;
using Microsoft.Extensions.Logging;

namespace Synapz.Bot.Music;

public sealed class SongResolver(IAudioService audio, SpotifyCatalog spotify, ILogger<SongResolver> log)
{
    public async Task<LavalinkTrack?> ResolveAsync(SongRequest song)
    {
        if (song.Source is not (SongSource.Search or SongSource.Spotify))
            return await LoadAsync(song.Value, TrackSearchMode.None);

        var query = song.Source == SongSource.Spotify ? await spotify.FindAsync(song.Value) : song.Value;
        if (string.IsNullOrWhiteSpace(query)) return null;

        // Un enlace de Spotify aporta metadatos. Solamente se encola la pista reproducible.
        try
        {
            var video = await LoadAsync(query, TrackSearchMode.YouTube);
            if (video != null) return video;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Falló la búsqueda en YouTube. Probando SoundCloud.");
        }
        return await LoadAsync(query, TrackSearchMode.SoundCloud);
    }

    private async Task<LavalinkTrack?> LoadAsync(string query, TrackSearchMode mode)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        return await audio.Tracks.LoadTrackAsync(query, mode, cancellationToken: timeout.Token);
    }
}
