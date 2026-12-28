using ArnoA2.Protocol;

namespace ArnoA2.Meter;

public enum Connection
{
    /// <summary>No game connection seen yet.</summary>
    Waiting,
    /// <summary>Game connection found; the character is not known yet.</summary>
    Identifying,
    /// <summary>Character known.</summary>
    Live
}

/// <summary>
/// Turns the game stream into meter state. Feed it what the capture daemon sends
/// (<see cref="Opened"/>, <see cref="Data"/>, <see cref="Gap"/>, <see cref="Closed"/>);
/// read the results from its properties. Not thread-safe: call from one thread.
/// </summary>
public sealed class Engine
{
    readonly Store? store;
    readonly Dictionary<uint, FrameStream> streams = new();
    readonly Dictionary<int, int> hints = new();
    readonly Dictionary<int, string> names = new();
    // A class from the login is certain; otherwise each player's hits vote, since a few
    // skills (gear effects, theostones) turn up under every class.
    readonly Dictionary<int, PlayerClass> classes = new();
    readonly Dictionary<int, Dictionary<PlayerClass, int>> classHits = new();
    readonly Dictionary<uint, string> connections = new();
    readonly Dictionary<int, int> owners = new();
    readonly Dictionary<int, int> npcs = new();
    readonly Dictionary<int, (int Hp, int Max)> health = new();
    readonly HashSet<int> floored = new(), scarecrows = new();
    readonly Dictionary<int, Vitals> vitals = new();
    // Your shields by effect id: what each has left, and when it was last heard of.
    readonly Dictionary<int, (int Left, DateTimeOffset At)> shields = new();
    readonly Dictionary<int, long> combatPower = new();
    // Timed effects by target and casting: kept for everyone, so those cast before the toolkit
    // knows which one is you still show once it does.
    readonly Dictionary<(int Target, int Instance), (uint Effect, int Caster, TimeSpan Length, DateTimeOffset Ends)> auras = new();
    readonly Dictionary<int, HashSet<int>> powers = new();
    readonly Dictionary<int, HashSet<uint>> skills = new();
    uint? flow;
    bool dirty, namesDirty, claimed;
    DateTimeOffset clock;

    public Engine(Store? store, Settings? initial = null)
    {
        this.store = store;
        Settings = initial ?? store?.Load() ?? new Settings();
        Settings.Normalize();
        Damage.FightEnded += Archive;
    }

    public DamageMeter Damage { get; } = new();
    public IReadOnlyList<FightRecord> History => store?.LoadFights() ?? [];

    /// <summary>Deletes saved fights; what shows the history reloads.</summary>
    public void Delete(IEnumerable<string> ids)
    {
        store?.Delete(ids);
        FightsSaved++;
    }

    /// <summary>The newest fight saved, if any.</summary>
    public FightRecord? LastFight => store?.LoadLatest();

    /// <summary>Your class, from your login or your skills.</summary>
    public PlayerClass? LocalClass => LocalEntity is int you ? ClassOf(you) : null;
    /// <summary>Fights saved since the start, so the history can tell it is out of date.</summary>
    public int FightsSaved { get; private set; }
    public Settings Settings { get; }
    public int? LocalEntity { get; private set; }
    public string? Character { get; private set; }

    /// <summary>The server number from the last login, if one was seen.</summary>
    public int? Server { get; private set; }
    /// <summary>The character was recognised from game traffic without seeing its login.</summary>
    public bool Assumed { get; private set; }
    public long Frames => streams.Values.Sum(s => s.Frames);
    public long Gaps { get; private set; }

    public Connection Connection => flow == null ? Connection.Waiting : LocalEntity == null ? Connection.Identifying : Connection.Live;

    // When the game last showed the world: players, monsters, hits. Character select shows none.
    DateTimeOffset? world;

    /// <summary>In the world: your character is known, or the game showed the world in the last
    /// two minutes. Started after logging in, the toolkit can't name you until you change zone,
    /// but it can tell you're playing.</summary>
    public bool InWorld => LocalEntity != null || flow != null && world is { } seen && clock - seen < TimeSpan.FromMinutes(2);

    /// <param name="connection">What identifies the game connection, if known.</param>
    public void Opened(uint id, string? connection = null)
    {
        if (connection != null)
            connections[id] = connection;
        var stream = new FrameStream();
        stream.FrameDecoded += frame => Frame(id, frame);
        streams[id] = stream;
    }

