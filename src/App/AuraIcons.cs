using Avalonia.Media.Imaging;

namespace ArnoA2.App;

/// <summary>
/// The toolkit's own icons for buffs and debuffs. Each effect gets one from its name and what it
/// does (<see cref="Guess"/>), and you can pick another on the HP and Mana page; a key is
/// <c>buffs/gold/food</c> or <c>debuffs/bleed</c>. Gold is for scrolls, food and potions, cyan your own skills, green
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

    /// <summary>The icon an effect gets without being picked: chosen from its name and what it
    /// does. Red for an enemy's; gold for scrolls, food and potions; cyan your own; green someone
    /// else's. Null when nothing in its words says what it is.</summary>
    public static string? Guess(string? name, string? summary, ArnoA2.Meter.AuraSource source)
    {
        if (name == null)
            return null;
        string words = (name + " " + summary).ToLowerInvariant();
        bool Has(params string[] any) => any.Any(words.Contains);
        if (source == ArnoA2.Meter.AuraSource.Enemy)
        {
            string? debuff = Has("bleed") ? "bleed" : Has("poison") ? "poison" : Has("burn", "fire", "flame") ? "burn"
                : Has("freez", "frost", "ice") ? "freeze" : Has("stun") ? "stun" : Has("bind", "root", "immobil", "snare") ? "root"
                : Has("slow") ? "slow" : Has("silenc") ? "silence" : Has("blind") ? "blind" : Has("sleep") ? "sleep"
                : Has("defense", "defence", "tolerance", "armor") && Has("decrease", "reduc", "lower") ? "defence-down"
                : Has("decrease", "reduc", "weaken", "lower") ? "attack-down" : null;
            return debuff == null ? null : "debuffs/" + debuff;
        }

        string colour = Has("scroll", "potion", "elixir", "food", "dish", "meal", "candy", "drink") ? "gold" : source == ArnoA2.Meter.AuraSource.You ? "cyan" : "green";
        // Potions, elixirs and food by name; otherwise what the description mentions first.
        string? buff = Has("potion") ? "potion" : Has("elixir") ? "elixir" : Has("food", "dish", "meal") ? "food" : null;
        if (buff == null)
        {
            (string[] Words, string Icon)[] kinds =
            {
                (new[] { "move speed", "movement speed" }, "run-speed"), (new[] { "combat speed", "attack speed" }, "attack-speed"), (new[] { "casting speed", "cast speed" }, "cast-speed"),
                (new[] { "critical" }, "crit"), (new[] { "heal", "max hp", "recovery", "regenerat" }, "hp-up"), (new[] { " mp", "mana" }, "mana-up"),
                (new[] { "exp gain", "exp acquisition", "experience gain", "exp +", " exp " }, "exp-up"), (new[] { "damage boost", "attack", "damage" }, "attack-up"),
                (new[] { "defense", "defence", "tolerance", "resist", "immun", "absorb", "shield", "prevents" }, "defence-up")
            };
            string what = (summary ?? "").ToLowerInvariant() + " " + name.ToLowerInvariant();
            int best = int.MaxValue;
            foreach (var (keys, icon) in kinds)
                foreach (string key in keys)
                    if (what.IndexOf(key, StringComparison.Ordinal) is >= 0 and var at && at < best)
                        (best, buff) = (at, icon);
        }

        return buff == null ? null : $"buffs/{colour}/{buff}";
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
