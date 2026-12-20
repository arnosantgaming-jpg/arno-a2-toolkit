using System.Text;
using ArnoA2.Protocol;

// Synthetic protocol checks. Real captures contain account data and are never committed;
// run tools/Replay --meter against your own recordings for end-to-end checks.
int checks = 0;
void Check(bool ok, string what)
{
    checks++;
    if (!ok)
        throw new Exception("FAILED: " + what);
}

Message? Decode(byte op, byte family, byte[] body) => MessageDecoder.Decode(new(op, family, body));

// --- Builders -------------------------------------------------------------------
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
static byte[] FrameBytes(byte op, byte family, byte[] body) => Cat(Var(body.Length + 6), new[] { op, family }, body);

// Literal-only LZ4 block: one sequence carrying all bytes (valid LZ4).
static byte[] Lz4Literal(byte[] data)
{
    var output = new List<byte>();
    int n = data.Length;
    output.Add((byte)(Math.Min(n, 15) << 4));
    if (n >= 15)
    {
        int rest = n - 15;
        while (rest >= 255)
        {
            output.Add(255);
            rest -= 255;
        }

        output.Add((byte)rest);
    }

    output.AddRange(data);
    return output.ToArray();
}

static byte[] Bundle(byte[] frames) => Cat(new byte[] { 0xFF, 0xFF }, I32(frames.Length), Lz4Literal(frames));

List<Frame> Split(params byte[][] chunks)
{
    var stream = new FrameStream();
    var frames = new List<Frame>();
    stream.FrameDecoded += frames.Add;
    foreach (var chunk in chunks)
        stream.Push(chunk);
    return frames;
}

// --- Reader ---------------------------------------------------------------------
{
    var r = new Reader(Cat(Var(300), Var(0), new byte[] { 0x80, 0x00 }));
    Check(r.VarInt(out int a) && a == 300, "varint 300");
    Check(r.VarInt(out int b) && b == 0, "varint 0");
    Check(!r.VarInt(out _) && r.Position == 3, "over-long varint rejected without consuming");
    var empty = new Reader(Array.Empty<byte>());
    Check(!empty.I32(out _) && !empty.Byte(out _) && !empty.Skip(1), "reads past end fail");
}

// --- LZ4 ------------------------------------------------------------------------
{
    // "abcabcabcabc": 3 literals then a match of 9 at distance 3 (overlapping copy).
    var block = new byte[] { 0x35, (byte)'a', (byte)'b', (byte)'c', 3, 0 };
    var output = new byte[12];
    Check(Lz4.Decode(block, output, out int used) == Lz4Result.Done && used == 6 && Encoding.ASCII.GetString(output) == "abcabcabcabc", "LZ4 overlapping match");
    Check(Lz4.Decode(block.AsSpan(0, 3), new byte[12], out _) == Lz4Result.NeedMore, "LZ4 waits for more input");
    Check(Lz4.Decode(new byte[] { 0x10, 1, 9, 0 }, new byte[8], out _) == Lz4Result.Corrupt, "LZ4 rejects distance beyond output");
    var big = Enumerable.Range(0, 600).Select(i => (byte)i).ToArray();
    var bigOut = new byte[600];
    Check(Lz4.Decode(Lz4Literal(big), bigOut, out _) == Lz4Result.Done && bigOut.SequenceEqual(big), "LZ4 long literal run");
}