    public void Data(uint id, ReadOnlySpan<byte> bytes, DateTimeOffset now)
    {
        if (!streams.ContainsKey(id))
            Opened(id);
        clock = now;
        streams[id].Push(bytes);
    }

    public void Gap(uint id, long lost, DateTimeOffset now)
    {
        if (streams.TryGetValue(id, out var stream))
            stream.Reset();
        if (id != flow)
            return;
        Gaps++;
        Damage.Interrupt();
    }

    public void Closed(uint id, DateTimeOffset now)
    {
        streams.Remove(id);
        if (id != flow)
            return;
        // The game connection ended (logout, crash): nothing after this is continuous.
        Gap(id, 0, now);
        Damage.Finish();
        flow = null;
        shields.Clear();
        auras.Clear();
        Session.Forget();
        Items.Forget();
        LocalEntity = null;
        world = null;
        Character = null;
        Assumed = false;
        claimed = false;
        hints.Clear();
        names.Clear();
        classes.Clear();
        classHits.Clear();
        owners.Clear();
        npcs.Clear();
        health.Clear();
        floored.Clear();
        scarecrows.Clear();
        vitals.Clear();
        combatPower.Clear();
        powers.Clear();
        skills.Clear();
    }

    /// <summary>A tally's rows with each character's name and class, where known.</summary>
    public IReadOnlyList<MeterRow> Rows(DamageMeter.Tally tally)
    {
        var owner = Owners(tally);
        return tally.Rows(LocalEntity).GroupBy(r => owner[r.Actor])
            // A fire wall, aura or spirit whose owner wasn't found isn't a player of its own.
            .Where(rows => Known(rows.Key) || !Placed(tally, rows.Select(r => r.Actor)))
            .Select(rows =>
            {
                int player = rows.Key;
                var job = ClassOf(player) ?? rows.Select(r => ClassOf(r.Actor)).FirstOrDefault(c => c != null);
                return new MeterRow(player, player == LocalEntity, rows.Sum(r => r.Damage), rows.Sum(r => r.Hits), rows.Max(r => r.Biggest), rows.Sum(r => r.Dps), rows.Sum(r => r.Share)) { Name = Named(player), Class = job, CombatPower = combatPower.TryGetValue(player, out long power) ? power : null };
            }).OrderByDescending(r => r.Damage).ThenBy(r => r.Actor).ToArray();
    }

    bool Known(int entity) => entity == LocalEntity || names.ContainsKey(entity);

    PlayerClass? ClassOf(int entity) => classes.TryGetValue(entity, out var own) ? own
        : classHits.TryGetValue(entity, out var votes) && votes.Count > 0 ? votes.MaxBy(v => v.Value).Key : null;

    // Base skills (level and specialisation dropped, ticks counted with their skill).
    static IEnumerable<uint> BaseSkills(DamageMeter.Tally tally, int actor) => tally.Skills(actor).Keys.Select(s => (s & ~GameNames.DotTicks) / 10000).Distinct();

    // Something placed or summoned uses a skill or two; a player uses more.
    static bool Placed(DamageMeter.Tally tally, IEnumerable<int> actors) => actors.SelectMany(a => BaseSkills(tally, a)).Distinct().Count() <= 2;

    /// <summary>Whose row each actor's damage goes on: its own, a summon's owner, or the one
    /// player in the fight of the class whose skill a nameless fire wall or spirit used.</summary>
    Dictionary<int, int> Owners(DamageMeter.Tally tally)
    {
        var actors = tally.Rows(LocalEntity).Select(r => r.Actor).ToArray();
        var owner = actors.ToDictionary(a => a, Player);
        var players = owner.Values.Where(Known).Distinct().ToArray();
        foreach (int actor in actors.Where(a => !Known(owner[a]) && Placed(tally, new[] { a })))
        {
            var used = tally.Skills(actor).Keys.Select(s => SummonClass(s & ~GameNames.DotTicks)).OfType<PlayerClass>().Distinct().ToArray();
            if (used.Length != 1)
                continue;
            var same = players.Where(p => ClassOf(p) == used[0]).Take(2).ToArray();
            if (same.Length == 1)
                owner[actor] = same[0];
        }

        return owner;
    }

    // Spirits' skills sit in the Spiritmaster's block outside its player ranges.
    static PlayerClass? SummonClass(uint skill) => PlayerClasses.FromSkill(skill) ?? (skill / 1_000_000 == 16 ? PlayerClass.Spiritmaster : null);

