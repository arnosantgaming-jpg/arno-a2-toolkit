using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArnoA2.Protocol;

namespace ArnoA2.App.Armory;

/// <summary>A character the official site's search found.</summary>
public sealed record Found(string Region, int ServerId, string ServerName, string CharacterId, string Name, int Level, PlayerClass? Class);

/// <summary>One stat and what it gives, such as "Attack increase +2.7%".</summary>
public sealed record StatLine(string Type, string Name, int Value, IReadOnlyList<string> Effects);

/// <summary>One equipped item: its slot, enchant level (+15) and breakthroughs.</summary>
public sealed record GearPiece(string Slot, int SlotNumber, string Name, int Enchant, int Exceed, string Grade);

/// <summary>A Daevanion board and how many of its nodes are open.</summary>
public sealed record Board(string Name, int Open, int Total);

/// <summary>A character's sheet as the official site shows it.</summary>
public sealed record Sheet(
    string Name, string ClassName, PlayerClass? Class, int Level, long Power, int? ItemLevel,
    string Server, string Race, string? Title,
    IReadOnlyList<StatLine> Stats, IReadOnlyList<GearPiece> Gear, IReadOnlyList<Board> Boards,
    string? Pet, int? PetLevel, string? Wing, int? WingEnchant);

/// <summary>What the toolkit last looked up, kept so the page shows it again without asking.</summary>
public sealed record Saved(Found Who, string Info, string Equipment, DateTimeOffset Fetched);

/// <summary>
/// Looks a character up on the official AION 2 site (aion2.plaync.com), the same public
/// pages its Character Search shows: stats, equipped gear, pet, wings and Daevanion boards.
/// Only the character's name, server and the site's own id for it are sent.
/// </summary>
public sealed class ArmoryClient
{
    /// <summary>The global service's regions: North America, Europe, Asia, Latin America.</summary>
    public static readonly string[] Regions = { "eu", "nae", "as", "la" };
    public static readonly Dictionary<string, string> RegionNames = new() { ["eu"] = "EU", ["nae"] = "NA", ["as"] = "Asia", ["la"] = "LatAm" };
    const string Site = "https://aion2.plaync.com", Search = "https://api-search.plaync.com/aion2global/search/v2/character";
    readonly HttpClient http;

    public ArmoryClient(HttpMessageHandler? handler = null)
    {
        http = handler == null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(15);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("arno-a2-toolkit");
    }

    /// <summary>Characters named exactly <paramref name="name"/>, in every region.</summary>
    public async Task<IReadOnlyList<Found>> Find(string name, CancellationToken cancel = default)
    {
        var found = new List<Found>();
        Exception? failed = null;
        foreach (string region in Regions)
        {
            try
            {
                string json = await Get($"{Search}?keyword={Uri.EscapeDataString(name)}&region={region}&localeInfo=en-US&size=100&page=1", cancel);
                found.AddRange(ParseSearch(json, region).Where(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !cancel.IsCancellationRequested)
            {
                failed ??= ex;
            }
        }

        // One region down still finds the others; all of them down is the site being away.
        if (found.Count == 0 && failed != null)
            throw failed;
        return found.OrderByDescending(f => f.Level).ToList();
    }

    /// <summary>The character's info and equipment, as the site gives them.</summary>
    public async Task<Saved> Load(Found who, DateTimeOffset now, CancellationToken cancel = default)
    {
        string query = $"region={who.Region}&lang=en-US&characterId={Uri.EscapeDataString(who.CharacterId)}&serverId={who.ServerId}";
        string info = await Get($"{Site}/api/character/info?{query}", cancel);
        string equipment = await Get($"{Site}/api/character/equipment?{query}", cancel);
        ParseSheet(info, equipment);
        return new Saved(who, info, equipment, now);
    }

    async Task<string> Get(string url, CancellationToken cancel)
    {
        using var response = await http.GetAsync(url, cancel);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new HttpRequestException("The official site doesn't know this character.", null, response.StatusCode);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancel);
    }

    /// <summary>The one that's you: the only one of your class, or the one on your server.
    /// Null when that can't be told apart.</summary>
    public static Found? Pick(IReadOnlyList<Found> all, PlayerClass? job, int? server)
    {
        var mine = job == null ? all : all.Where(f => f.Class == job).ToList();
        if (server != null && mine.Where(f => f.ServerId == server).ToList() is [var here])
            return here;
        return mine.Count == 1 ? mine[0] : all.Count == 1 ? all[0] : null;
    }

    public static IReadOnlyList<Found> ParseSearch(string json, string region)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<Found>();
        if (!doc.RootElement.TryGetProperty("list", out var items) || items.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var c in items.EnumerateArray())
        {
            string? id = Str(c, "characterId");
            if (id == null)
                continue;
            // The site marks the matched part of the name in <strong>.
            string name = Regex.Replace(Str(c, "name") ?? "", "<[^>]*>", "");
            int? pc = Int(c, "pcId");
            list.Add(new Found(Str(c, "region") ?? region, Int(c, "serverId") ?? 0, Str(c, "serverName") ?? "", Uri.UnescapeDataString(id), name, Int(c, "level") ?? 0,
                pc is { } p and > 0 ? PlayerClasses.FromRoster((uint)p) : null));
        }

        return list;
    }

