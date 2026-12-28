using System.Reflection;

namespace ArnoA2.Meter;

public enum NpcKind
{
    Other,
    Boss,
    Dummy
}

public sealed record Npc(string Name, NpcKind Kind);

/// <summary>A boss's or training dummy's HP.</summary>
public sealed record TargetHealth(string Name, int Hp, int MaxHp)
{
    public double Share => MaxHp > 0 ? Math.Clamp((double)Hp / MaxHp, 0, 1) : 0;
}

/// <summary>Your own HP, mana and stamina. A maximum the game hasn't sent yet is the highest
/// value seen; HpSent and ManaSent say the game's own is known. Shield is what your shields
/// have left to absorb, all added up.</summary>
public sealed record Vitals(long? Hp, long MaxHp, int? Mana, int MaxMana, int? Stamina = null, int MaxStamina = 0, bool HpSent = false, bool ManaSent = false, long Shield = 0)
{
    public double ShieldShare => MaxHp > 0 ? Math.Clamp((double)Shield / MaxHp, 0, 1) : 0;
    public double HpShare => Hp is long hp && MaxHp > 0 ? Math.Clamp((double)hp / MaxHp, 0, 1) : 0;
    public double ManaShare => Mana is int mana && MaxMana > 0 ? Math.Clamp((double)mana / MaxMana, 0, 1) : 0;
    public double StaminaShare => Stamina is int stamina && MaxStamina > 0 ? Math.Clamp((double)stamina / MaxStamina, 0, 1) : 0;
}

/// <summary>NPC and skill names from the game's tables. A skill has an id for each level
/// and specialisation, all under one name.</summary>
public static class GameNames
{
    static readonly Lazy<Dictionary<int, Npc>> Npcs = new(() => Read("npcs.tsv").ToDictionary(f => int.Parse(f[0]), f => new Npc(f[2], f[1] switch
    {
        "b" => NpcKind.Boss,
        "d" => NpcKind.Dummy,
        _ => NpcKind.Other
    })));

    static readonly Lazy<Dictionary<uint, string>> Skills = new(() => Read("skills.tsv").ToDictionary(f => uint.Parse(f[0]), f => f[1]));

    static readonly Lazy<HashSet<uint>> Dots = new(() => Read("dots.tsv").Where(f => f[0].Length > 0).Select(f => uint.Parse(f[0])).ToHashSet());

    /// <summary>Marks a skill's ticks of damage over time, so they tally apart from its hits.</summary>
    public const uint DotTicks = 0x8000_0000;

    public static Npc? FindNpc(int code) => Npcs.Value.GetValueOrDefault(code);

    static readonly Lazy<Dictionary<uint, (string Name, string Summary)>> Effects = new(() => Read("effects.tsv").ToDictionary(f => uint.Parse(f[0]), f => (f[1], f.Length > 2 ? f[2] : "")));

    /// <summary>A buff or debuff's name and what it does, from the game's own text; an id that
    /// isn't listed goes to the nearest one before it in its family (the last two digits).</summary>
    public static (string Name, string Summary)? Effect(uint effect)
    {
        if (Effects.Value.TryGetValue(effect, out var found))
            return found;
        for (uint id = effect - 1; id >= effect - effect % 100 && id > 0; id--)
            if (Effects.Value.TryGetValue(id, out found))
                return found;
        return null;
    }

    // Skills (base ids, last four digits zeroed) whose absorbing effect is a shield, as the
    // game's blue HP bar shows it; others, such as Recuperation, are heals that drain in ticks.
    static readonly HashSet<uint> Shields = new() { 12320000 /* Nezekan's Shield */, 18730000 /* Protection Circle */ };

    /// <summary>Whether a skill's absorbing effect is a shield.</summary>
    public static bool IsShield(uint skill) => Shields.Contains(skill - skill % 10000);

    /// <summary>Whether a skill's ticks are damage over time, from A2Tools DPS Meter's list.</summary>
    public static bool IsDot(uint skill) => Dots.Value.Contains(skill);

    /// <summary>An id missing from the table falls back as A2Tools DPS Meter does: a Theostone
    /// proc comes with its table id cut short (3000017 for 30000171), and any other id goes to its
    /// base skill, the id with its last four digits zeroed.</summary>
    public static string Skill(uint skill) => (skill & DotTicks) != 0 ? Skill(skill & ~DotTicks) + " - DOT" : Skills.Value.GetValueOrDefault(skill)
        ?? (skill is >= 3_000_000 and <= 3_099_999 ? Skills.Value.GetValueOrDefault(skill * 10 + 1) : null)
        ?? Skills.Value.GetValueOrDefault(skill - skill % 10000) ?? "Skill " + skill;

    static IEnumerable<string[]> Read(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException(name + " is missing");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
            yield return line.Split('\t');
    }
}