    /// <summary>Called regularly to notice a fight has ended.</summary>
    public void Tick(DateTimeOffset now) => Damage.Tick(now, TimeSpan.FromSeconds(Settings.MeterQuietSeconds));

    /// <summary>What took the most damage in a tally.</summary>
    public string TargetName(DamageMeter.Tally tally) => tally.MainTarget is { } target && npcs.TryGetValue(target, out int code) && GameNames.FindNpc(code) is { } npc ? npc.Name : "";

    /// <summary>A tally as a finished fight: players, then each player's skills.</summary>
    public FightRecord Snapshot(DamageMeter.Tally tally, bool boss)
    {
        var owners = Owners(tally);
        var players = Rows(tally).Select(row =>
        {
            var members = owners.Where(o => o.Value == row.Actor).Select(o => o.Key);
            var skills = members.SelectMany(tally.Skills).GroupBy(s => GameNames.Skill(s.Key))
                .Select(s => new FightSkill(s.Key, s.Sum(x => x.Value.Damage), s.Sum(x => x.Value.Hits), s.Sum(x => x.Value.Crits), s.Max(x => x.Value.Biggest)))
                .OrderByDescending(s => s.Damage).ToArray();
            var timeline = new List<long>();
            foreach (var member in members)
            {
                var own = tally.Timeline(member);
                for (int i = 0; i < own.Count; i++)
                {
                    if (i == timeline.Count)
                        timeline.Add(0);
                    timeline[i] += own[i];
                }
            }

            return new FightPlayer(row.Actor, row.Name, row.Class, row.You, row.Damage, row.Hits, row.Biggest, row.Dps, row.Share, skills, row.CombatPower, timeline);
        }).ToArray();
        var start = tally.Start ?? clock;
        return new FightRecord($"{(boss ? "boss" : "other")}-{start:yyyyMMdd-HHmmss-fff}", start, tally.Seconds, TargetName(tally), boss, false, tally.Damage, players);
    }

    void Archive(DamageMeter.Tally fight)
    {
        var tally = fight.HasBoss ? fight.Bosses : fight;
        if (tally.Seconds < 3)
            return;
        try
        {
            store?.Save(Snapshot(tally, fight.HasBoss) with { Killed = tally.MainTarget is { } target && fight.Deaths.Contains(target) });
            FightsSaved++;
        }
        catch (IOException)
        {
            // a full disk costs one history entry, not the meter
        }
    }

    // Recognised without a login, you still go by the name you last logged in with.
    string? Named(int entity) => names.GetValueOrDefault(entity) ?? (entity == LocalEntity ? Settings.Character : null);

    // Who a summon's damage belongs to: the owner its spawn named, or else one that shares
    // its power and uses at least three times its skills (a summon has a skill or two).
    int Player(int actor)
    {
        for (int steps = 0; steps < 8 && owners.TryGetValue(actor, out int owner); steps++)
            actor = owner;
        if (actor == LocalEntity || names.ContainsKey(actor) || !powers.TryGetValue(actor, out var own))
            return actor;
        int used = skills[actor].Count;
        var likely = powers.Where(p => p.Key != actor && !owners.ContainsKey(p.Key) && p.Value.Overlaps(own) && skills[p.Key].Count >= 3 * used).Select(p => p.Key).Take(2).ToArray();
        return likely.Length == 1 ? likely[0] : actor;
    }