    public static Sheet ParseSheet(string info, string equipment)
    {
        using var i = JsonDocument.Parse(info);
        using var e = JsonDocument.Parse(equipment);
        var profile = i.RootElement.GetProperty("profile");
        var stats = new List<StatLine>();
        int? itemLevel = null;
        if (i.RootElement.TryGetProperty("stat", out var stat) && stat.TryGetProperty("statList", out var statList) && statList.ValueKind == JsonValueKind.Array)
            foreach (var s in statList.EnumerateArray())
            {
                string type = Str(s, "type") ?? "";
                if (type == "ItemLevel")
                {
                    itemLevel = Int(s, "value");
                    continue;
                }

                var effects = s.TryGetProperty("statSecondList", out var second) && second.ValueKind == JsonValueKind.Array
                    ? second.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToList() : new List<string>();
                stats.Add(new StatLine(type, Str(s, "name") ?? type, Int(s, "value") ?? 0, effects));
            }

        var boards = new List<Board>();
        if (i.RootElement.TryGetProperty("daevanion", out var daevanion) && daevanion.TryGetProperty("boardList", out var boardList) && boardList.ValueKind == JsonValueKind.Array)
            foreach (var b in boardList.EnumerateArray())
                boards.Add(new Board(Str(b, "name") ?? "", Int(b, "openNodeCount") ?? 0, Int(b, "totalNodeCount") ?? 0));

        var gear = new List<GearPiece>();
        var root = e.RootElement;
        if (root.TryGetProperty("equipment", out var eq) && eq.TryGetProperty("equipmentList", out var items) && items.ValueKind == JsonValueKind.Array)
            foreach (var g in items.EnumerateArray())
                if (Str(g, "name") is { } name)
                    gear.Add(new GearPiece(Str(g, "slotPosName") ?? "", Int(g, "slotPos") ?? 0, name, Int(g, "enchantLevel") ?? 0, Int(g, "exceedLevel") ?? 0, Str(g, "grade") ?? ""));

        string? pet = null, wing = null;
        int? petLevel = null, wingEnchant = null;
        if (root.TryGetProperty("petwing", out var petwing))
        {
            if (petwing.TryGetProperty("pet", out var p) && p.ValueKind == JsonValueKind.Object)
                (pet, petLevel) = (Str(p, "name"), Int(p, "level"));
            if (petwing.TryGetProperty("wing", out var w) && w.ValueKind == JsonValueKind.Object)
                (wing, wingEnchant) = (Str(w, "name"), Int(w, "enchantLevel"));
        }

        int? pcId = Int(profile, "pcId");
        return new Sheet(
            Str(profile, "characterName") ?? "", Str(profile, "className") ?? "", pcId is { } pc and > 0 ? PlayerClasses.FromRoster((uint)pc) : null,
            Int(profile, "characterLevel") ?? 0, profile.TryGetProperty("combatPower", out var cp) && cp.TryGetInt64(out long power) ? power : 0, itemLevel,
            Str(profile, "serverName") ?? "", Str(profile, "raceName") ?? "", Str(profile, "titleName"),
            stats, gear.OrderBy(g => g.SlotNumber).ToList(), boards, pet, petLevel, wing, wingEnchant);
    }

    /// <summary>"MainHand" → "Main hand", "Earring2" → "Earring".</summary>
    public static string SlotName(string slot)
    {
        string words = Regex.Replace(slot.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'), "(?<=[a-z])(?=[A-Z])", " ");
        return words.Length == 0 ? "Slot" : words[..1].ToUpperInvariant() + words[1..].ToLowerInvariant();
    }

    static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static int? Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : null;

    static string SheetFile(string folder, string name, int server) => Path.Combine(folder, "sheets", $"{server}-{Uri.EscapeDataString(name.ToLowerInvariant())}.json");

    /// <summary>The last lookup of a character, by name and, when known, server; or null.</summary>
    public static Saved? LoadSaved(string folder, string name, int? server)
    {
        try
        {
            string dir = Path.Combine(folder, "sheets");
            var found = Directory.Exists(dir)
                ? Directory.GetFiles(dir, "*-" + Uri.EscapeDataString(name.ToLowerInvariant()) + ".json")
                    .Select(f => JsonSerializer.Deserialize<Saved>(File.ReadAllText(f)))
                    .Where(s => s != null && string.Equals(s.Who.Name, name, StringComparison.OrdinalIgnoreCase) && (server == null || s.Who.ServerId == server))
                    .OrderByDescending(s => s!.Fetched).FirstOrDefault()
                : null;
            // A lookup from before sheets were kept per character.
            return found ?? (LoadSaved(folder) is { } old && string.Equals(old.Who.Name, name, StringComparison.OrdinalIgnoreCase) && (server == null || old.Who.ServerId == server) ? old : null);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The last lookup, or null.</summary>
    public static Saved? LoadSaved(string folder)
    {
        try
        {
            string path = Path.Combine(folder, "character.json");
            return File.Exists(path) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Keep(string folder, Saved saved)
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "sheets"));
            File.WriteAllText(Path.Combine(folder, "character.json"), JsonSerializer.Serialize(saved));
            File.WriteAllText(SheetFile(folder, saved.Who.Name, saved.Who.ServerId), JsonSerializer.Serialize(saved));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // shown again next time it's looked up
        }
    }
}
