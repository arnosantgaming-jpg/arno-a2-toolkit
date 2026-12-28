using System.Text;
using ArnoA2.Meter;
using ArnoA2.Protocol;

// Synthetic meter checks (no account data).
int checks = 0;
void Check(bool ok, string what)
{
    checks++;
    if (!ok)
        throw new Exception("FAILED: " + what);
}

var t0 = DateTimeOffset.Parse("2026-10-24T12:00:00Z");

// --- Damage meter --------------------------------------------------------------------
{
    var quiet = TimeSpan.FromSeconds(8);
    var m = new DamageMeter();
    m.Hit(1, 300, t0, quiet);
    Check(m.Fight.Rows(1)[0] is { You: true, Dps: 300 }, "a lone hit counts as one second, not an enormous rate");
    m.Hit(2, 100, t0.AddSeconds(2), quiet);
    m.Hit(1, 300, t0.AddSeconds(4), quiet);
    var rows = m.Fight.Rows(1);
    Check(rows.Select(r => r.Actor).SequenceEqual(new[] { 1, 2 }) && m.Fight.Seconds == 4 && rows[0] is { Damage: 600, Hits: 2, Biggest: 300, Dps: 150, Share: 600d / 700 } && !rows[1].You, "ranked by damage over the fight's length");
    m.Hit(1, 50, t0.AddSeconds(30), quiet);
    Check(m.Fight.Damage == 50 && m.Fight.Seconds == 0, "a quiet spell starts a new fight");
    Check(m.Session.Damage == 750 && m.Session.Seconds == 4, "the session adds fights up and leaves out the wait between them");
    m.Hit(1, 1, t0.AddSeconds(29), quiet);
    Check(m.Fight.Seconds == 0 && m.Fight.Damage == 51, "a hit stamped out of order adds no time");
    m.Interrupt();
    Check(m.Fight.Incomplete && m.Session.Incomplete, "a gap marks the meter incomplete");
    m.Hit(1, 1, t0.AddMinutes(5), quiet);
    Check(!m.Fight.Incomplete && m.Session.Incomplete, "the next fight is whole again, the session is not");
    m.Reset();
    Check(m.Fight.Empty && m.Session.Empty && !m.Session.Incomplete, "reset clears both");
    m.Interrupt();
    Check(!m.Fight.Incomplete, "an empty meter stays complete");
}