    void Frame(uint id, Frame frame)
    {
        var message = MessageDecoder.Decode(frame);
        // The game connection is the one that carries game messages; follow the newest.
        if (message != null && (flow != id && message is CharacterIdentity or ZoneEntered || flow == null))
        {
            if (flow != null && flow != id)
                Gap(flow.Value, 0, clock);
            flow = id;
            Restore(id);
        }

        if (id != flow)
            return;
        foreach (var (entity, hp) in MessageDecoder.Healths(frame))
            Health(entity, hp, null);
        switch (message)
        {
            case CharacterIdentity identity:
                // Another character's bag has other totals.
                if (Character != null && Character != identity.Name)
                {
                    Session.Forget();
                    Items.Forget();
                }

                (LocalEntity, Character, Assumed, claimed) = (identity.Entity, identity.Name, false, false);
                Server = identity.Server;
                hints.Clear();
                namesDirty |= names.GetValueOrDefault(identity.Entity) != identity.Name;
                names[identity.Entity] = identity.Name;
                if (Settings.Character != identity.Name)
                {
                    Settings.Character = identity.Name;
                    dirty = true;
                }

                if (identity.Class is { } job)
                    classes[identity.Entity] = job;
                Powered(identity.Entity, identity.Power);
                break;
            case PlayerSeen player:
                world = clock;
                Named(player.Entity, player.Name);
                Powered(player.Entity, player.Power);
                break;
            case OwnerNamed owner:
                Named(owner.Owner, owner.Name);
                break;
            case NpcAppeared npc:
                world = clock;
                npcs[npc.Entity] = npc.Npc;
                health.Remove(npc.Entity);
                if (npc is { Hp: int hp, MaxHp: int max })
                    health[npc.Entity] = (hp, max);
                break;
            case EntityHealth update:
                Health(update.Entity, update.Hp, update.MaxHp);
                break;
            case EntityRemoved { Died: true } died:
                Damage.Died(died.Entity);
                floored.Remove(died.Entity);
                if (health.TryGetValue(died.Entity, out var last))
                    health[died.Entity] = (0, last.Max);
                break;
            case SummonSeen summon:
                owners[summon.Entity] = summon.Owner;
                break;
            case SkillHits skill:
                world = clock;
                foreach (var hit in skill.Hits)
                {
                    if (hit.Dot)
                    {
                        if (GameNames.IsDot(hit.Skill))
                            Damage.Hit(hit.Actor, hit.Damage, clock, TimeSpan.FromSeconds(Settings.MeterQuietSeconds), hit.Target, hit.Skill | GameNames.DotTicks, false, IsBoss(hit.Target));
                        continue;
                    }

                    Noted(hit);
                    if (hit.Actor == LocalEntity)
                        ActiveAt = clock;
                    Damage.Hit(hit.Actor, hit.Damage, clock, TimeSpan.FromSeconds(Settings.MeterQuietSeconds), hit.Target, hit.Skill, hit.Crit, IsBoss(hit.Target));
                    if (PlayerClasses.FromSkill(hit.Skill) is { } used)
                    {
                        var votes = classHits.TryGetValue(hit.Actor, out var known) ? known : classHits[hit.Actor] = new();
                        votes[used] = votes.GetValueOrDefault(used) + 1;
                    }
                }

                break;
            case ShieldChanged shield when shield.Target == LocalEntity && GameNames.IsShield(shield.Skill):
                if (shield.Remaining > 0)
                    shields[shield.Effect] = (shield.Remaining, clock);
                else
                    shields.Remove(shield.Effect);
                break;
            case BagChanged bag:
                foreach (var slot in bag.Slots)
                {
                    Session.Saw(slot.Item, slot.Count);
                    Items.Saw(slot, clock);
                }

                break;
            case RankPoints rank:
                Session.Saw(SessionGains.RankPoints, rank.Total);
                break;
            case EffectsEnded ended:
                foreach (int effect in ended.Effects)
                {
                    if (ended.Target == LocalEntity)
                        shields.Remove(effect);
                    auras.Remove((ended.Target, effect));
                }

                break;
            case EffectCast { Length: { } length } cast when length >= MinAura:
                if (auras.Count >= 4000)
                    foreach (var gone in auras.Where(a => a.Value.Ends <= clock).Select(a => a.Key).ToList())
                        auras.Remove(gone);
                if (auras.Count < 4000 || cast.Target == LocalEntity)
                    auras[(cast.Target, cast.Instance)] = (cast.Effect, cast.Caster, length, clock + length);
                break;
            case SelfHint hint:
                if (!hint.Anyone)
                    Hint(hint.Entity);
                if (hint is not { Hp: null, Mana: null, Stamina: null, MaxHp: null, MaxMana: null })
                    Vital(hint);
                break;
        }
    }

    // A reading over the known maximum raises it, as A2Tools DPS Meter does, except one far
    // above it, which is a misread. World bosses give no live HP until under 100 million.
    void Health(int entity, int hp, int? max)
    {
        var known = health.GetValueOrDefault(entity);
        if (max == null && hp > Math.Max(known.Max, 100_000_000))
            return;
        int top = max ?? Math.Max(known.Max, hp);
        health[entity] = (Math.Min(hp, top), top);
        // A training dummy stops at 1 HP and fills up again; that tells one whose spawn was missed.
        if (hp == 1)
            floored.Add(entity);
        else if (hp > 1 && floored.Contains(entity))
            scarecrows.Add(entity);
    }

