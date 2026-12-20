using ArnoA2.App.Map;
using ArnoA2.Protocol;
using Avalonia.Controls;
using Avalonia.Media;

namespace ArnoA2.App;

public enum GearSet
{
    PvE,
    PvP
}

/// <summary>When to switch gear sets, and the game's key for each set.</summary>
public sealed class GearSettings
{
    public bool Abyss { get; set; } = true;
    public GearSet AbyssSet { get; set; } = GearSet.PvP;
    public bool Expedition { get; set; } = true;
    public GearSet ExpeditionSet { get; set; } = GearSet.PvE;
    /// <summary>Switching to PvP mode asks for the PvP set, back to PvE the PvE set.</summary>
    public bool Mode { get; set; } = true;
    public string PveKey { get; set; } = "Home";
    public string PvpKey { get; set; } = "Page Up";
    /// <summary>Press the set's key in the game, not only say which. A software macro, so off
    /// until you turn it on.</summary>
    public bool PressKeys { get; set; }

    public bool Any => Abyss || Expedition || Mode;
    public string KeyOf(GearSet set) => set == GearSet.PvP ? PvpKey : PveKey;
}

/// <summary>A reason to change set: what happened and the set it calls for.</summary>
public sealed record GearSwitch(string Reason, GearSet Set, bool ZoneChange);

/// <summary>
/// Watches for the moments a set should change: entering the Abyss (its zone, or its map
/// recognised from the creatures around), entering an expedition, and switching PvP or PvE
/// mode. Each zone calls for its set once.
/// </summary>
public sealed class GearWatch
{
    int zone;
    bool abyssCalled;

    // Expeditions are instances numbered in the 600000s: Krao Cave was 600002 on 2026-11-21.
    // Only that one has been seen, so the range is an assumption.
    public static bool IsExpedition(int zone) => zone is >= 600_000 and < 700_000;

    public GearSwitch? See(Message message, int? self, GearSettings on)
    {
        switch (message)
        {
            case ZoneEntered entered when entered.Zone != zone:
                zone = entered.Zone;
                abyssCalled = false;
                if (on.Abyss && WorldMaps.RegionOfZone(zone) == "abyss")
                {
                    abyssCalled = true;
                    return new("Abyss", on.AbyssSet, true);
                }

                return on.Expedition && IsExpedition(zone) ? new("Expedition", on.ExpeditionSet, true) : null;
            case CombatMode mode when mode.Entity == self && on.Mode:
                return mode.Pvp ? new("PvP mode", GearSet.PvP, false) : new("PvE mode", GearSet.PvE, false);
        }

        return null;
    }

    /// <summary>The Abyss can be entered under zones that don't name it; its map, once
    /// recognised, does.</summary>
    public GearSwitch? Region(string? region, GearSettings on)
    {
        if (!on.Abyss || abyssCalled || region != "abyss")
            return null;
        abyssCalled = true;
        return new("Abyss", on.AbyssSet, false);
    }

    public static string Text(GearSwitch change, GearSettings on, bool pressed) =>
        $"{change.Reason}: " + (pressed ? $"switched to your {change.Set} set ({on.KeyOf(change.Set)})" : $"switch to your {change.Set} set — {on.KeyOf(change.Set)}");
}

public sealed class GearSettingsPanel : UserControl
{
    public GearSettingsPanel(GearSettings saved, Action save)
    {
        var sets = new[] { "PvE", "PvP" };
        var keys = GameKeys.Names.ToArray();
        Control SetChoice(string label, GearSet value, Action<GearSet> changed) => Ui.Choice(label, sets, value.ToString(), v =>
        {
            changed(Enum.Parse<GearSet>(v));
            save();
        });

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Ui.Heading("Your sets"));
        panel.Children.Add(Ui.Choice("PvE set key", keys, saved.PveKey, v =>
        {
            saved.PveKey = v;
            save();
        }));
        panel.Children.Add(Ui.Choice("PvP set key", keys, saved.PvpKey, v =>
        {
            saved.PvpKey = v;
            save();
        }));
        panel.Children.Add(Ui.Note("The keys you gave your gear sets in the game's key settings."));
        panel.Children.Add(Ui.Heading("When to switch"));
        panel.Children.Add(Ui.Toggle("Entering the Abyss", saved.Abyss, v =>
        {
            saved.Abyss = v;
            save();
        }));
        panel.Children.Add(SetChoice("Set for the Abyss", saved.AbyssSet, v => saved.AbyssSet = v));
        panel.Children.Add(Ui.Toggle("Entering an expedition", saved.Expedition, v =>
        {
            saved.Expedition = v;
            save();
        }));
        panel.Children.Add(SetChoice("Set for expeditions", saved.ExpeditionSet, v => saved.ExpeditionSet = v));
        panel.Children.Add(Ui.Toggle("Switching PvP or PvE mode (PvP mode → PvP set, PvE mode → PvE set)", saved.Mode, v =>
        {
            saved.Mode = v;
            save();
        }));
        panel.Children.Add(Ui.Note("Each one tells you with a sound and a note on screen. Expeditions are recognised by their zone number, and only Krao Cave has been seen so far."));
        panel.Children.Add(Ui.Heading("Press the key for me"));
        panel.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#3A1414")),
            BorderBrush = new SolidColorBrush(Color.Parse("#D04040")),
            BorderThickness = new Avalonia.Thickness(1),
            CornerRadius = new Avalonia.CornerRadius(6),
            Padding = new Avalonia.Thickness(12, 8),
            Child = new TextBlock
            {
                Text = "Warning: this counts as a software macro. The toolkit sends a key press to the game, which the game's rules may not allow, and it can put your account at risk. Everything else in the toolkit only reads.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.Parse("#FFB4B4")),
                FontSize = 12.5
            }
        });
        panel.Children.Add(Ui.Toggle("Press the set's key in the game (software macro)", saved.PressKeys, v =>
        {
            saved.PressKeys = v;
            save();
        }));
        panel.Children.Add(Ui.Note(GameKeys.Available
            ? "It presses only while the game window is in front, a few seconds after a zone loads. If the game isn't in front, the note asks you to press it instead."
            : "Pressing keys needs an X11 or XWayland display, which isn't available here, so only the note is shown."));
        Content = panel;
    }
}