// --- Engine ----------------------------------------------------------------------------
{
    byte[] Frame(byte op, byte family, byte[] body) => Cat(Var(body.Length + 6), new[] { op, family }, body);
    var name = Encoding.UTF8.GetBytes("Tester");
    var identity = Frame(0x33, 0x36, Cat(Var(4242), I32(0), new byte[] { 7, (byte)name.Length }, name, new byte[2], new byte[8]));
    var hit = Frame(0x04, 0x38, Cat(Var(777), Var(4), Var(0), Var(4242), BitConverter.GetBytes(12_000_000u), new byte[] { 0x92 }, Var(1), new byte[8], Var(15_000), Var(500), Var(1)));

    var e = new Engine(store: null, new Settings());
    Check(e.Connection == Connection.Waiting, "waiting before any traffic");
    e.Data(1, hit, t0);
    Check(e.Connection == Connection.Identifying && e.Damage.Fight.Rows(e.LocalEntity) is [{ Actor: 4242, Damage: 500, You: false }], "hits count before the character is known");
    e.Data(1, identity, t0);
    Check(e.Connection == Connection.Live && e.Character == "Tester" && e.Damage.Fight.Rows(e.LocalEntity)[0].You, "the row becomes yours once the character is known");
    e.Gap(1, 100, t0.AddSeconds(1));
    Check(e.Damage.Session.Incomplete && e.Gaps == 1, "a capture gap reaches the meter");

    var seen = new Engine(store: null, new Settings());
    byte[] Spawn(int entity, string who) { var n = Encoding.UTF8.GetBytes(who); return Frame(0x45, 0x36, Cat(Var(entity), I32(0), new byte[] { 7, (byte)n.Length }, n, new byte[9])); }
    byte[] Hit(int actor, uint skill) => Frame(0x04, 0x38, Cat(Var(777), Var(4), Var(0), Var(actor), BitConverter.GetBytes(skill), new byte[] { 5 }, Var(1), new byte[8], Var(15_000), Var(500), Var(1)));
    seen.Data(1, Cat(Spawn(5151, "Other"), Hit(5151, 14_010_000), Hit(5151, 14_020_000), Hit(5151, 11_340_028), Hit(6000, 13_010_000), Hit(6000, 13_020_000), Hit(6000, 13_030_000), Hit(6001, 12_000_000)), t0);
    var named = seen.Rows(seen.Damage.Fight);
    Check(named.Single(r => r.Actor == 5151) is { Name: "Other", Class: PlayerClass.Ranger }, "name from the spawn, class from the skills, not from Predation");
    Check(named.Single(r => r.Actor == 6000) is { Name: null, Class: PlayerClass.Assassin }, "a nameless player keeps a row with the class its skills show");
    Check(named.All(r => r.Actor != 6001), "something nameless with a single skill is not listed");

    // A class needs most of the hits: one stray skill from another class doesn't change it.
    seen.Data(1, Cat(Hit(5151, 14_030_000), Hit(5151, 11_010_000)), t0);
    Check(seen.Rows(seen.Damage.Fight).Single(r => r.Actor == 5151).Class == PlayerClass.Ranger, "one Gladiator skill doesn't make a Ranger a Gladiator");

    // A nameless fire wall goes to the one Sorcerer in the fight.
    var walls = new Engine(store: null, new Settings());
    walls.Data(1, Cat(Spawn(7000, "Caster"), Hit(7000, 15_010_000), Hit(7000, 15_020_000), Hit(7000, 15_030_000), Hit(7500, 15_040_000), Hit(7500, 15_040_000)), t0);
    Check(walls.Rows(walls.Damage.Fight) is [{ Actor: 7000, Name: "Caster", Class: PlayerClass.Sorcerer, Hits: 5 }], "a nameless fire wall's damage goes to its Sorcerer");
    walls.Data(1, Cat(Spawn(7100, "Second"), Hit(7100, 15_010_000), Hit(7100, 15_020_000), Hit(7100, 15_030_000), Hit(7600, 15_040_000)), t0);
    Check(walls.Rows(walls.Damage.Fight).All(r => r.Name != null), "with two Sorcerers, an unclaimed fire wall is left out rather than guessed");
    seen.Data(1, Spawn(5151, "Newcomer"), t0);
    Check(seen.Rows(seen.Damage.Fight).Single(r => r.Actor == 5151) is { Name: "Newcomer", Class: null }, "a reused id does not keep the old character's class");
    var late = new Engine(store: null, new Settings { Character = "Hero" });
    Check(!late.InWorld, "not in the world before any game traffic");
    late.Data(1, Spawn(5300, "Stranger"), t0);
    Check(late.LocalEntity == null && late.InWorld, "started after logging in, the world around you counts as in game");
    late.Closed(1, t0);
    Check(!late.InWorld, "logging out leaves the world");
    seen.Closed(1, t0);
    Check(seen.Rows(seen.Damage.Fight).All(r => r.Name == null && r.Class == null), "logging out forgets names");

    var known = new Engine(store: null, new Settings { Character = "Hero" });
    byte[] Kill(int owner, string who) { var n = Encoding.UTF8.GetBytes(who); return Frame(0x04, 0x8D, Cat(Var(888), I32(0), Var(owner), new byte[] { 0x19, 0x05, (byte)n.Length }, n, new byte[4])); }
    known.Data(1, Cat(Hit(5200, 11_010_000), Kill(5200, "Hero")), t0);
    Check(known.LocalEntity == 5200 && known.Character == "Hero" && known.Rows(known.Damage.Fight) is [{ You: true, Name: "Hero", Class: PlayerClass.Gladiator }], "a kill in your saved name finds your row without a login");
    known.Data(1, Cat(Hit(5300, 14_010_000), Kill(5300, "Friend")), t0);
    Check(known.LocalEntity == 5200 && known.Rows(known.Damage.Fight).Single(r => r.Actor == 5300) is { You: false, Name: "Friend" }, "someone else's kill names them, not you");
    var edited = new Engine(store: null, new Settings());
    edited.Data(1, Cat(Hit(5400, 11_010_000), Kill(5400, "Typed")), t0);
    Check(edited.LocalEntity == null, "without a saved name no row is yours");
    edited.ChangeSettings(s => s.Character = "Typed");
    Check(edited.LocalEntity == 5400, "typing your name finds your row");
    var login = new Engine(store: null, new Settings());
    login.Data(1, identity, t0);
    Check(login.Settings.Character == "Tester", "a login remembers the character");

    var hinted = new Engine(store: null, new Settings());
    hinted.Data(1, Enumerable.Range(0, 12).SelectMany(_ => Frame(0x00, 0x8D, Cat(Var(9000), new byte[4]))).ToArray(), t0);
    Check(hinted.LocalEntity == 9000 && hinted.Assumed, "player recognised mid-session from self hints");
    var early = new Engine(store: null, new Settings());
    early.Data(1, Frame(0x2A, 0x38, Cat(Var(9100), new byte[] { 1, 19 }, Var(61), BitConverter.GetBytes(22_101_031u), BitConverter.GetBytes(600_000UL), new byte[8], Var(9100), new byte[] { 1, 0, 0 }, BitConverter.GetBytes(-80496f), BitConverter.GetBytes(-60666f), BitConverter.GetBytes(120f))), t0);
    Check(early.Auras().Count == 0, "no timers before the toolkit knows which one is you");
    early.Data(1, Enumerable.Range(0, 4).SelectMany(_ => Frame(0x00, 0x8D, Cat(Var(9100), new byte[4]))).ToArray(), t0.AddSeconds(30));
    Check(early.LocalEntity == 9100 && early.Auras() is [{ Effect: 22_101_031, Source: AuraSource.You }], "a few self hints are enough, and a buff cast before then still shows");
    var boss = new Engine(store: null, new Settings());
    var bossHp = Enumerable.Range(0, 40).SelectMany(i => Frame(0x00, 0x8D, Cat(Var(30895), new byte[] { 2, 1, 0 }, BitConverter.GetBytes(90_000L - i)))).ToArray();
    var ownMana = Enumerable.Range(0, 12).SelectMany(i => Frame(0x00, 0x8D, Cat(Var(1848), new byte[] { 1, 1, 1 }, BitConverter.GetBytes(3_000 + i)))).ToArray();
    boss.Data(1, bossHp.Concat(ownMana).ToArray(), t0);
    Check(boss.LocalEntity == 1848 && boss.Own() is { Mana: 3_011 }, "a boss's HP updates don't make it you");
    hinted.Closed(1, t0);
    Check(hinted.Connection == Connection.Waiting && hinted.LocalEntity == null, "a closed game connection forgets the character");

    byte[] Stat(int entity, byte kind, params (byte Stat, long Value)[] values) => Frame(0x00, 0x8D, Cat(Var(entity), new byte[] { kind, (byte)values.Length }, values.SelectMany(v => Cat(new[] { v.Stat }, kind == 1 ? BitConverter.GetBytes((uint)v.Value) : BitConverter.GetBytes(v.Value))).ToArray()));
    var vital = new Engine(store: null, new Settings());
    vital.Data(1, identity, t0);
    Check(vital.Own() == null, "no vitals before the game sends any");
    vital.Data(1, Cat(Stat(4242, 2, (0, 20_000)), Stat(4242, 1, (1, 3_000)), Stat(4242, 2, (0, 25_000)), Stat(4242, 1, (3, 126_800))), t0);
    Check(vital.Own() is { Hp: 25_000, MaxHp: 25_000, Mana: 3_000, MaxMana: 3_000, Stamina: 126_800 }, "a maximum the game hasn't sent is the highest value seen");
    vital.Data(1, Cat(Stat(4242, 2, (7, 32_947)), Stat(4242, 1, (8, 4_250)), Stat(4242, 2, (0, 30_000))), t0);
    Check(vital.Own() is { Hp: 30_000, MaxHp: 32_947, MaxMana: 4_250 } own && Math.Abs(own.HpShare - 30_000 / 32_947.0) < 1e-9, "the game's own maximum wins");
    vital.Data(1, Stat(4242, 2, (7, 30_820)), t0);
    Check(vital.Own() is { MaxHp: 30_820 }, "a maximum can fall when a buff ends");
    vital.Data(1, Stat(5000, 2, (0, 99_999)), t0);
    Check(vital.Own() is { Hp: 30_000 }, "someone else's HP is not yours");
    Check(vital.ActiveAt == null, "gaining HP is not doing something");
    vital.Data(1, Stat(4242, 2, (0, 29_000)), t0);
    Check(vital.ActiveAt == t0, "losing HP counts as doing something");
    var later = t0.AddSeconds(5);
    vital.Data(1, Stat(4242, 2, (0, 31_000)), later);
    Check(vital.ActiveAt == t0, "healing alone does not");
    vital.Data(1, Stat(4242, 1, (3, 96_800)), later);
    Check(vital.ActiveAt == later, "spending stamina does");

    // Session gains: rises of a currency's total count, spending doesn't, and the first total
    // only sets where it stands.
    byte[] Bag(uint item, long count) => Frame(0x1B, 0x56, Cat(new byte[] { 1, 1, 0 }, BitConverter.GetBytes(147_319), new byte[] { 0, 0x97, 0, 0 }, BitConverter.GetBytes(item), BitConverter.GetBytes(count), new byte[18]));
    var earning = new Engine(store: null, new Settings());
    earning.Data(1, Cat(Bag(930_100_001, 1_301), Bag(930_100_001, 1_637), Bag(930_100_003, 2_233), Bag(930_100_003, 2_241)), t0);
    Check(earning.Session.Gained(930_100_001) == 336 && earning.Session.Gained(930_100_003) == 8, "the session counts what each currency rose by");
    earning.Data(1, Cat(Bag(930_100_001, 1_000), Bag(930_100_001, 1_100), Bag(533_460_001, 99_999)), t0);
    Check(earning.Session.Gained(930_100_001) == 436, "spending doesn't take from what was earned, and other items aren't counted");
    earning.Closed(1, t0);
    earning.Data(2, Bag(930_100_001, 50_000), t0);
    Check(earning.Session.Gained(930_100_001) == 436, "after reconnecting, the first total isn't a gain");
    byte[] Rank(long total) => Frame(0x73, 0xE2, Cat(new byte[1], BitConverter.GetBytes(total)));
    earning.Data(2, Cat(Rank(1_173_929), Rank(1_175_714), Rank(1_175_618)), t0);
    Check(earning.Session.Gained(SessionGains.RankPoints) == 1_689, "Rank Points count a defeat's loss: 1,785 gained, 96 lost");
    earning.Session.Restart(t0);
    Check(earning.Session.Gained(930_100_001) == 0 && earning.Session.PerHour(930_100_001, t0.AddSeconds(30)) == null, "a new session starts from nothing");
    earning.Data(2, Bag(930_100_001, 52_000), t0);
    Check(earning.Session.PerHour(930_100_001, t0.AddMinutes(30)) == 4_000, "and gives a rate per hour after a minute");

    // The item log: new stacks count in full, grown ones by how much, a stack seen for the first
    // time only sets its count, and a stack moving (gone, then back) isn't obtained.
    byte[] Slot(byte change, uint stack, uint item, long count) => Frame(0x1B, 0x56, Cat(new byte[] { 1, change, 0 }, BitConverter.GetBytes(stack), new byte[] { 0, 0x97, 0, 0 }, BitConverter.GetBytes(item), BitConverter.GetBytes(count), new byte[18]));
    var looting = new Engine(store: null, new Settings());
    looting.Data(1, Cat(Slot(0, 305_336, 610_660_027, 2), Slot(1, 900_965, 610_530_001, 16)), t0);
    looting.Data(1, Slot(1, 900_965, 610_530_001, 19), t0.AddSeconds(10));
    looting.Data(1, Slot(1, 848_690, 533_460_001, 31_971), t0.AddSeconds(20));
    looting.Data(1, Slot(1, 848_690, 533_460_001, 31_970), t0.AddSeconds(21));
    Check(looting.Items.Items is [{ Item: 610_530_001, Amount: 3 }, { Item: 610_660_027, Amount: 2 }], "the log has a new stack and a grown one, newest first, and nothing for a stack being used up");
    looting.Data(1, Cat(Slot(1, 1_161_768, 930_100_031, 412_615), Slot(1, 1_161_768, 930_100_031, 412_956)), t0.AddSeconds(30));
    looting.Data(1, Slot(1, 1_161_768, 930_100_031, 413_291), t0.AddSeconds(32));
    Check(looting.Items.Items[0] is { Item: 930_100_031, Amount: 676 }, "Kinah from mobs a moment apart joins into one line");
    looting.Data(1, Cat(Slot(2, 305_336, 610_660_027, 0), Slot(0, 305_999, 610_660_027, 2)), t0.AddSeconds(40));
    looting.Data(1, Cat(Slot(2, 777_777, 610_610_014, 0), Slot(0, 777_778, 610_610_014, 5)), t0.AddSeconds(41));
    Check(looting.Items.Items.Count == 3, "a stack moving to another slot, known or not, isn't obtained");
    looting.Data(1, Slot(0, 888_888, 610_610_014, 1), t0.AddSeconds(50));
    Check(looting.Items.Items[0] is { Item: 610_610_014, Amount: 1 }, "but a new one a while later is");
    looting.Data(1, identity, t0.AddSeconds(60));
    looting.Data(1, identity, t0.AddSeconds(70));
    looting.Data(1, Slot(1, 900_965, 610_530_001, 22), t0.AddSeconds(80));
    Check(looting.Items.Items[0] is { Item: 610_530_001, Amount: 3 }, "changing zone keeps the stack counts, so the next pickup still counts");

    // Shields: cast with a size, then what is left after each hit, until the effect ends.
    byte[] Absorb(int target, byte type, int effect, uint skill, params int[] values) => Frame(0x05, 0x38, Cat(Var(target), new[] { type }, Var(14620), Var(effect), BitConverter.GetBytes(skill * 100 + 41), values.SelectMany(Var).ToArray(), BitConverter.GetBytes(12_320_040u)));
    byte[] Ended(int target, int effect) => Frame(0x2C, 0x38, Cat(Var(target), new byte[] { 1, 0 }, Var(effect), new byte[] { 1 }));
    vital.Data(1, Absorb(4242, 0x09, 5853, 12_320_000, 19_884), later);
    Check(vital.Own() is { Shield: 19_884 }, "a Nezekan's Shield on you counts its size");
    vital.Data(1, Cat(Absorb(4242, 0x0B, 5853, 12_320_000, 12_309, 7_575), Absorb(4242, 0x09, 5860, 18_730_002, 1_391)), later);
    Check(vital.Own() is { Shield: 13_700 }, "a hit leaves what is left, and two shields add up");
    vital.Data(1, Cat(Absorb(4242, 0x09, 5870, 18_120_010, 1_805), Absorb(5000, 0x09, 5880, 12_320_000, 19_884)), later);
    Check(vital.Own() is { Shield: 13_700 }, "a draining heal and someone else's shield are not yours");
    vital.Data(1, Ended(4242, 5853), later);
    Check(vital.Own() is { Shield: 1_391 }, "a shield that ends is gone");
    Check(vital.Own() is { Shield: 1_391 }, "a shield whose end was missed stays a while");
    vital.Data(1, Stat(4242, 2, (0, 31_000)), later.AddSeconds(31));
    Check(vital.Own() is { Shield: 0 }, "and is dropped after 30 s");

    // Timed buffs and debuffs on you: a casting's length, renewals, and its end.
    byte[] Cast(int target, int instance, uint effect, ulong ms, int caster, bool renewed = false) => Frame(renewed ? (byte)0x2B : (byte)0x2A, 0x38, Cat(Var(target), renewed ? Array.Empty<byte>() : new byte[] { 1 }, new byte[] { 19 }, Var(instance), BitConverter.GetBytes(effect), BitConverter.GetBytes(ms), new byte[8], Var(caster), new byte[] { 1, 0, 0 }, BitConverter.GetBytes(-80496f), BitConverter.GetBytes(-60666f), BitConverter.GetBytes(120f)));
    var aT = later.AddSeconds(40);
    vital.Data(1, Frame(0x41, 0x36, Cat(Var(20114), new byte[] { 0x0C, 0, 0, 0x6B, 0x0B, 0x20, 0, 0, 2 })), aT);
    vital.Data(1, Cat(Cast(4242, 76, 118_000_071, 20_000, 4242), Cast(4242, 243, 12_000_151, 20_000, 20114), Cast(4242, 300, 10_000_099, 1_000, 20114),
        Cast(4242, 301, 117_100_001, ulong.MaxValue, 4242), Cast(5000, 302, 12_000_151, 20_000, 20114)), aT);
    Check(vital.Auras() is [{ Effect: 12_000_151, Source: AuraSource.Enemy, Instance: 243 }, { Effect: 118_000_071, Source: AuraSource.You }],
        "a boss's debuff comes first, then your buff; a lasting effect, a blink and someone else's are left out");
    vital.Data(1, Cast(4242, 76, 118_000_071, 30_000, 4242, renewed: true), aT.AddSeconds(5));
    Check(vital.Auras()[1].Ends == aT.AddSeconds(35), "a renewal moves the end");
    vital.Data(1, Ended(4242, 243), aT.AddSeconds(6));
    Check(vital.Auras() is [{ Effect: 118_000_071 }], "a debuff that ends is gone");
    vital.Data(1, Stat(4242, 2, (0, 31_000)), aT.AddSeconds(36));
    Check(vital.Auras().Count == 0, "and one that ran out is gone even without its end");
}