    // The game sends only the new value, so a bar's maximum is the highest value seen.
    // The game sends the maximums when they change (a buff, a level); until then the highest
    // value seen stands in.
    void Vital(SelfHint hint)
    {
        var known = vitals.GetValueOrDefault(hint.Entity) ?? new Vitals(null, 0, null, 0);
        if (hint.Entity == LocalEntity && (hint.Hp < known.Hp || hint.Mana < known.Mana || hint.Stamina < known.Stamina))
            ActiveAt = clock;
        if (hint.MaxHp is long maxHp)
            known = known with { MaxHp = maxHp, HpSent = true };
        if (hint.MaxMana is int maxMana)
            known = known with { MaxMana = maxMana, ManaSent = true };
        if (hint.Hp is long hp)
            known = known with { Hp = hp, MaxHp = known.HpSent ? known.MaxHp : Math.Max(known.MaxHp, hp) };
        if (hint.Mana is int mana)
            known = known with { Mana = mana, MaxMana = known.ManaSent ? known.MaxMana : Math.Max(known.MaxMana, mana) };
        if (hint.Stamina is int stamina)
            known = known with { Stamina = stamina, MaxStamina = Math.Max(known.MaxStamina, stamina) };
        vitals[hint.Entity] = known;
    }

    /// <summary>Currencies earned this session.</summary>
    public SessionGains Session { get; } = new(DateTimeOffset.UtcNow);
    public ItemLog Items { get; } = new();

    /// <summary>When you last did something the game tells of: a hit, or HP, mana or stamina
    /// going down. Moving alone isn't sent back, so it doesn't count.</summary>
    public DateTimeOffset? ActiveAt { get; private set; }

    /// <summary>Your own HP, mana and stamina, once the game has sent any of them, and your shields.</summary>
    public Vitals? Own()
    {
        if (LocalEntity is not int self || vitals.GetValueOrDefault(self) is not { } own)
            return null;
        // Each shield's end is sent; one missed (a lost packet) is dropped after a while.
        foreach (var (effect, shield) in shields.Where(s => clock - s.Value.At > ShieldLimit).ToList())
            shields.Remove(effect);
        return own with { Shield = shields.Values.Sum(s => (long)s.Left) };
    }

    static readonly TimeSpan ShieldLimit = TimeSpan.FromSeconds(30);

    /// <summary>Effects shorter than this are left out: they'd only flicker.</summary>
    public static readonly TimeSpan MinAura = TimeSpan.FromSeconds(2);

    /// <summary>The timed buffs and debuffs on you now, one per effect (the latest casting), debuffs
    /// first, then buffs, each by time left. Those that ran out are dropped even when their end wasn't sent.</summary>
    public IReadOnlyList<Aura> Auras()
    {
        foreach (var gone in auras.Where(a => a.Value.Ends <= clock).Select(a => a.Key).ToList())
            auras.Remove(gone);
        if (LocalEntity is not int self)
            return Array.Empty<Aura>();
        return auras.Where(a => a.Key.Target == self)
            .Select(a => new Aura(a.Key.Instance, a.Value.Effect, a.Value.Caster, a.Value.Caster == self ? AuraSource.You : npcs.ContainsKey(a.Value.Caster) ? AuraSource.Enemy : AuraSource.Ally,
                CasterName(a.Value.Caster), a.Value.Length, a.Value.Ends))
            .GroupBy(a => a.Effect).Select(g => g.MaxBy(a => a.Ends)!)
            .OrderBy(a => a.Source == AuraSource.Enemy ? 0 : 1).ThenBy(a => a.Ends).ToList();
    }

    string CasterName(int caster) => npcs.TryGetValue(caster, out int code) ? GameNames.FindNpc(code)?.Name ?? "An enemy" : names.GetValueOrDefault(caster) ?? "";

    /// <summary>The boss or training dummy taking the most damage in this fight, once its HP
    /// is known.</summary>
    public TargetHealth? Target()
    {
        var fight = Damage.Fight;
        if ((fight.HasBoss ? fight.Bosses.MainTarget : fight.MainTarget) is not int target || !health.TryGetValue(target, out var hp) || hp.Max <= 0)
            return null;
        string? name = npcs.TryGetValue(target, out int code) ? GameNames.FindNpc(code) is { Kind: NpcKind.Boss or NpcKind.Dummy } npc ? npc.Name : null
            : scarecrows.Contains(target) ? "Training Scarecrow" : null;
        return name == null ? null : new TargetHealth(name, hp.Hp, hp.Max);
    }

    bool IsBoss(int target) => npcs.TryGetValue(target, out int code) && GameNames.FindNpc(code)?.Kind == NpcKind.Boss;

