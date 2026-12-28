using System.Text.Json;
using ArnoA2.Protocol;

namespace ArnoA2.App;

/// <summary>One character you've played, as the toolkit saw it in game, plus what the official
/// site said the last time it was looked up.</summary>
public sealed class CharacterEntry
{
    public string Name { get; set; } = "";
    public int? Server { get; set; }
    public string? ServerName { get; set; }
    public PlayerClass? Class { get; set; }
    public int? Level { get; set; }
    public long? Power { get; set; }
    /// <summary>Kinah and Abyss Points in the bag, as last seen.</summary>
    public long? Kinah { get; set; }
    public long? Abyss { get; set; }
    public double PlayedSeconds { get; set; }
    /// <summary>Time played on <see cref="Day"/>, this PC's date.</summary>
    public double TodaySeconds { get; set; }
    public DateOnly Day { get; set; }
    public DateTimeOffset LastSeen { get; set; }
}

/// <summary>Every character you've played while the toolkit was running, kept in characters.json.</summary>
public sealed class CharacterBook
{
    public List<CharacterEntry> Entries { get; set; } = new();

    static string File(string folder) => Path.Combine(folder, "characters.json");

    public static CharacterBook Load(string folder)
    {
        try
        {
            return System.IO.File.Exists(File(folder)) ? JsonSerializer.Deserialize<CharacterBook>(System.IO.File.ReadAllText(File(folder))) ?? new() : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new();
        }
    }

    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        System.IO.File.WriteAllText(File(folder), JsonSerializer.Serialize(this));
    }

    public CharacterEntry Get(string name, int? server)
    {
        var entry = Entries.FirstOrDefault(e => e.Name == name && (e.Server == server || e.Server == null || server == null));
        if (entry == null)
            Entries.Add(entry = new CharacterEntry { Name = name, Server = server });
        entry.Server ??= server;
        return entry;
    }

    /// <summary>Counts <paramref name="step"/> of play for the character you're on and keeps what
    /// the game has told of it. Today's time starts over on a new day.</summary>
    public CharacterEntry Played(string name, int? server, PlayerClass? job, long? kinah, long? abyss, DateTimeOffset now, TimeSpan step)
    {
        var entry = Get(name, server);
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        if (entry.Day != today)
            (entry.Day, entry.TodaySeconds) = (today, 0);
        entry.PlayedSeconds += step.TotalSeconds;
        entry.TodaySeconds += step.TotalSeconds;
        entry.Class = job ?? entry.Class;
        entry.Kinah = kinah ?? entry.Kinah;
        entry.Abyss = abyss ?? entry.Abyss;
        entry.LastSeen = now;
        return entry;
    }

    /// <summary>Most recently played first.</summary>
    public IReadOnlyList<CharacterEntry> Recent => Entries.OrderByDescending(e => e.LastSeen).ToList();
}