// --- Settings ----------------------------------------------------------------------------
{
    string root = Path.Combine(Environment.GetEnvironmentVariable("ARNOA2_TEST_DIR") ?? Path.GetTempPath(), "arno-dps-" + Environment.ProcessId);
    try
    {
        var store = new Store(root);
        var e = new Engine(store);
        e.ChangeSettings(s => s.MeterQuietSeconds = 500);
        Check(e.Settings.MeterQuietSeconds == 60 && e.SaveIfChanged() && !e.SaveIfChanged(), "clamped, and saved only when changed");
        Check(new Engine(store).Settings.MeterQuietSeconds == 60, "settings restored");
        File.WriteAllText(Path.Combine(root, "settings.json"), "{broken");
        Check(new Engine(store).Settings.MeterQuietSeconds == 8, "a damaged file falls back to the defaults");
        File.Delete(Path.Combine(root, "settings.json"));

        var first = new Engine(store, new Settings());
        byte[] Frame(byte op, byte family, byte[] body) => Cat(Var(body.Length + 6), new[] { op, family }, body);
        byte[] spawn = Frame(0x45, 0x36, Cat(Var(5151), I32(0), new byte[] { 7, 5 }, Encoding.UTF8.GetBytes("Other"), new byte[9]));
        byte[] hit = Frame(0x04, 0x38, Cat(Var(777), Var(4), Var(0), Var(5151), BitConverter.GetBytes(14_010_000u), new byte[] { 5 }, Var(1), new byte[8], Var(15_000), Var(500), Var(1)));
        first.Opened(1, "a:1 ⇄ b:2");
        first.Data(1, spawn, t0);
        first.SaveIfChanged();
        var restarted = new Engine(store, new Settings());
        restarted.Opened(1, "a:1 ⇄ b:2");
        restarted.Data(1, hit, t0);
        Check(restarted.Rows(restarted.Damage.Fight)[0].Name == "Other", "a restart on the same connection keeps the names");
        var other = new Engine(store, new Settings());
        other.Opened(1, "a:9 ⇄ b:2");
        byte[] More(uint skill) => Frame(0x04, 0x38, Cat(Var(777), Var(4), Var(0), Var(5151), BitConverter.GetBytes(skill), new byte[] { 5 }, Var(1), new byte[8], Var(15_000), Var(500), Var(1)));
        other.Data(1, Cat(hit, More(14_020_000), More(14_030_000)), t0);
        Check(other.Rows(other.Damage.Fight) is [{ Name: null }], "a new connection does not trust old ids");
        var nested = Path.Combine(root, "share", "arno-dps-meter");
        Directory.CreateDirectory(Path.Combine(root, "share", "pets"));
        File.WriteAllText(Path.Combine(root, "share", "pets", "data.json"), """{"ActiveProfile":"a","Profiles":[{"Id":"a","Characters":["Hero"]}]}""");
        Check(new Store(nested).Load().Character == "Hero", "first run takes the character from the pet tracker");
        File.WriteAllText(Path.Combine(root, "share", "pets", "data.json"), """{"ActiveProfile":"a","Profiles":[{"Id":"a","Characters":["Hero","Alt"]}]}""");
        Check(new Store(nested).Load().Character == null, "several characters are not guessed between");
    }
    finally
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
    }
}