    void Powered(int entity, long? power)
    {
        if (power is not { } known || combatPower.GetValueOrDefault(entity) == known)
            return;
        combatPower[entity] = known;
        namesDirty = true;
    }

    void Noted(SkillHit hit)
    {
        if (hit.Power is < 1000 or > 200_000)
            return;
        if (!powers.TryGetValue(hit.Actor, out var known))
            (powers[hit.Actor], skills[hit.Actor]) = (known = new(), new());
        // Buffs change power, but only to a handful of values.
        if (known.Count < 16)
            known.Add(hit.Power);
        skills[hit.Actor].Add(hit.Skill);
    }

    // The meter restarted on a connection it already knew: players in view are not sent again.
    void Restore(uint id)
    {
        if (!connections.TryGetValue(id, out string? connection) || store?.LoadNames() is not { } saved || saved.Connection != connection)
            return;
        foreach (var (entity, name) in saved.Names)
            Named(entity, name);
        foreach (var (entity, power) in saved.CombatPower)
            combatPower[entity] = power;
        if (saved.Self is { } self)
            (LocalEntity, claimed) = (self, true);
    }

    /// <summary>You said which row is yours: the game names you only at login, and in a
    /// crowd nothing else tells you apart. A login overrides this.</summary>
    public void Claim(int entity)
    {
        (LocalEntity, Assumed, claimed) = (entity, false, true);
        if (names.TryGetValue(entity, out string? name) && name != Settings.Character)
        {
            Settings.Character = name;
            dirty = true;
        }

        Character = Named(entity);
        namesDirty = true;
    }

    void Named(int entity, string name)
    {
        namesDirty |= names.GetValueOrDefault(entity) != name;
        // Ids are reused: a new name means a new character.
        if (names.TryGetValue(entity, out string? known) && known != name)
        {
            classes.Remove(entity);
            classHits.Remove(entity);
            combatPower.Remove(entity);
            powers.Remove(entity);
            skills.Remove(entity);
        }

        names[entity] = name;
        owners.Remove(entity);
        if (name == Settings.Character)
            (LocalEntity, Character, Assumed) = (entity, name, false);
    }

    // Stat updates and a few other frames name the player's own entity far more often than
    // any other. A clear leader identifies the player when the login was missed.
    void Hint(int entity)
    {
        if (Character != null || claimed)
            return;
        hints[entity] = hints.GetValueOrDefault(entity) + 1;
        int total = hints.Values.Sum();
        // Only you are sent your mana and stamina, so a few are enough; standing still, the game
        // sends one every several seconds.
        if (total < 4)
            return;
        var ranked = hints.OrderByDescending(h => h.Value).Take(2).ToArray();
        if (ranked[0].Value >= 4 && ranked[0].Value >= 3 * (ranked.Length > 1 ? ranked[1].Value : 0))
            (LocalEntity, Assumed) = (ranked[0].Key, true);
        if (total >= 400)
            hints.Clear();
    }

    public void ChangeSettings(Action<Settings> change)
    {
        change(Settings);
        Settings.Normalize();
        foreach (var (entity, name) in names)
            if (name == Settings.Character)
                (LocalEntity, Character, Assumed) = (entity, name, false);
        dirty = true;
    }

    public bool SaveIfChanged()
    {
        if (namesDirty && flow is uint id && connections.TryGetValue(id, out string? connection))
        {
            store?.Save(new SavedNames { Connection = connection, Names = new(names), CombatPower = new(combatPower), Self = claimed ? LocalEntity : null });
            namesDirty = false;
        }

        if (!dirty)
            return false;
        store?.Save(Settings);
        dirty = false;
        return true;
    }
}

public enum AuraSource { You, Ally, Enemy }

/// <summary>A timed effect on you: who cast it, how long it lasts, and its name from the toolkit's
/// list of the game's effects.</summary>
public sealed record Aura(int Instance, uint Effect, int Caster, AuraSource Source, string CasterName, TimeSpan Length, DateTimeOffset Ends)
{
    /// <summary>Its name in the game, when the toolkit's list has it.</summary>
    public string? Name => GameNames.Effect(Effect)?.Name;
    /// <summary>What it does, in the game's words.</summary>
    public string? Summary => GameNames.Effect(Effect)?.Summary;

    public TimeSpan Left(DateTimeOffset now) => Ends - now > TimeSpan.Zero ? Ends - now : TimeSpan.Zero;
}
