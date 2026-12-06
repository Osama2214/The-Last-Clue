namespace LastClue.Web.Avatars;

public interface IAvatarService
{
    /// <summary>The pictures a player can choose from, by key (the file name without ".webp").</summary>
    IReadOnlyList<string> Keys { get; }

    bool IsKey(string? key);

    string? GetUrl(string seed);
}

/// <summary>
/// The pictures in wwwroot/img/avatars. A player's avatar seed is either the key of the picture they
/// chose, or (until they choose) the random seed they were given at sign-up, which always maps to the
/// same picture.
/// </summary>
internal sealed class LocalAvatarService : IAvatarService
{
    private readonly string[] keys;

    public LocalAvatarService(IWebHostEnvironment environment)
    {
        var folder = Path.Combine(environment.WebRootPath ?? string.Empty, "img", "avatars");
        keys = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.webp").Select(Path.GetFileNameWithoutExtension).OfType<string>().Order(StringComparer.Ordinal).ToArray()
            : [];
    }

    public IReadOnlyList<string> Keys => keys;

    public bool IsKey(string? key) => key is not null && Array.IndexOf(keys, key) >= 0;

    public string? GetUrl(string seed)
    {
        if (IsKey(seed)) return Url(seed);
        if (keys.Length == 0 || !Guid.TryParseExact(seed, "N", out var parsed)) return null;
        var index = BitConverter.ToUInt32(parsed.ToByteArray(), 0) % (uint)keys.Length;
        return Url(keys[index]);
    }

    private static string Url(string key) => "/img/avatars/" + key + ".webp";
}