{
    var look = new Settings { MeterOpacity = 5 };
    look.Normalize();
    Check(look.MeterOpacity == 20 && new Settings().MeterOpacity == 50, "the background starts half see-through and never goes fully invisible");
}

// --- Summons -------------------------------------------------------------------------
{
    byte[] Wire(byte op, byte family, byte[] body) => Cat(Var(body.Length + 6), new[] { op, family }, body);
    byte[] Hit(int actor, uint skill, int power) => Wire(0x04, 0x38, Cat(Var(777), Var(4), Var(0), Var(actor), BitConverter.GetBytes(skill), new byte[] { 5 }, Var(1), new byte[8], Var(power), Var(500), Var(1)));
    byte[] Spawn(int entity, int owner) => Wire(0x41, 0x36, Cat(Var(entity), new byte[] { 0x5F, 0, 0, 1, 2, 3 }, new byte[] { 0x80, 0x75, 0xD5, 0x2A, 0xBB, 0x03, 0, 0 }, Var(owner), new byte[4]));
    byte[] Player(int entity, string name) => Wire(0x44, 0x36, Cat(Var(entity), new byte[4], new byte[] { 7, (byte)name.Length }, Encoding.UTF8.GetBytes(name)));
    int Damage(Engine e, int actor) => (int)e.Rows(e.Damage.Fight).Where(r => r.Actor == actor).Sum(r => r.Damage);

    var spawned = new Engine(null, new Settings());
    spawned.Opened(1);
    spawned.Data(1, Cat(Player(100, "Owner"), Hit(100, 16_010_000, 12_000), Hit(40000, 16_100_000, 9_000), Spawn(40000, 100)), t0);
    Check(spawned.Rows(spawned.Damage.Fight) is [{ Actor: 100, Name: "Owner", Damage: 1000, Hits: 2 }], "a spawned summon's damage joins its owner, hits from before the spawn too");

    var shared = new Engine(null, new Settings());
    shared.Opened(1);
    shared.Data(1, Cat(Hit(200, 16_010_000, 12_000), Hit(200, 16_020_000, 12_000), Hit(200, 16_030_000, 12_000), Hit(41000, 16_100_000, 12_000)), t0);
    Check(shared.Rows(shared.Damage.Fight) is [{ Actor: 200, Damage: 2000, Class: PlayerClass.Spiritmaster }], "a summon with no spawn joins the one player who shares its power");

    var players = new Engine(null, new Settings());
    players.Opened(1);
    players.Data(1, Cat(Hit(300, 14_010_000, 12_000), Hit(300, 14_020_000, 12_000), Hit(300, 14_030_000, 12_000), Hit(301, 14_010_000, 12_000), Hit(301, 14_020_000, 12_000), Hit(301, 14_040_000, 12_000), Hit(301, 14_050_000, 12_000)), t0);
    Check(Damage(players, 300) == 1500 && Damage(players, 301) == 2000, "two players with one power stay apart");

    var two = new Engine(null, new Settings());
    two.Opened(1);
    var rotation = Enumerable.Range(1, 3).Select(i => (uint)(16_000_000 + i * 10_000)).ToArray();
    two.Data(1, Cat(rotation.SelectMany(s => Cat(Hit(400, s, 12_000), Hit(401, s, 12_000))).ToArray(), Hit(42000, 16_100_000, 12_000)), t0);
    Check(two.Rows(two.Damage.Fight).Count == 2 && Damage(two, 400) == 1500 && Damage(two, 401) == 1500, "a summon with two possible owners joins neither, and isn't listed as a player");

    var assumed = new Engine(null, new Settings { Character = "Hero" });
    assumed.Opened(1);
    assumed.Data(1, Cat(Cat(Enumerable.Repeat(Wire(0x00, 0x8D, Cat(Var(700), new byte[6])), 12).ToArray()), Hit(700, 14_010_000, 12_000)), t0);
    Check(assumed.Assumed && assumed.Rows(assumed.Damage.Fight) is [{ You: true, Name: "Hero" }], "recognised without a login, you keep your saved name");

    var other = new Engine(null, new Settings());
    other.Opened(1);
    other.Data(1, Cat(Enumerable.Repeat(Wire(0x33, 0x8A, Cat(Var(800), new byte[6])), 12).ToArray()), t0);
    Check(other.LocalEntity == null, "33:8A names other characters, so it does not identify you");

    var mine = new Engine(null, new Settings { Character = "Hero" });
    mine.Opened(1);
    mine.Data(1, Cat(Hit(900, 11_010_000, 12_000), Hit(900, 11_020_000, 12_000), Hit(900, 11_030_000, 12_000), Hit(901, 14_010_000, 12_000)), t0);
    mine.Claim(900);
    Check(mine.Rows(mine.Damage.Fight).Single(r => r.Actor == 900) is { You: true, Name: "Hero" } && mine.Character == "Hero", "the row you mark takes your saved name");
    mine.Data(1, Player(901, "Friend"), t0);
    mine.Claim(901);
    Check(mine.Settings.Character == "Friend" && mine.Rows(mine.Damage.Fight).Single(r => r.Actor == 901).You && !mine.Rows(mine.Damage.Fight).Single(r => r.Actor == 900).You, "marking a named row takes that name as yours");

    var unnamed = new Engine(null, new Settings());
    unnamed.Opened(1);
    unnamed.Data(1, Hit(910, 11_010_000, 12_000), t0);
    unnamed.Claim(910);
    unnamed.Data(1, Cat(Enumerable.Repeat(Wire(0x00, 0x8D, Cat(Var(920), new byte[6])), 12).ToArray()), t0);
    Check(unnamed.LocalEntity == 910, "a marked row is not guessed over");

    byte[] Mob(int entity, int code) => Wire(0x41, 0x36, Cat(Var(entity), new byte[] { 0x0C, 0, 0, (byte)code, (byte)(code >> 8), (byte)(code >> 16), 0, 0, 2 }));
    byte[] Struck(int actor, int target, uint skill, int damage, int type) => Wire(0x04, 0x38, Cat(Var(target), Var(4), Var(0), Var(actor), BitConverter.GetBytes(skill), new byte[] { 5 }, Var(type), new byte[8], Var(12_000), Var(damage), Var(1)));

    string folder = Directory.CreateTempSubdirectory().FullName;
    var logged = new Engine(new Store(folder), new Settings());
    logged.Opened(1);
    logged.Data(1, Cat(Mob(777, 2100003), Mob(778, 2000002), Player(100, "Owner"), Struck(100, 778, 14_110_000, 9_000, 1), Struck(100, 777, 14_110_000, 1_000, 3)), t0);
    logged.Data(1, Struck(100, 777, 14_110_010, 3_000, 1), t0.AddSeconds(4));
    Check(logged.Damage.Fight.Bosses.Damage == 4_000 && logged.Damage.Fight.Damage == 13_000, "boss damage counts apart from the rest");
    Check(logged.TargetName(logged.Damage.Fight.Bosses) == "Neikel of the East" && logged.TargetName(logged.Damage.Fight) == "Draconute Ranger", "targets are named");
    logged.Data(1, Wire(0x42, 0x36, Cat(Var(777), new byte[] { 0, 3 })), t0.AddSeconds(4));
    logged.Tick(t0.AddSeconds(5));
    Check(logged.History.Count == 0, "a fight is not over until it goes quiet");
    logged.Tick(t0.AddSeconds(20));
    logged.Tick(t0.AddSeconds(21));
    Check(logged.History is [{ Boss: true, Killed: true, Target: "Neikel of the East", Damage: 4_000, Players: [{ Name: "Owner", Skills: [{ Name: "Gale Arrow", Damage: 4_000, Hits: 2, Crits: 1, Biggest: 3_000 }] }] }], "a boss fight goes to the history once, skills under one name");

    byte[] Ticked(int actor, int target, uint skill, int damage) => Wire(0x05, 0x38, Cat(Var(target), new byte[] { 0x0A }, Var(actor), Var(0), BitConverter.GetBytes(skill * 100 + 11), Var(damage)));
    byte[] Mobbed(int entity, int code, int hp) => Wire(0x41, 0x36, Cat(Var(entity), new byte[] { 0x0C, 0, 0, (byte)code, (byte)(code >> 8), (byte)(code >> 16), 0, 0, 2, 1 }, Var(hp), Var(hp), new byte[4]));
    byte[] Live(int entity, int hp) => Wire(0x00, 0x8D, Cat(Var(entity), new byte[] { 2, 1, 0 }, BitConverter.GetBytes(hp), new byte[4]));
    var bossed = new Engine(null, new Settings());
    bossed.Opened(1);
    bossed.Data(1, Cat(Mobbed(777, 2100003, 10_000), Mobbed(778, 2000002, 500), Player(100, "Owner"), Struck(100, 778, 14_110_000, 400, 1)), t0);
    Check(bossed.Target() == null, "no HP bar for an ordinary monster");
    bossed.Data(1, Cat(Struck(100, 777, 14_110_000, 2_500, 1), Live(777, 7_500)), t0.AddSeconds(1));
    Check(bossed.Target() is { Name: "Neikel of the East", Hp: 7_500, MaxHp: 10_000, Share: 0.75 }, "the boss's HP comes from its spawn and the live record");
    bossed.Data(1, Wire(0x42, 0x36, Cat(Var(777), new byte[] { 0, 3 })), t0.AddSeconds(2));
    Check(bossed.Target() is { Hp: 0 }, "a dead boss is empty");

    // A2Tools DPS Meter's readings of a Training Scarecrow whose spawn came before the meter.
    var scarecrow = new Engine(null, new Settings());
    scarecrow.Opened(1);
    scarecrow.Data(1, Cat(Player(100, "Owner"), Struck(100, 25839, 14_110_000, 400, 1)), t0);
    foreach (string reading in new[] { "55E50000", "DF120000" })
        scarecrow.Data(1, Convert.FromHexString("14008DEFC901020100" + reading + "00000000"), t0);
    Check(scarecrow.Target() == null, "an unknown target being hit is not yet a dummy");
    scarecrow.Data(1, Convert.FromHexString("14008DEFC90102010001000000" + "00000000"), t0);
    scarecrow.Data(1, Convert.FromHexString("14008DEFC9010201008F380100" + "00000000"), t0);
    Check(scarecrow.Target() is { Name: "Training Scarecrow", Hp: 0x1388F, MaxHp: 0x1388F }, "a target that stops at 1 HP and fills up again is a dummy");

    var timed = new Engine(null, new Settings());
    timed.Opened(1);
    timed.Data(1, Cat(Player(100, "Owner"), Struck(100, 778, 11_410_000, 900, 1)), t0);
    timed.Data(1, Struck(100, 778, 11_420_000, 300, 1), t0.AddSeconds(1.2));
    timed.Data(1, Struck(100, 778, 11_430_000, 500, 1), t0.AddSeconds(2.5));
    timed.Data(1, Struck(100, 778, 11_430_000, 200, 1), t0.AddSeconds(2.7));
    Check(timed.Snapshot(timed.Damage.Fight, false).Players is [{ Timeline: [900, 300, 700] }], "a saved fight keeps each second's damage");
    var ticking = new Engine(null, new Settings());
    ticking.Opened(1);
    ticking.Data(1, Cat(Player(100, "Owner"), Struck(100, 778, 11_410_000, 900, 1), Ticked(100, 778, 11_410_000, 40), Ticked(100, 778, 11_410_000, 60), Ticked(100, 778, 14_110_000, 5_000)), t0);
    Check(ticking.Snapshot(ticking.Damage.Fight, false).Players is [{ Damage: 1_000, Skills: [{ Name: "Wave Armor", Damage: 900 }, { Name: "Wave Armor - DOT", Damage: 100, Hits: 2, Crits: 0 }] }], "damage over time counts on a row of its own, and only for skills that deal it");

    logged.Data(1, Cat(Struck(100, 778, 14_110_000, 500, 1)), t0.AddSeconds(30));
    logged.Data(1, Struck(100, 778, 14_110_000, 500, 1), t0.AddSeconds(35));
    logged.Tick(t0.AddSeconds(50));
    Check(logged.History.Count == 2 && logged.History[0] is { Boss: false, Killed: false, Damage: 1_000 } && logged.History[1].Boss, "other fights are kept too, newest first");

    logged.Data(1, Struck(100, 778, 14_110_000, 500, 1), t0.AddSeconds(60));
    logged.Tick(t0.AddSeconds(80));
    Check(logged.History.Count == 2, "a fight of a moment is not kept");

    var capped = new Store(folder);
    var sample = logged.History[0];
    for (int i = 0; i < 205; i++)
        capped.Save(sample with { Id = $"other-{i:D5}" });
    Check(Directory.GetFiles(Path.Combine(folder, "history"), "other-*").Length == 200 && logged.History.Any(f => f.Boss), "old fights go, and trash does not push out bosses");

    var strong = new Engine(null, new Settings());
    strong.Opened(1);
    strong.Data(1, Cat(Wire(0x45, 0x36, Cat(Var(950), new byte[4], new byte[] { 7, 3 }, "Ann"u8.ToArray(), new byte[30], new byte[] { 0xF4, 0xCB, 0x1F, 0xA0, 4, 0, 0, 0x0C, 0, 0, 0, 0x73, 0x3D, 2, 0, 0, 0, 0, 0, 0, 0 })), Hit(950, 14_010_000, 12_000)), t0);
    Check(strong.Rows(strong.Damage.Fight) is [{ Name: "Ann", CombatPower: 146_803 }], "a row carries its player's combat power");

    var reused = new Engine(null, new Settings());
    reused.Opened(1);
    reused.Data(1, Cat(Spawn(500, 100), Hit(500, 14_010_000, 12_000), Player(500, "Late")), t0);
    Check(reused.Rows(reused.Damage.Fight) is [{ Actor: 500, Name: "Late" }], "an id that turns out to be a player is no summon");
}