// --- Framing --------------------------------------------------------------------
{
    var a = FrameBytes(0x11, 0x22, new byte[] { 1, 2, 3 });
    var b = FrameBytes(0x33, 0x44, Enumerable.Repeat((byte)7, 200).ToArray()); // two-byte length
    var frames = Split(Cat(a, b));
    Check(frames.Count == 2 && frames[0].Code == 0x1122 && frames[0].Body.SequenceEqual(new byte[] { 1, 2, 3 }) && frames[1].Body.Length == 200, "two frames, one and two-byte lengths");

    var both = Cat(a, b);
    var pieces = Enumerable.Range(0, both.Length).Select(i => new[] { both[i] }).ToArray();
    Check(Split(pieces).Count == 2, "frames split one byte at a time");

    var bundled = Split(Bundle(Cat(a, b)));
    Check(bundled.Count == 2 && bundled[1].Code == 0x3344, "stream bundle");

    var nested = Split(FrameBytes(0xFF, 0xFF, Cat(I32(a.Length), Lz4Literal(a))));
    Check(nested.Count == 1 && nested[0].Code == 0x1122, "nested bundle inside a frame");

    var stream = new FrameStream();
    var resynced = new List<Frame>();
    stream.FrameDecoded += resynced.Add;
    // Joined mid-message: an over-long length (80 00) and an impossibly short frame (02)
    // cannot start a frame, so they are skipped before the real frame.
    stream.Push(Cat(new byte[] { 0x80, 0x00, 0x02 }, a));
    Check(resynced.Count == 1 && resynced[0].Code == 0x1122 && stream.SkippedBytes == 3, "resync after garbage");

    var faulty = new FrameStream();
    int faults = 0;
    faulty.Faulted += _ => faults++;
    faulty.Push(Cat(new byte[] { 0xFF, 0xFF }, I32(10), new byte[] { 0x10, 1, 9, 0 }));
    Check(faults == 1, "corrupt bundle reported");
}

