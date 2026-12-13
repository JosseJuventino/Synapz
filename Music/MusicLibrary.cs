using System.Collections.Concurrent;
using System.Text.Json;

namespace Synapz.Bot.Music;

public sealed class MusicLibrary(string directory)
{
    public const string Radio = "https://ice5.somafm.com/groovesalad-128-mp3";
    public const int MaxTracks = 50;
    private readonly ConcurrentDictionary<ulong, SemaphoreSlim> _locks = new();

    public SemaphoreSlim GuildLock(ulong guild) => _locks.GetOrAdd(guild, _ => new(1, 1));

    private string FilePath(ulong guild, ulong user) => Path.Combine(directory, $"{guild}-{user}.json");

    // Las operaciones se ejecutan bajo el mismo bloqueo que los comandos del servidor.
    public async Task<Dictionary<string, string[]>> ReadAsync(ulong guild, ulong user)
    {
        var path = FilePath(guild, user);
        if (!File.Exists(path)) return new();
        return JsonSerializer.Deserialize<Dictionary<string, string[]>>(await File.ReadAllTextAsync(path))
            ?? throw new InvalidDataException("Lista inválida");
    }

    public async Task SaveAsync(ulong guild, ulong user, string name, string[] urls)
    {
        if (urls.Length is 0 or > MaxTracks || urls.Any(url => !SongRequest.CanSave(url)))
            throw new ArgumentException("Lista inválida");

        var lists = await ReadAsync(guild, user);
        lists[name] = urls;
        Directory.CreateDirectory(directory);
        var path = FilePath(guild, user);
        await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(lists));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
