using Avalonia.Media.Imaging;

namespace ArnoA2.App;

/// <summary>
/// The toolkit's own icons for buffs and debuffs. The game sends no names for its effects, so
/// you pick one for each effect on the HP and Mana page; a key is <c>buffs/gold/food</c> or
/// <c>debuffs/bleed</c>. Gold is for scrolls, food and potions, cyan your own skills, green
/// someone else's, red an enemy's.
/// </summary>
public static class AuraIcons
{
    public static readonly string[] Colours = { "gold", "cyan", "green" };
    public static readonly string[] Buffs = { "attack-up", "attack-speed", "crit", "cast-speed", "run-speed", "defence-up", "hp-up", "mana-up", "exp-up", "food", "potion", "elixir" };
    public static readonly string[] Debuffs = { "bleed", "poison", "burn", "freeze", "stun", "root", "slow", "silence", "blind", "sleep", "attack-down", "defence-down" };

    /// <summary>Every icon key, debuffs first when an enemy cast it.</summary>
    public static IEnumerable<string> All(bool enemy)
    {
        var buffs = Colours.SelectMany(c => Buffs.Select(b => $"buffs/{c}/{b}"));
        var debuffs = Debuffs.Select(d => "debuffs/" + d);
        return enemy ? debuffs.Concat(buffs) : buffs.Concat(debuffs);
    }

    /// <summary>The words for an icon: "Attack up" for <c>buffs/gold/attack-up</c>.</summary>
    public static string Words(string key)
    {
        string name = key[(key.LastIndexOf('/') + 1)..].Replace('-', ' ');
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>The icon picked for an effect. A buff that's renewed can come back as a close id
    /// (the last two digits change), so one picked for its family counts too.</summary>
    public static string? For(IReadOnlyDictionary<string, string> picks, uint effect)
    {
        if (picks.TryGetValue(effect.ToString(), out var exact))
            return exact;
        uint family = effect / 100;
        foreach (var (id, key) in picks)
            if (uint.TryParse(id, out uint other) && other / 100 == family)
                return key;
        return null;
    }

    static readonly Dictionary<string, Bitmap?> loaded = new();

    public static Bitmap? Picture(string key)
    {
        if (!loaded.TryGetValue(key, out var bitmap))
        {
            string path = Path.Combine(AppContext.BaseDirectory, "auras", key + ".png");
            loaded[key] = bitmap = File.Exists(path) ? new Bitmap(path) : null;
        }

        return bitmap;
    }
}