// --- Messages -------------------------------------------------------------------
{
    var name = Encoding.UTF8.GetBytes("Tester");
    var identity = Decode(0x33, 0x36, Cat(Var(4242), I32(0), new byte[] { 7, (byte)name.Length }, name, new byte[] { 0xD2, 0x04 }, new byte[20]));
    Check(identity is CharacterIdentity { Entity: 4242, Name: "Tester", Server: 1234 }, "identity");
    Check(Decode(0x33, 0x36, Cat(Var(4242), I32(0), new byte[] { 6, 3 }, "abc"u8.ToArray(), new byte[2])) == null, "identity without name flag rejected");

    Check(Decode(0x33, 0x36, Cat(Var(4242), I32(0), new byte[] { 7, (byte)name.Length }, name, new byte[] { 0xD2, 0x04 }, I32(30), new byte[20])) is CharacterIdentity { Class: PlayerClass.Cleric }, "identity carries the class");
    Check(Decode(0x45, 0x36, Cat(Var(5151), I32(0), new byte[] { 7, (byte)name.Length }, name, new byte[9])) is PlayerSeen { Entity: 5151, Name: "Tester" }, "another player's name");
    Check(Decode(0x44, 0x36, Cat(Var(5151), I32(0), new byte[] { 6, 3 }, "abc"u8.ToArray())) == null, "a record without its name flag is not a player");
    Check(Decode(0x04, 0x8D, Cat(new byte[] { 0xEC, 0xDE, 0x02, 0x72, 0x28, 0xE9, 0x00, 0xAE, 0x0B, 0x19, 0x05, 0x05 }, "ApexZ"u8.ToArray(), new byte[] { 6 }, "Ventus"u8.ToArray(), new byte[4])) is OwnerNamed { Owner: 1454, Name: "ApexZ", Server: 1305 }, "a kill names its owner");
    Check(Decode(0x04, 0x8D, Cat(new byte[] { 0xEC, 0xDE, 0x02, 0x72, 0x28, 0xE9, 0x00, 0xAE, 0x0B, 0x19, 0x05, 0x07 }, "ApexZ"u8.ToArray(), new byte[] { 6 }, "Ventus"u8.ToArray(), new byte[4])) == null, "a name running into the next field is not one");
    Check(PlayerClasses.FromRoster(7) == PlayerClass.Gladiator && PlayerClasses.FromRoster(36) == PlayerClass.Chanter && PlayerClasses.FromRoster(99) == null, "roster classes");
    Check(PlayerClasses.FromSkill(13_450_000) == PlayerClass.Assassin && PlayerClasses.FromSkill(14_010_000) == PlayerClass.Ranger && PlayerClasses.FromSkill(19_010_000) == PlayerClass.Fighter, "class from skill ids");
    Check(PlayerClasses.FromSkill(12_000_000) == null && PlayerClasses.FromSkill(16_500_000) == null && PlayerClasses.FromSkill(16_010_000) == PlayerClass.Spiritmaster && PlayerClasses.FromSkill(100_600) == PlayerClass.Spiritmaster, "generic and spirit-only skills do not name a class");

    Check(Decode(0x21, 0x36, Cat(I32(1), I32(1010), new byte[8])) is ZoneEntered { Zone: 1010 }, "zone");
    Check(Decode(0x41, 0x36, Cat(Var(777), new byte[] { 0x0C, 0, 0, 0x23, 0x0B, 0x20, 0, 0, 2, 9 })) is NpcAppeared { Entity: 777, Npc: 0x200B23 }, "a creature's code");
    Check(Decode(0x42, 0x36, Cat(Var(777), new byte[] { 0, 3 })) is EntityRemoved { Entity: 777, Died: true }, "a death");
    Check(Decode(0x42, 0x36, Cat(Var(777), new byte[] { 0, 1 })) is EntityRemoved { Died: false }, "leaving view is no death");
    byte[] Tail(params byte[] end) => Cat(Var(5151), I32(0), new byte[] { 7, 3 }, "Ann"u8.ToArray(), new byte[30], new byte[] { 0xF4, 0xCB, 0x1F }, end);
    Check(Decode(0x45, 0x36, Tail(0xA0, 4, 0, 0, 0x0C, 0, 0, 0, 0x73, 0x3D, 2, 0, 0, 0, 0, 0, 0, 0)) is PlayerSeen { Power: 146_803 }, "a player's combat power");
    Check(Decode(0x45, 0x36, Tail(0x17, 4, 0, 0, 0x13, 0, 0, 0, 0x26, 0, 0, 0, 0x89, 0xA7, 0, 0, 0, 0, 0, 0, 0)) is PlayerSeen { Power: 42_889 }, "combat power four bytes further on");
    Check(Decode(0x45, 0x36, Tail(0x0F, 4, 0, 0, 0x13, 0, 0)) is PlayerSeen { Power: null }, "no combat power in a short record");
    var own = Cat(Var(4242), I32(0), new byte[] { 7, 3 }, "Ann"u8.ToArray(), new byte[] { 0xD2, 0x04 }, BitConverter.GetBytes(7), new byte[6], BitConverter.GetBytes(109_396L), BitConverter.GetBytes(110_000L), new byte[] { 5, 1, 0, 0, 2, 0, 0, 3, 0, 0, 4, 0, 0, 5, 0, 0 });
    Check(Decode(0x33, 0x36, own) is CharacterIdentity { Power: 109_396 }, "your own combat power");
    var mark = new byte[] { 0x80, 0x75, 0xD5, 0x2A, 0xBB, 0x03, 0, 0 };
    Check(Decode(0x41, 0x36, Cat(Var(22224), new byte[] { 0x5F, 0, 0 }, new byte[40], mark, Var(4631), new byte[4])) is SummonSeen { Entity: 22224, Owner: 4631 }, "a summon names its owner");
    Check(Decode(0x41, 0x36, Cat(Var(22224), new byte[] { 0x0C, 0, 0 }, mark, Var(4631))) == null, "a creature is no summon");
    Check(Decode(0x41, 0x36, Cat(Var(22224), new byte[] { 0x5F, 0, 0 }, mark, Var(22224))) == null, "a summon does not own itself");
    Check(Decode(0x41, 0x36, Cat(Var(22224), new byte[] { 0x5F, 0, 0 }, new byte[200], mark, Var(4631))) == null, "a mark far away is something else");

    Check(Decode(0x00, 0x8D, Cat(Var(4242), new byte[6])) is SelfHint { Entity: 4242 }, "self hint");
    // Stat updates, captured: one group of u32 values (kind 1), of u64 values (kind 2), or both (kind 3).
    Check(Decode(0x00, 0x8D, Convert.FromHexString("C67D020100F15C000000000000")) is SelfHint { Entity: 16070, Hp: 23_793, Mana: null, Anyone: true }, "a stat update gives your HP");
    Check(Decode(0x00, 0x8D, Convert.FromHexString("B80E01010624B20B00")) is SelfHint { Entity: 1848, Anyone: false } && Decode(0x00, 0x8D, Convert.FromHexString("AFF10102010024B20B0000000000")) is SelfHint { Entity: 30895, Anyone: true }, "an HP-only update, sent for monsters too, doesn't name you");
    Check(Decode(0x00, 0x8D, Convert.FromHexString("CC53010101CF0F0000")) is SelfHint { Entity: 10700, Mana: 4_047, Hp: null }, "a stat update gives your mana");
    Check(Decode(0x00, 0x8D, Cat(Var(3867), new byte[] { 1, 1, 3 }, BitConverter.GetBytes(126_800))) is SelfHint { Stamina: 126_800, Mana: null }, "a stat update gives your stamina");
    Check(Decode(0x00, 0x8D, Cat(Var(3867), new byte[] { 3, 1, 6 }, BitConverter.GetBytes(365_375), new byte[] { 1, 0 }, BitConverter.GetBytes(23_875L))) is SelfHint { Hp: 23_875, Stamina: null }, "both groups in one update");
    Check(Decode(0x00, 0x8D, Convert.FromHexString("9B1E0301089A1000000107B380000000000000")) is SelfHint { Entity: 3867, MaxMana: 4_250, MaxHp: 32_947, Hp: null }, "a buff sends the new maximums");
    Check(Decode(0x00, 0x8D, Cat(Convert.FromHexString("9B1E0301089A1000000107B380000000000000"), new byte[1])) is SelfHint { Entity: 3867, MaxHp: null, MaxMana: null }, "an update that doesn't add up keeps only the entity");

    // Damage-over-time ticks, from two captured in A2Tools DPS Meter's tests.
    static byte[] FromHex(string hex) => Convert.FromHexString(hex);
    Check(Decode(0x05, 0x38, FromHex("812A0ABDD1019002BB12270733329312" + "00")) is SkillHits { Hits: [{ Actor: 26813, Target: 5377, Damage: 51, Skill: 1_200_012, Dot: true, Crit: false }] }, "a burn tick is damage over time");
    Check(Decode(0x05, 0x38, FromHex("F3B7020EA17B020854D6514D01C3414A07D780D100")) is SkillHits { Hits: [{ Actor: 15777, Damage: 77, Skill: 13_730_007, Dot: true }] }, "a tick into a shield still counts");
    Check(Decode(0x05, 0x38, FromHex("812A09BDD1019002BB12270733329312" + "00")) is not SkillHits, "a healing tick is no damage");
    Check(Decode(0x05, 0x38, FromHex("812A0A812A9002BB12270733329312" + "00")) == null, "a tick on oneself is no damage");
    Check(Decode(0x05, 0x38, FromHex("E404099C72DD2D29D46E49AC9B0128FDBB00")) is ShieldChanged { Target: 612, Effect: 5853, Skill: 12_320_000, Remaining: 19_884 }, "a shield's size when cast");
    Check(Decode(0x05, 0x38, FromHex("E4040BBDBB04DD2D29D46E499560973B28FDBB00")) is ShieldChanged { Target: 612, Effect: 5853, Remaining: 12_309 }, "what a shield has left after a hit");
    Check(Decode(0x05, 0x38, FromHex("E4040BBDBB04DD2D29D46E499560973B28FDBB0000")) is not ShieldChanged, "a shield record that doesn't end where it should is not one");
    Check(Decode(0x1B, 0x56, FromHex("010100773F020000970000213370371505000000000000013A000000000000000000000000000B0000")) is BagChanged { Slots: [{ Item: 930_100_001, Count: 1_301 }] }, "bound Kinah's new total");
    Check(Decode(0x1B, 0x56, FromHex("010100A64F09000066000023337037670D0000000000000101000000000000000000000000000B0000")) is BagChanged { Slots: [{ Item: 930_100_003, Count: 3_431 }] }, "Abyss Points' new total");
    Check(Decode(0x1B, 0x56, FromHex("020200DA210200009A0000F1D2C31E0000000000000000012D00000000000000000000000000000E00010094E10600008000003F3370373CF40F000000000001000000000000000000000000004C0000"))
        is BagChanged { Slots: [{ Item: 516_150_001, Count: 0 }, { Item: 930_100_031, Count: 1_045_564 }] }, "a sale's settlement: the item leaves and Kinah rises, in one message");
    Check(Decode(0x1B, 0x56, FromHex("010100A64F09000066000023337037670D00000000000001010000000000")) == null, "a bag record cut short is not read");
    Check(Decode(0x1B, 0x56, FromHex("010000B8A80400003C0200BBEE65240200000000000000010A00000000000000000000000000290000")) is BagChanged { Slots: [{ Item: 610_660_027, Count: 2, Change: BagChange.New, Stack: 305_336 }] }, "a new stack and its id");
    Check(Decode(0x1B, 0x56, FromHex("01000185A5110000E3010037ADDB060100000000000000012E000000000842656971696F6E6700000000000000000000000000000000000000000000120000000001000000000000000000000000000000000300000000000000000000000000000000000000001D0000"))
        is BagChanged { Slots: [{ Item: 115_060_023, Count: 1, Change: BagChange.New }] }, "a crafted piece of gear, with its crafter's name");
    Check(Decode(0x1B, 0x56, FromHex("0401000F7C0E0000390200D11F952501000000000000000F2500000000000000000000000000000400010065BF0D00005802000BD9662410000000000000000F1C000000000000000000000000000400010042160D00001B02005D2B652448000000000000000F3A000000000000000000000000000400020058190D0000A00200F1B166240000000000000000012F000000000000000000000000000400"))
        is BagChanged { Slots: [{ Count: 1, Change: BagChange.Changed }, { Count: 16 }, { Count: 72 }, { Item: 610_710_001, Count: 0, Change: BagChange.Gone, Stack: 858_456 }] }, "four slots, the first a byte longer");
    Check(Decode(0x73, 0xE2, FromHex("00B7EE110000000000")) is RankPoints { Total: 1_175_223 }, "the Rank Points total");
    Check(Decode(0x2C, 0x38, FromHex("E4040100DD2D01")) is EffectsEnded { Target: 612, Effects: [5853] }, "an effect ends");
    Check(Decode(0x2C, 0x38, FromHex("E4040200DD2D0100D7330107")) is EffectsEnded { Effects: [5853, 6615] }, "several effects end at once");

    // HP: live records anywhere in a frame, the HP update and the spawn's HP.
    byte[] Live(int entity, int hp, byte kind = 2) => Cat(new byte[] { 0x8D }, Var(entity), new byte[] { kind, 1, (byte)(kind == 2 ? 0 : 1) }, BitConverter.GetBytes(hp), new byte[4]);
    Check(MessageDecoder.Healths(new(0x00, 0x8D, Live(5377, 123_456)[1..])) is [(5377, 123_456)], "a live HP record of its own");
    Check(MessageDecoder.Healths(new(0x04, 0x38, Cat(new byte[7], Live(5377, 900), new byte[3], Live(6000, 50)))) is [(5377, 900), (6000, 50)], "live HP records inside other messages");
    Check(MessageDecoder.Healths(new(0x00, 0x8D, Live(5377, 900, kind: 1)[1..])).Count == 0, "the player's own record is not an NPC's HP");
    Check(MessageDecoder.Healths(new(0x00, 0x8D, Cat(Var(5377), new byte[] { 2, 1, 0 }, BitConverter.GetBytes(900), new byte[] { 0, 0, 0, 7 }))).Count == 0, "a look-alike without the zero bytes is skipped");
    Check(Decode(0x1B, 0x92, Cat(Var(5377), Var(400), Var(1_000))) is EntityHealth { Entity: 5377, Hp: 400, MaxHp: 1_000 }, "an HP update");
    Check(Decode(0x41, 0x36, Cat(Var(777), new byte[] { 0x0C, 0, 0, 0x33, 0x0B, 0x20, 0, 0, 2, 9, 9 }, new byte[] { 1 }, Var(2_500_000), Var(2_500_000), new byte[4])) is NpcAppeared { Entity: 777, Npc: 2100019, Hp: 2_500_000, MaxHp: 2_500_000 }, "a spawn gives the NPC's HP");

    // Skill hits, in the layouts the game sends.
    IReadOnlyList<SkillHit>? Hits(params byte[][] parts) => (Decode(0x04, 0x38, Cat(parts)) as SkillHits)?.Hits;
    byte[] Head(int target, int layout, int actor, uint skill, byte uid = 0x05) => Cat(Var(target), Var(layout), Var(0), Var(actor), BitConverter.GetBytes(skill), new[] { uid }, Var(1));
    Check(Hits(Head(7, 4, 8, 12_000_000u, uid: 0x92), new byte[8], Var(15_000), Var(500), Var(1)) is [{ Actor: 8, Target: 7, Damage: 500 }], "uid byte above 127 does not hide the hit type");
    Check(Hits(Head(7, 4, 8, 12_000_000u), new byte[8], Var(15_000), Var(900), Var(1)) is [{ Damage: 900 }], "uid byte below 128 keeps the damage aligned");
    Check(Hits(Head(7, 4, 8, 12_000_000u), new byte[8], Var(0), Var(15_000), Var(60_876), Var(1)) is [{ Damage: 60_876 }], "a zero pad moves the damage past the power value");
    Check(Hits(Head(7, 6, 8, 12_000_000u), new byte[] { 4 }, Var(300), new byte[8], Var(15_000), Var(700)) is [{ Damage: 700 }], "layout 6 with a two-byte restoration value");
    Check(Hits(Head(7, 5, 8, 12_000_000u), new byte[12], Var(15_000), Var(650)) is [{ Damage: 650 }], "layout 5");
    Check(Hits(Head(7, 0x24, 8, 12_000_000u), new byte[8], Var(15_000), Var(1_000), Var(1), Var(2), Var(100), Var(200)) is [{ Damage: 1_000 }], "additional hits are already in the damage");
    Check(Hits(Head(7, 4, 8, 12_000_000u), new byte[8], Var(15_000), Var(100), Var(1), new byte[] { 1, 0 }, Head(9, 4, 8, 12_000_000u), new byte[8], Var(15_000), Var(200), Var(1)) is [{ Target: 7, Damage: 100 }, { Target: 9, Damage: 200 }], "an area skill's chained targets are all read");
    Check(Hits(Head(7, 4, 8, 1_500_000u), new byte[8], Var(15_000), Var(100), Var(1)) == null, "a creature's skill is not player damage");
    Check(Hits(Head(8, 4, 8, 12_000_000u), new byte[8], Var(15_000), Var(100), Var(1)) == null, "hitting oneself is a heal, not damage");
    Check(Hits(Head(7, 2, 8, 12_000_000u)) == null, "a miss carries no damage");
}

Console.WriteLine($"{checks} protocol checks passed.");