// --- Skill names -----------------------------------------------------------------------
{
    Check(GameNames.Skill(11100050) == "Ruinous Blow", "a listed skill id has its name");
    Check(GameNames.Skill(11100058) == "Ruinous Blow", "an unlisted variant takes its base skill's name");
    Check(GameNames.Skill(11010047) == "Smashing Blow", "a listed id keeps its own name over its base's");
    Check(GameNames.Skill(99990058) == "Skill 99990058", "an id with no base skill shows its number");
    Check(GameNames.Skill(3000017) == "Theostone: Zikel's Vestige", "a Theostone proc's short id finds its Theostone");
    var old = new FightRecord("x", t0, 10, "", false, false, 300, [new FightPlayer(1, "Arno", null, true, 300, 3, 200, 30, 1, [new FightSkill("Ruinous Blow", 200, 1, 1, 200), new FightSkill("Skill 11100058", 60, 1, 0, 60), new FightSkill("Skill 3000017", 40, 1, 1, 40)])]);
    Check(Store.Renamed(old).Players[0].Skills is [{ Name: "Ruinous Blow", Damage: 260, Hits: 2, Crits: 1, Biggest: 200 }, { Name: "Theostone: Zikel's Vestige", Damage: 40 }], "an old saved fight gets the names found since, merged into their rows");
}

Console.WriteLine($"{checks} meter checks passed.");

static byte[] Var(int value)
{
    var bytes = new List<byte>();
    uint v = (uint)value;
    do
    {
        byte b = (byte)(v & 0x7f);
        v >>= 7;
        bytes.Add(v != 0 ? (byte)(b | 0x80) : b);
    }
    while (v != 0);
    return bytes.ToArray();
}

static byte[] I32(int v) => BitConverter.GetBytes(v);
static byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
