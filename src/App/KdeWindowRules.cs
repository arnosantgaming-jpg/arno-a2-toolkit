using System.Diagnostics;

namespace ArnoA2.App;

/// <summary>
/// KWin puts a borderless game that covers the screen in the fullscreen layer, above any
/// "keep above" window, so the overlays need a forced Overlay layer rule (the same fix
/// A2Tools DPS Meter applies). Keys are KWin's (rulesettings.kcfg): rule 2 = Force,
/// match 1 = exact, 2 = substring. KWin deletes groups not listed in General/rules, so
/// ours are appended to the existing list and nothing is removed.
/// </summary>
public static class KdeWindowRules
{
    const string Class = "arno-a2-toolkit";
    public const string TrackerTitle = "Arno's A2 Toolkit · pets", MiniMapTitle = "Arno's A2 Toolkit · mini-map", MeterTitle = "Arno's A2 Toolkit · DPS meter", ResourceTitle = "Arno's A2 Toolkit · resources", CubeTitle = "Arno's A2 Toolkit · hidden cubes", PingTitle = "Arno's A2 Toolkit · ping", BarsTitle = "Arno's A2 Toolkit · HP and mana", SessionTitle = "Arno's A2 Toolkit · session", ItemLogTitle = "Arno's A2 Toolkit · item log", SubtitleTitle = "Arno's A2 Toolkit · subtitles", AlertTitle = "Arno's A2 Toolkit · cube alert";
    /// <summary>Raised when a rule is added, so the toolkit adds it for those who had the old set.</summary>
    public const int Version = 5;
    static readonly (string Group, (string Key, string Value)[] Entries)[] Rules =
    {
        ("arno-a2-toolkit-minimap", new[]
        {
            ("Description", "Arno's A2 Toolkit mini-map above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", MiniMapTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2"),
            // Clicking the overlay leaves keyboard focus with the game.
            ("acceptfocus", "false"), ("acceptfocusrule", "2"),
            ("skipswitcher", "true"), ("skipswitcherrule", "2"), ("skiptaskbar", "true"), ("skiptaskbarrule", "2")
        }),
        ("arno-a2-toolkit-meter", new[]
        {
            ("Description", "Arno's A2 Toolkit DPS meter above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", MeterTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2"),
            // Clicking the overlay leaves keyboard focus with the game.
            ("acceptfocus", "false"), ("acceptfocusrule", "2"),
            ("skipswitcher", "true"), ("skipswitcherrule", "2"), ("skiptaskbar", "true"), ("skiptaskbarrule", "2")
        }),
        ("arno-a2-toolkit-ping", new[]
        {
            ("Description", "Arno's A2 Toolkit ping above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", PingTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2"),
            // Clicking the overlay leaves keyboard focus with the game.
            ("acceptfocus", "false"), ("acceptfocusrule", "2"),
            ("skipswitcher", "true"), ("skipswitcherrule", "2"), ("skiptaskbar", "true"), ("skiptaskbarrule", "2")
        }),
        ("arno-a2-toolkit-bars", new[]
        {
            ("Description", "Arno's A2 Toolkit HP and mana bars above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", BarsTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2"),
            // Clicking the overlay leaves keyboard focus with the game.
            ("acceptfocus", "false"), ("acceptfocusrule", "2"),
            ("skipswitcher", "true"), ("skipswitcherrule", "2"), ("skiptaskbar", "true"), ("skiptaskbarrule", "2")
        }),
        ("arno-a2-toolkit-session", new[]
        {
            ("Description", "Arno's A2 Toolkit session gains above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", SessionTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2"),
            // Clicking the overlay leaves keyboard focus with the game.
            ("acceptfocus", "false"), ("acceptfocusrule", "2"),
            ("skipswitcher", "true"), ("skipswitcherrule", "2"), ("skiptaskbar", "true"), ("skiptaskbarrule", "2")
        }),
        ("arno-a2-toolkit-item-log", new[]
        {
            ("Description", "Arno's A2 Toolkit item log above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", ItemLogTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2"),
            // Clicking the overlay leaves keyboard focus with the game.
            ("acceptfocus", "false"), ("acceptfocusrule", "2"),
            ("skipswitcher", "true"), ("skipswitcherrule", "2"), ("skiptaskbar", "true"), ("skiptaskbarrule", "2")
        }),
        ("arno-a2-toolkit-subtitles", new[]
        {
            ("Description", "Arno's A2 Toolkit live subtitles above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", SubtitleTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2"),
            // Clicking the overlay leaves keyboard focus with the game.
            ("acceptfocus", "false"), ("acceptfocusrule", "2"),
            ("skipswitcher", "true"), ("skipswitcherrule", "2"), ("skiptaskbar", "true"), ("skiptaskbarrule", "2")
        }),
        ("arno-a2-toolkit-cube-alert", new[]
        {
            ("Description", "Arno's A2 Toolkit alerts above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", AlertTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2"),
            ("acceptfocus", "false"), ("acceptfocusrule", "2"),
            ("skipswitcher", "true"), ("skipswitcherrule", "2"), ("skiptaskbar", "true"), ("skiptaskbarrule", "2")
        }),
        ("arno-a2-toolkit-pets", new[]
        {
            ("Description", "Arno's A2 Toolkit pets above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", TrackerTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2")
        }),
        ("arno-a2-toolkit-resources", new[]
        {
            ("Description", "Arno's A2 Toolkit resources above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", ResourceTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2")
        }),
        ("arno-a2-toolkit-cubes", new[]
        {
            ("Description", "Arno's A2 Toolkit hidden cubes above fullscreen games (added by Arno's A2 Toolkit)"),
            ("wmclass", Class), ("wmclassmatch", "1"), ("wmclasscomplete", "false"),
            ("title", CubeTitle), ("titlematch", "1"),
            ("layer", "overlay"), ("layerrule", "2"), ("above", "true"), ("aboverule", "2")
        })
    };

    public static bool Available => (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Contains("KDE", StringComparison.OrdinalIgnoreCase);

    public static bool Installed()
    {
        string listed = Run("kreadconfig6", "--file", "kwinrulesrc", "--group", "General", "--key", "rules");
        return Rules.All(r => listed.Split(',').Contains(r.Group));
    }

    public static void Install()
    {
        string listed = Run("kreadconfig6", "--file", "kwinrulesrc", "--group", "General", "--key", "rules").Trim();
        var groups = listed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        foreach (var (group, entries) in Rules)
        {
            foreach (var (key, value) in entries)
                Run("kwriteconfig6", "--file", "kwinrulesrc", "--group", group, "--key", key, value);
            if (!groups.Contains(group))
                groups.Add(group);
        }

        Run("kwriteconfig6", "--file", "kwinrulesrc", "--group", "General", "--key", "rules", string.Join(",", groups));
        Run("kwriteconfig6", "--file", "kwinrulesrc", "--group", "General", "--key", "count", groups.Count.ToString());
        Run("qdbus6", "org.kde.KWin", "/KWin", "reconfigure");
    }

    static string Run(string program, params string[] args)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException(program + " did not start.");
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit(5000);
        if (process.ExitCode != 0)
            throw new IOException(program + " failed: " + process.StandardError.ReadToEnd().Trim());
        return output;
    }
}
