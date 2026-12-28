using ArnoA2.App;
using ArnoA2.Protocol;
using ArnoA2.Tracker;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]

// The subtitles start this program again to run Whisper on its own.
if (args.Length > 0 && args[0] == SpeechProcess.Flag)
    return SpeechProcess.Run(args);

// Renders every window with a synthetic session and checks the basics. Usage: AppTests <output folder>
string output = Path.GetFullPath(args.Length > 0 ? args[0] : "test-results/app");
Directory.CreateDirectory(output);
string data = Path.Combine(output, "data");
if (Directory.Exists(data))
    Directory.Delete(data, true);
AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
int checks = 0;
void Check(bool ok, string what)
{
    checks++;
    if (!ok)
        throw new Exception("FAILED: " + what);
}

// Capitalised labels keep their words in Tag.
string Text(Control c) => string.Join("\n", c.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Tag is string words ? t.Text + "\n" + words : t.Text));
void Save(Window w, string name)
{
    for (int i = 0; i < 3; i++)
        Dispatcher.UIThread.RunJobs();
    using var frame = w.CaptureRenderedFrame() ?? throw new Exception("no frame");
    frame.Save(Path.Combine(output, name), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
}

var game = GameData.Instance;
int dratona = game.Pets.Values.Single(p => p.Name == "Dratona").Id;
int spirit = game.Pets.Values.Single(p => p.Name == "Ancient Spirit").Id;
var store = new Store(data);
var state = new AppState(store, null, daemonPath: null);
var now = DateTimeOffset.UtcNow;
// A login: collection, character, a few rewards, a position in Verteron near Eastern Cantas Valley.
var engine = state.Engine;
var collection = new CollectionSnapshot(0, new Dictionary<int, int> { [dratona] = 2, [spirit] = 1 }, new Dictionary<int, int> { [dratona] = 40, [spirit] = 22 });
engine.Collection.Apply(collection, now);
foreach (var (pet, souls) in new[] { (dratona, 3), (spirit, 2) })
{
    engine.Collection.Gain(pet, souls);
    engine.Recent.Touch(pet, "", now, true);
    engine.Session.Souls(pet, souls, now);
}

state.Positions.Observe(new ZoneEntered(1010, -72190f, -69614f), null, now);
var maps = new MapHub(state, data);
var petMap = new PetLayer(state, maps);
var tracker = new TrackerWindow(state, petMap);
tracker.Show();
Save(tracker, "tracker.png");
Check(Text(tracker).Contains("Dratona") && Text(tracker).Contains("43/75") && Text(tracker).Contains("Session: 5 souls") && Text(tracker).Contains("Cogni"), "tracker lists recent pets with type, souls and the session");

var finder = new Window { Width = 640, Height = 760, Content = new FinderPanel(state, petMap, () => { }) };
finder.Show();
finder.GetVisualDescendants().OfType<TextBox>().First().Text = "Dratona";
Dispatcher.UIThread.RunJobs();
Save(finder, "finder.png");
Check(Text(finder).Contains("Souls from:") && Text(finder).Contains("3 pets"), "finder searches and shows sources");

string home = Path.Combine(output, "adopt");
if (Directory.Exists(home))
    Directory.Delete(home, true);
Directory.CreateDirectory(Path.Combine(home, "arno-dps-meter", "history"));
File.WriteAllText(Path.Combine(home, "arno-dps-meter", "history", "boss-1.json"), "{}");
AppState.Adopt(home);
Check(File.Exists(Path.Combine(home, "arno-a2-toolkit", "meter", "history", "boss-1.json")) && File.Exists(Path.Combine(home, "arno-dps-meter", "history", "boss-1.json")), "first run copies saved data and leaves the old apps theirs");
File.WriteAllText(Path.Combine(home, "arno-a2-toolkit", "meter", "history", "boss-1.json"), "newer");
AppState.Adopt(home);
Check(File.ReadAllText(Path.Combine(home, "arno-a2-toolkit", "meter", "history", "boss-1.json")) == "newer", "later starts do not copy over the toolkit's data");

var hub = new HubWindow(state, maps);
hub.Show();
Save(hub, "hub.png");
Check(Text(hub).Contains("DPS Meter") && Text(hub).Contains("Pet Tracker") && Text(hub).Contains("Hidden Cube Tracker") && !Text(hub).Contains("Coming soon"), "the main window lists the tools");
Check(Text(hub).Contains("Server Ping") && Text(hub).Contains("Mini-map"), "the ping overlay and the mini-map have switches");
Check(Text(hub).Contains("Today at a glance") && Text(hub).Contains("Next up") && Text(hub).Contains("No fight saved yet"), "the main window opens on Home, honest about what it hasn't seen");
Check(Text(hub).Contains("Over the game") && Text(hub).Contains("Fade when idle") && Text(hub).Contains("Lock"), "Home has the card for every overlay at once");
Check(Text(hub).Contains("Monitor") && Text(hub).Contains("Where each was put"), "the card picks which monitor the overlays sit on");
{
    // From a 2560x1440 screen to a 1920x1080 one to its right: corners stay corners, the middle stays the middle.
    var big = new PixelRect(0, 0, 2560, 1440);
    var small = new PixelRect(2560, 0, 1920, 1080);
    var size = new PixelSize(300, 200);
    Check(HubWindow.Carry(new PixelPoint(2260, 0), size, big, small) == new PixelPoint(4180, 0)
        && HubWindow.Carry(new PixelPoint(0, 1240), size, big, small) == new PixelPoint(2560, 880)
        && HubWindow.Carry(new PixelPoint(1130, 620), size, big, small) == new PixelPoint(3370, 440),
        "moving to another monitor keeps each overlay in the same place on it");
    Check(HubWindow.Carry(new PixelPoint(2260, 1240), size, small, big) is var back && back.X <= 2560 - 300 && back.Y <= 1440 - 200, "an overlay never lands off the screen");
}
Check(HubWindow.Faded(100, 15, TimeSpan.FromMinutes(5), false, false) == 1 && HubWindow.Faded(40, 15, TimeSpan.FromSeconds(5), false, false) == 1
    && Math.Abs(HubWindow.Faded(40, 15, TimeSpan.FromSeconds(20), false, false) - 0.4) < 1e-9 && HubWindow.Faded(40, 15, TimeSpan.FromSeconds(20), true, false) == 1
    && HubWindow.Faded(40, 15, TimeSpan.FromSeconds(20), false, true) == 1, "overlays fade only when idle long enough, and come back when pointed at or arranged");
bool wasLocked = hub.Locked;
hub.ToggleLock();
Check(hub.Locked != wasLocked && HubSettings.Load(Path.GetDirectoryName(store.Folder)!).Locked == hub.Locked, "lock switches and is remembered");
hub.ToggleLock();
{
    string fightsHome = Path.Combine(output, "home-fights");
    if (Directory.Exists(fightsHome))
        Directory.Delete(fightsHome, true);
    var fightStore = new ArnoA2.Meter.Store(fightsHome);
    ArnoA2.Meter.FightPlayer Fighter(int id, string name, PlayerClass job, double dps, double share, bool you = false) => new(id, name, job, you, (long)(dps * 120), 300, 90_000, dps, share, Array.Empty<ArnoA2.Meter.FightSkill>());
    fightStore.Save(new ArnoA2.Meter.FightRecord("boss-test", DateTimeOffset.Now.AddMinutes(-3), 120, "Decaying Durvati", true, true, 30_000_000,
        new[] { Fighter(1, "Arno", PlayerClass.Gladiator, 98_000, 0.39, true), Fighter(2, "aerind", PlayerClass.Ranger, 87_000, 0.35), Fighter(3, "s4i", PlayerClass.Assassin, 40_000, 0.16), Fighter(4, "silly", PlayerClass.Cleric, 25_000, 0.10) }));
    var fightState = new AppState(store, fightStore, daemonPath: null);
    var fightHub = new HubWindow(fightState, maps);
    fightHub.Show();
    for (int i = 0; i < 5; i++)
        Dispatcher.UIThread.RunJobs();
    Save(fightHub, "home.png");
    fightHub.Height = 1000;
    Dispatcher.UIThread.RunJobs();
    Save(fightHub, "home-tall.png");
    Check(Text(fightHub).Contains("Decaying Durvati") && Text(fightHub).Contains("aerind") && Text(fightHub).Contains("killed"), "Home shows the last fight with its players");
    fightHub.Close();

    // The fight log: filters narrow it, and deleting takes fights away for good.
    fightStore.Save(new ArnoA2.Meter.FightRecord("boss-try", DateTimeOffset.Now.AddMinutes(-30), 45, "Decaying Durvati", true, false, 9_000_000, new[] { Fighter(1, "Arno", PlayerClass.Gladiator, 70_000, 1, true) }));
    fightStore.Save(new ArnoA2.Meter.FightRecord("boss-old", DateTimeOffset.Now.AddDays(-12), 200, "Broodkeeper Nayatman", true, true, 70_000_000, new[] { Fighter(1, "Arno", PlayerClass.Gladiator, 90_000, 1, true) }));
    var history = new ArnoA2.App.Dps.HistoryPanel(fightState);
    var historyHost = new Window { Width = 760, Height = 520, Content = history };
    historyHost.Show();
    Dispatcher.UIThread.RunJobs();
    Check(Text(history).Contains("3 fights") && Text(history).Contains("Broodkeeper Nayatman"), "the fight log lists the bosses fought");
    history.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content as string == "Kills").IsChecked = true;
    history.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource is string[] d && d.Contains("Last 7 days")).SelectedIndex = 2;
    Dispatcher.UIThread.RunJobs();
    Save(historyHost, "fight-log-filters.png");
    Check(Text(history).Contains("1 of 3 fights") && !Text(history).Contains("Broodkeeper Nayatman"), "kills and the last 7 days narrow the fight log");
    fightState.Meter.Delete(new[] { "boss-try", "../hub" });
    Check(!File.Exists(Path.Combine(fightsHome, "history", "boss-try.json")) && File.Exists(Path.Combine(fightsHome, "history", "boss-old.json")) && fightState.Meter.History.Count == 2, "deleting a fight removes only it, and an id can't reach outside the history");
    // DPS over the fight: the average so far ends at the fight's DPS; the last 5 s shows bursts.
    var rates = ArnoA2.App.Dps.DpsChart.Rates(new long[] { 100, 300, 0, 0, 0, 0, 600 }, 8, recent: false);
    Check(rates[0] == 100 && rates[1] == 200 && Math.Abs(rates[6] - 1000 / 7.0) < 1e-9 && Math.Abs(rates[7] - 125) < 1e-9, "the average so far, past the end of a short timeline too");
    var burst = ArnoA2.App.Dps.DpsChart.Rates(new long[] { 100, 300, 0, 0, 0, 0, 600 }, 7, recent: true);
    Check(burst[4] == 80 && burst[5] == 60 && burst[6] == 120, "the last five seconds drop what came before them");
    Check(ArnoA2.App.Dps.DpsChart.Step(0) == 1 && ArnoA2.App.Dps.DpsChart.Step(130_000) == 50_000 && ArnoA2.App.Dps.DpsChart.Step(7) == 2, "round axis steps");
    Check(ArnoA2.App.Dps.DpsChart.TimeStep(120) == 30 && ArnoA2.App.Dps.DpsChart.TimeStep(45) == 10 && ArnoA2.App.Dps.DpsChart.TimeStep(600) == 120, "time marks on round times");
    long[] Wave(int seconds, double size, double phase) => Enumerable.Range(0, seconds).Select(i => (long)(size * (1 + 0.6 * Math.Sin(i / 9.0 + phase)) * (i % 17 == 0 ? 2.2 : 1))).ToArray();
    ArnoA2.Meter.FightPlayer Timed(int id, string name, PlayerClass job, double size, double phase, bool you = false)
    {
        var line = Wave(120, size, phase);
        long damage = line.Sum();
        return new(id, name, job, you, damage, 400, 90_000, damage / 120.0, 0, Array.Empty<ArnoA2.Meter.FightSkill>(), Timeline: line);
    }
    var timedPlayers = new[] { Timed(1, "Arno", PlayerClass.Gladiator, 98_000, 0, true), Timed(2, "aerind", PlayerClass.Ranger, 87_000, 1.5), Timed(3, "s4i", PlayerClass.Assassin, 40_000, 3), Timed(4, "silly", PlayerClass.Cleric, 25_000, 4.5) };
    long timedTotal = timedPlayers.Sum(p => p.Damage);
    var timedFight = new ArnoA2.Meter.FightRecord("boss-timed", DateTimeOffset.Now, 120, "Decaying Durvati", true, true, timedTotal, timedPlayers.Select(p => p with { Share = p.Damage / (double)timedTotal }).ToArray());
    var chartLog = new ArnoA2.App.Dps.HistoryPanel(fightState);
    var chartHost = new Window { Width = 760, Height = 560, Content = chartLog };
    chartHost.Show();
    chartLog.Open(timedFight);
    for (int i = 0; i < 4; i++)
        Dispatcher.UIThread.RunJobs();
    Save(chartHost, "fight-chart.png");
    var drawn = chartHost.GetVisualDescendants().OfType<ArnoA2.App.Dps.DpsChart>().SingleOrDefault();
    Check(drawn is { HasData: true } && Text(chartHost).Contains("DPS over the fight") && Text(chartHost).Contains("Last 5 s"), "a fight shows DPS over the fight, with a switch to the last five seconds");
    drawn!.Recent = true;
    Dispatcher.UIThread.RunJobs();
    Save(chartHost, "fight-chart-recent.png");
    chartLog.Open(timedFight with { Players = timedPlayers.Select(p => p with { Timeline = null }).ToArray() });
    Dispatcher.UIThread.RunJobs();
    Check(Text(chartHost).Contains("saved before the toolkit kept one"), "an older fight says it has no chart instead of an empty one");
    chartHost.Close();
    historyHost.Close();
}
var cubeFile = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../../data/CubeSpots.json"))).RootElement;
var firstRegion = cubeFile.EnumerateObject().First();
var firstGroup = firstRegion.Value[0];
float cubeX = (float)firstGroup.GetProperty("Spots")[0][0].GetDouble(), cubeY = (float)firstGroup.GetProperty("Spots")[0][1].GetDouble();
byte[] CubeBody(int size, int at, float x, float y)
{
    var body = new byte[size];
    BitConverter.TryWriteBytes(body.AsSpan(at), x);
    BitConverter.TryWriteBytes(body.AsSpan(at + 4), y);
    return body;
}

var cubeWatch = new CubeWatch();
var cubeTime = DateTimeOffset.UnixEpoch;
var sighting = cubeWatch.See(new(0x34, 0x36, CubeBody(55, 9, cubeX, cubeY)), cubeTime);
Check(sighting != null && sighting.Region == firstRegion.Name && sighting.Area == firstGroup.GetProperty("Area").GetString(), "a cube message on a cube spot is a sighting");
Check(cubeWatch.See(new(0x34, 0x36, CubeBody(55, 9, cubeX, cubeY)), cubeTime.AddSeconds(8)) == null, "the same cube alerts once");
Check(cubeWatch.See(new(0x34, 0x36, CubeBody(55, 9, cubeX, cubeY)), cubeTime.AddMinutes(2)) != null, "a later cube on that spot alerts again");
var otherWatch = new CubeWatch();
Check(otherWatch.See(new(0x1E, 0x56, CubeBody(55, 9, cubeX, cubeY)), cubeTime) == null, "another message kind is not a sighting");
Check(otherWatch.See(new(0x34, 0x36, CubeBody(59, 9, cubeX, cubeY)), cubeTime) == null, "another size is not a sighting");
Check(otherWatch.See(new(0x34, 0x36, CubeBody(55, 5, cubeX, cubeY)), cubeTime) == null, "a position elsewhere in the message is not a sighting");
Check(otherWatch.See(new(0x34, 0x36, CubeBody(55, 9, cubeX + 200, cubeY)), cubeTime) == null, "something 2 m from a spot is not a cube");
Check(HubWindow.CubeText("Owllau", 12.4) == "Hidden Cube: Owllau, 12 m away" && HubWindow.CubeText("Owllau", null) == "Hidden Cube: Owllau", "the alert says where the cube is");
var cubeNote = new AlertWindow("Hidden Cube: Owllau, 12 m away", ToolTheme.Cubes);
cubeNote.Show();
Dispatcher.UIThread.RunJobs();
Check(cubeNote.Title == KdeWindowRules.AlertTitle && cubeNote.Topmost && Text(cubeNote).Contains("Owllau"), "the alert stays on top");
Save(cubeNote, "cube-alert.png");
cubeNote.Close();
// Timed events: 08:00 UTC, when a rift opened on Global.
var events = new EventAlerts { Shugo = true, AirRaid = true, Rift = true, Minutes = 2 };
var noon = DateTimeOffset.Parse("2026-11-15T08:00:00Z");
Check(GameEvents.StartingAt(noon, events).SequenceEqual(new[] { GameEvents.Shugo, GameEvents.Rift }), "17:00 on Global has the Shugo Festival and a rift");
Check(GameEvents.StartingAt(noon.AddMinutes(30), events).SequenceEqual(new[] { GameEvents.AirRaid }), "half past has the Dimensional Invasion");
Check(!GameEvents.StartingAt(noon.AddHours(1), events).Contains(GameEvents.Rift), "rifts are three hours apart");
Check(GameEvents.StartingAt(noon.AddHours(1), new EventAlerts { Rift = true, RiftHour = 0 }).Contains(GameEvents.Rift)
    && !GameEvents.StartingAt(noon, new EventAlerts { Rift = true, RiftHour = 0 }).Any(), "another server's rift hours can be chosen");
Check(GameEvents.RiftTimes(2, TimeSpan.FromHours(5.5)) == "01:30, 04:30, 07:30 … every 3 hours" && GameEvents.RiftTimes(0, TimeSpan.Zero) == "00:00, 03:00, 06:00 … every 3 hours", "the rift choices read in this PC's time");
Check(GameEvents.NextStock(DateTimeOffset.Parse("2026-11-16T04:32:00Z")) == DateTimeOffset.Parse("2026-11-16T05:00:00Z") && GameEvents.NextStock(DateTimeOffset.Parse("2026-11-16T05:00:00Z")) == DateTimeOffset.Parse("2026-11-16T06:00:00Z"), "the merchant's stock changes on the hour");
Check(!GameEvents.StartingAt(noon, new EventAlerts { Rift = true }).Contains(GameEvents.Shugo), "only the chosen events alert");
var due = GameEvents.Due(noon.AddMinutes(-2).AddSeconds(-1), noon.AddMinutes(-2), events);
Check(due is [{ Names: [GameEvents.Shugo, GameEvents.Rift] }] && due[0].Start == noon, "the alert comes the chosen minutes before");
Check(GameEvents.Due(noon.AddMinutes(-2), noon.AddMinutes(-2).AddSeconds(1), events).Count == 0, "and only once");
Check(GameEvents.Due(noon.AddHours(-5), noon.AddMinutes(10), events).Count == 0, "after a long sleep old events are not announced");
Check(GameEvents.Next(GameEvents.AirRaid, noon.AddMinutes(1), events) == noon.AddMinutes(30) && GameEvents.Next(GameEvents.Shugo, noon, events) == noon, "the next start is found");
Check(GameEvents.Text(new[] { GameEvents.Shugo, GameEvents.Rift }, 2) == "Shugo Festival and Spacetime Rift in 2 min" && GameEvents.Text(new[] { GameEvents.AirRaid }, 0) == "Dimensional Invasion starts now", "the alert says what starts when");
var eventPanel = new Window { Width = 620, Height = 520, Content = new EventSettingsPanel(events, () => { }) };
eventPanel.Show();
Dispatcher.UIThread.RunJobs();
Check(Text(eventPanel).Contains("Spacetime Rift") && Text(eventPanel).Contains("Next, on this PC's clock"), "the event alerts page lists the events and when they're next");
Save(eventPanel, "event-alerts.png");
eventPanel.Close();
var gearOn = new GearSettings();
var watch = new GearWatch();
Check(watch.See(new ZoneEntered(20, null, null), 1848, gearOn) is { Reason: "Abyss", Set: GearSet.PvP, ZoneChange: true } && watch.See(new ZoneEntered(20, null, null), 1848, gearOn) == null && watch.Region("abyss", gearOn) == null, "entering the Abyss asks for the PvP set, once");
Check(watch.See(new ZoneEntered(600_002, null, null), 1848, gearOn) is { Reason: "Expedition", Set: GearSet.PvE } && watch.See(new ZoneEntered(1010, null, null), 1848, gearOn) == null, "entering an expedition asks for the PvE set");
Check(watch.See(new ZoneEntered(77, null, null), 1848, gearOn) == null && watch.Region("abyss", gearOn) is { Set: GearSet.PvP, ZoneChange: false } && watch.Region("abyss", gearOn) == null, "the Abyss is also recognised by its map");
Check(watch.See(new CombatMode(1848, true), 1848, gearOn) is { Set: GearSet.PvP } && watch.See(new CombatMode(1848, false), 1848, gearOn) is { Set: GearSet.PvE } && watch.See(new CombatMode(555, true), 1848, gearOn) == null, "your PvP or PvE mode asks for that set; others' don't");
Check(watch.See(new CombatMode(1848, true), 1848, new GearSettings { Mode = false }) == null && new GearWatch().See(new ZoneEntered(20, null, null), 1, new GearSettings { Abyss = false }) == null, "each trigger can be turned off");
Check(GearWatch.Text(new("Abyss", GearSet.PvP, true), gearOn, false) == "Abyss: switch to your PvP set — Page Up" && GearWatch.Text(new("PvE mode", GearSet.PvE, false), gearOn, true) == "PvE mode: switched to your PvE set (Home)", "the note names the set and its key");
Check(!gearOn.PressKeys && GameKeys.Names.Contains("Home") && GameKeys.Names.Contains("Page Up") && !GameKeys.Press("No such key"), "pressing keys is off by default");
var gearPanel = new Window { Width = 620, Height = 760, Content = new GearSettingsPanel(gearOn, () => { }) };
gearPanel.Show();
Dispatcher.UIThread.RunJobs();
Check(Text(gearPanel).Contains("software macro") && Text(gearPanel).Contains("Entering an expedition"), "the gear sets page warns that pressing keys is a macro");
Save(gearPanel, "gear-sets.png");
gearPanel.Close();
float[] Tone(double seconds, float level) => Enumerable.Range(0, (int)(seconds * SpeechCutter.Rate)).Select(i => level * MathF.Sin(i * 0.12f)).ToArray();
var cutter = new SpeechCutter();
var heardPhrases = cutter.Feed(Tone(1, 0.001f)).Concat(cutter.Feed(Tone(1.5, 0.3f))).Concat(cutter.Feed(Tone(1, 0.001f))).ToList();
Check(heardPhrases.Count == 1 && heardPhrases[0].Length is > 28_000 and < 40_000, "speech between pauses comes out as one phrase");
Check(cutter.Feed(Tone(0.1, 0.3f)).Concat(cutter.Feed(Tone(1.2, 0.001f))).Count() == 0, "a click is too short to be a phrase");
Check(new SpeechCutter().Feed(Tone(14, 0.3f)).Count == 1, "a long stretch of speech is cut at 8 seconds");
var quietCutter = new SpeechCutter();
var quietPhrases = quietCutter.Feed(Tone(1, 0.0002f)).Concat(quietCutter.Feed(Tone(1.5, 0.008f))).Concat(quietCutter.Feed(Tone(1, 0.0002f))).ToList();
Check(quietPhrases.Count == 1 && Math.Abs(quietPhrases[0].Max(Math.Abs) - 0.8f) < 0.01f, "speech at a low system volume is heard and raised to a normal level");
Check(SubtitleService.Clean("*thud*") == "" && SubtitleService.Clean("-") == "" && SubtitleService.Clean("[Music] ♪") == "" && SubtitleService.Clean("- I didn't do that. - Me neither.") == "I didn't do that. Me neither." && SubtitleService.Clean("-좀 봐주세요. *gunshot*") == "좀 봐주세요.", "sounds Whisper describes are left out");
Check(SubtitleLanguages.Same("ko", "ko") && SubtitleLanguages.Same("zh", "zh-CN") && !SubtitleLanguages.Same("ko", "en"), "a line already in the subtitle language isn't sent to Google");
var google = new FakeHttp("{\"data\":{\"translations\":[{\"translatedText\":\"Enemy coming right, focus fire together\",\"detectedSourceLanguage\":\"ko\"}]}}");
Check(await SubtitleService.Translate("적 오른쪽으로 온다", "en", "test-key", google) == "Enemy coming right, focus fire together" && google.Sent.Contains("target=en") && google.Sent.Contains("key=test-key"), "Google's translation is read");
Check(await SubtitleService.Translate("x", "en", "bad-key", new FakeHttp("{\"error\":{}}", System.Net.HttpStatusCode.Forbidden)) == null, "a refused key gives no translation");
var groqHttp = new ScriptedHttp((200, "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"Enemy coming right\"}}]}"));
var groqAnswer = await CloudTranslators.Translate("Groq", "적 오른쪽으로 온다", "English", "gk", "openai/gpt-oss-120b", groqHttp);
Check(groqAnswer.Text == "Enemy coming right" && groqHttp.Sent[0].Auth == "Bearer gk" && groqHttp.Sent[0].Body.Contains("\"reasoning_effort\":\"low\"") && groqHttp.Sent[0].Body.Contains("적 오른쪽으로 온다") && groqHttp.Sent[0].Url.EndsWith("/chat/completions"), "Groq's translation is read, with little reasoning");
var groqRetry = new ScriptedHttp((400, "{\"error\":{\"message\":\"reasoning_effort not supported\"}}"), (200, "{\"choices\":[{\"message\":{\"content\":\"<think>hmm</think>Fall back\"}}]}"));
Check((await CloudTranslators.Translate("Groq", "빠져", "English", "gk", "openai/gpt-oss-20b", groqRetry)).Text == "Fall back" && groqRetry.Sent.Count == 2 && !groqRetry.Sent[1].Body.Contains("reasoning_effort"), "Groq is asked again without reasoning when it refuses it, and written-out thinking is dropped");
var geminiHttp = new ScriptedHttp((200, "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"thinking…\",\"thought\":true},{\"text\":\"Healers, fall back\"}]}}]}"));
var geminiAnswer = await CloudTranslators.Translate("Gemini", "힐러 뒤로 빠져", "English", "mk", "gemini-3.5-flash-lite", geminiHttp);
Check(geminiAnswer.Text == "Healers, fall back" && geminiHttp.Sent[0].Key == "mk" && !geminiHttp.Sent[0].Url.Contains("mk") && geminiHttp.Sent[0].Url.Contains("gemini-3.5-flash-lite:generateContent"), "Gemini's translation is read without its thinking, the key kept out of the address");
var limited = await CloudTranslators.Translate("Gemini", "x", "English", "mk", "gemini-3.5-flash-lite", new ScriptedHttp((429, "{}")));
Check(limited.Text == null && limited.Problem.Contains("free limit"), "a used-up free limit is explained");
var groqModels = await CloudTranslators.Models("Groq", "gk", new ScriptedHttp((200, "{\"data\":[{\"id\":\"openai/gpt-oss-120b\",\"active\":true},{\"id\":\"whisper-large-v3\",\"active\":true},{\"id\":\"qwen/qwen3.6-27b\",\"active\":true},{\"id\":\"old-model\",\"active\":false}]}")));
Check(groqModels != null && groqModels.SequenceEqual(new[] { "openai/gpt-oss-120b", "qwen/qwen3.6-27b" }), "Groq's chat models are listed, without speech or retired ones");
var geminiModels = await CloudTranslators.Models("Gemini", "mk", new ScriptedHttp((200, "{\"models\":[{\"name\":\"models/gemini-3.5-flash-lite\",\"supportedGenerationMethods\":[\"generateContent\"]},{\"name\":\"models/text-embedding-004\",\"supportedGenerationMethods\":[\"embedContent\"]},{\"name\":\"models/gemini-3.8-flash\",\"supportedGenerationMethods\":[\"generateContent\",\"countTokens\"]}]}")));
Check(geminiModels != null && geminiModels.SequenceEqual(new[] { "gemini-3.5-flash-lite", "gemini-3.8-flash" }), "Gemini's models that write text are listed");
Check(CloudTranslators.Pick("Gemini", "gemini-gone", new[] { "gemini-3.1-flash-lite", "gemini-3.9-flash-lite", "gemini-4.0-flash-lite-preview", "gemini-3.8-flash" }) == "gemini-3.9-flash-lite"
    && CloudTranslators.Pick("Groq", "qwen/qwen3.6-27b", groqModels) == "qwen/qwen3.6-27b" && CloudTranslators.Pick("Groq", "gone", groqModels) == "openai/gpt-oss-120b", "a model that's gone is replaced by a good one still offered");
Check(new SubtitleSettings().Translator == "Groq" && SubtitleLanguages.NameOf("ja") == "Japanese" && ModelFile.Translation.Size == "2.5 GB" && ModelFile.Speech.Size == "574 MB", "translation choices and model sizes");
string localModels = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "arno-a2-toolkit");
// Off the window's thread, as in the toolkit, while the test window keeps running.
T Wait<T>(Func<Task<T>> work)
{
    var running = Task.Run(work);
    while (!running.IsCompleted)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(20);
    }

    return running.Result;
}

SpeechProcess.Command = () => new System.Diagnostics.ProcessStartInfo("sh") { ArgumentList = { "-c", "exit 134" } };
Check(Wait(() => Throws<SpeechStopped>(() => SpeechProcess.Start("model", true, "auto", CancellationToken.None))), "a speech helper that dies at start is noticed");
SpeechProcess.Command = () => new System.Diagnostics.ProcessStartInfo("sh") { ArgumentList = { "-c", "echo '{\"ready\":true}'; head -c 8 >/dev/null; echo 'ggml_vulkan: Device memory allocation of size 1 failed. ErrorOutOfDeviceMemory' >&2; exit 134" } };
string dyingWhy = Wait(async () =>
{
    using var dying = await SpeechProcess.Start("model", true, "auto", CancellationToken.None);
    try
    {
        await dying.Recognise(new float[16000], CancellationToken.None);
        return "";
    }
    catch (SpeechStopped e)
    {
        return e.Message;
    }
});
Check(dyingWhy.Contains("ran out of memory"), "a speech helper that runs out of graphics memory mid-phrase is noticed, not the toolkit's end");

SpeechProcess.Command = () => new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!);
// Whisper itself, on the processor: slow, so only when asked for.
if (ModelFile.Speech.On(localModels) && Environment.GetEnvironmentVariable("WHISPER_TEST") == "1")
{
    var quietResult = Wait(async () =>
    {
        using var helper = await SpeechProcess.Start(ModelFile.Speech.Path(localModels), false, "auto", CancellationToken.None);
        return await helper.Recognise(new float[16000 * 2], CancellationToken.None);
    });
    Check(quietResult.Parts.All(p => p.Length < 40), "the speech helper loads Whisper and answers a phrase");
}

if (ModelFile.Translation.On(localModels))
{
    using var translator = new LocalTranslator(ModelFile.Translation.Path(localModels));
    // The toolkit translates off the window's thread; here too, while the test window keeps running.
    var translating = Task.Run(() => translator.Translate("적 오른쪽으로 온다 다 같이 집중 공격", "English", CancellationToken.None));
    while (!translating.IsCompleted)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(50);
    }

    string? local = translating.Result;
    Check(local is not null && local.Contains("right", StringComparison.OrdinalIgnoreCase) && !local.Contains("<"), "translating on this PC: " + local);
}
var subtitleLook = new SubtitleSettings();
var subtitleWindow = new SubtitleWindow(subtitleLook, () => "Listening to vesktop", (_, _) => { });
subtitleWindow.Show();
subtitleWindow.Add(new("적 오른쪽으로 온다 다 같이 집중 공격", "ko", "Enemy coming from the right, everyone focus fire", DateTimeOffset.UtcNow));
subtitleWindow.Add(new("힐러 뒤로 빠져", "ko", "Healers, fall back", DateTimeOffset.UtcNow));
Dispatcher.UIThread.RunJobs();
Check(Text(subtitleWindow).Contains("Healers, fall back") && Text(subtitleWindow).Contains("힐러 뒤로 빠져"), "subtitles show the translation over what was said");
Save(subtitleWindow, "subtitles.png");
subtitleWindow.Add(new("왼쪽 막아", "ko", null, DateTimeOffset.UtcNow, Id: 7, Pending: true));
Check(Text(subtitleWindow).Contains("왼쪽 막아 …"), "what was said shows before its translation arrives");
subtitleWindow.Add(new("왼쪽 막아", "ko", "Block the left", DateTimeOffset.UtcNow, Id: 7));
Check(Text(subtitleWindow).Contains("Block the left") && !Text(subtitleWindow).Contains("왼쪽 막아 …"), "the translation takes the place of its line");
subtitleWindow.Close();
var subtitlePanel = new Window { Width = 620, Height = 1100, Content = new SubtitleSettingsPanel(subtitleLook, () => null, () => { }, () => { }, () => { }) };
subtitlePanel.Show();
Dispatcher.UIThread.RunJobs();
Check(Text(subtitlePanel).Contains("All sound") && Text(subtitlePanel).Contains("Translate with") && Text(subtitlePanel).Contains("Only the recognised text goes to Google") && Text(subtitlePanel).Contains("Subtitles in"), "the subtitles page says what goes to Google");
Save(subtitlePanel, "subtitle-settings.png");
var logFolder = Path.Combine(output, "subtitle-log");
if (Directory.Exists(logFolder))
    Directory.Delete(logFolder, true);
var subtitleLog = new SubtitleLog(logFolder);
var heardAt = new DateTimeOffset(DateTime.Today.AddHours(21).AddMinutes(4).AddSeconds(12));
subtitleLog.Note("Listening to vesktop", heardAt);
subtitleLog.Add(new SubtitleLine("적 오른쪽으로 온다 다 같이 집중 공격", "ko", "Enemy coming from the right, everyone focus fire", heardAt.AddSeconds(3)));
subtitleLog.Add(new SubtitleLine("Healers back", "en", null, heardAt.AddSeconds(9)));
subtitleLog.Note("Restarting speech recognition (the graphics card ran out of memory)…", heardAt.AddSeconds(20));
string todayLog = subtitleLog.Read(DateTime.Today);
Check(todayLog == "21:04:12  · Listening to vesktop\n21:04:15  [ko] 적 오른쪽으로 온다 다 같이 집중 공격\n          → Enemy coming from the right, everyone focus fire\n21:04:21  [en] Healers back\n21:04:32  · Restarting speech recognition (the graphics card ran out of memory)…\n",
    "the subtitle log keeps each line with its time and translation, and what happened: " + todayLog);
File.WriteAllText(subtitleLog.PathOf(DateTime.Today.AddDays(-40)), "old\n");
File.WriteAllText(subtitleLog.PathOf(DateTime.Today.AddDays(-3)), "recent\n");
subtitleLog.Prune(30, DateTime.Today);
Check(subtitleLog.Days().SequenceEqual(new[] { DateTime.Today, DateTime.Today.AddDays(-3) }), "days past the ones kept are deleted");
var subtitleLogPage = new Window { Width = 620, Height = 700, Content = new SubtitleLogPanel(subtitleLog, subtitleLook, () => { }) };
subtitleLogPage.Show();
Dispatcher.UIThread.RunJobs();
Check(subtitleLogPage.GetVisualDescendants().OfType<TextBox>().Any(t => t.Text?.Contains("Enemy coming from the right") == true), "the log page shows today's lines");
Save(subtitleLogPage, "subtitle-log.png");
subtitleLogPage.Close();
subtitlePanel.Close();
hub.OpenPing();
var pingWindow = new PingWindow(state, null, null, (_, _) => { });
pingWindow.Show();
Dispatcher.UIThread.RunJobs();
Check(pingWindow.Title == KdeWindowRules.PingTitle && Text(pingWindow).Contains("PING") && Text(pingWindow).Contains("—"), "the ping overlay waits for a reading");
Save(pingWindow, "ping.png");
pingWindow.Close();
var look = new SessionLook();
var sessionWindow = new SessionWindow(state, look, () => { }, null, null, (_, _) => { });
sessionWindow.Show();
Dispatcher.UIThread.RunJobs();
Check(sessionWindow.Title == KdeWindowRules.SessionTitle && Text(sessionWindow).Contains("SESSION") && Text(sessionWindow).Contains("Kinah") && Text(sessionWindow).Contains("Rank Points"), "the session window lists the currencies");
Save(sessionWindow, "session.png");
look.Hidden.Add("Kinah");
sessionWindow.Layout();
sessionWindow.Layout();
Dispatcher.UIThread.RunJobs();
Check(!Text(sessionWindow).Split("\n").Contains("Kinah") && Text(sessionWindow).Contains("Bound Kinah") && Text(sessionWindow).Contains("SESSION") && Text(sessionWindow).Contains("Abyss Points"), "the open window lays out again when a currency is hidden");
look.Hidden.Clear();
sessionWindow.Close();
look.Columns = 2;
look.Hidden.Add("Bound Kinah");
look.Size = "Large";
var sessionGrid = new SessionWindow(state, look, () => { }, null, null, (_, _) => { });
sessionGrid.Show();
Dispatcher.UIThread.RunJobs();
Check(!Text(sessionGrid).Contains("Bound Kinah") && Text(sessionGrid).Contains("Abyss Points"), "a hidden currency is left out");
Save(sessionGrid, "session-grid.png");
sessionGrid.Close();
look.Columns = 4;
var sessionStrip = new SessionWindow(state, look, () => { }, null, null, (_, _) => { });
sessionStrip.Show();
Dispatcher.UIThread.RunJobs();
Check(sessionStrip.Bounds.Width > 2.5 * sessionStrip.Bounds.Height, "one row puts the session time in front");
Save(sessionStrip, "session-strip.png");
sessionStrip.Close();
var itemNow = DateTimeOffset.UtcNow;
foreach (var (slot, at) in new[]
{
    (new BagSlot(610_660_027, 2, BagChange.New, 305_336), 0), (new BagSlot(610_610_014, 1, BagChange.New, 1_005_925), 20), (new BagSlot(115_060_023, 1, BagChange.New, 1_156_485), 40),
    (new BagSlot(930_100_031, 412_615, BagChange.Changed, 1_161_768), 50), (new BagSlot(930_100_031, 413_291, BagChange.Changed, 1_161_768), 51),
    (new BagSlot(419_430_400, 4_294_967_296, BagChange.New, 1_200_000), 52)
})
    state.Meter.Items.Saw(slot, itemNow.AddSeconds(at));
var itemLook = new ItemLogLook();
var itemWindow = new ItemLogWindow(state, itemLook, () => { }, null, null, (_, _) => { });
itemWindow.Show();
Dispatcher.UIThread.RunJobs();
Check(itemWindow.Title == KdeWindowRules.ItemLogTitle && Text(itemWindow).Contains("Ruby Gemstone") && Text(itemWindow).Contains("Fine Odyle") && Text(itemWindow).Contains("+676"), "the item log names what was obtained");
Check(!Text(itemWindow).Contains("Item 419430400") && ItemLogWindow.Listed(state.Meter.Items.Items, itemLook).All(p => ItemTable.Known(p.Item.Item)), "the item log leaves out numbers the item list doesn't know");
Save(itemWindow, "item-log.png");
itemLook.HiddenTypes.Add("Currency");
itemLook.HiddenGrades.Add("Rare");
itemWindow.Refresh(true);
Dispatcher.UIThread.RunJobs();
Check(!Text(itemWindow).Contains("Kina") && !Text(itemWindow).Contains("Fine Odyle") && Text(itemWindow).Contains("Ruby Gemstone"), "the item log filters by type and grade");
itemWindow.Close();
itemLook.Reset();
Check(itemLook is { Lines: 10, Times: true, HiddenGrades.Count: 0, HiddenTypes.Count: 0 }, "the item log's layout resets");
Check(ItemTable.Count > 9000 && ItemTable.Get(610_660_027) is { Name: "Ruby Gemstone", Type: "Materials", Grade: "Common" } && ItemTable.Get(930_100_031).Type == "Currency" && ItemTable.Get(534_660_160).Type == "Pets and souls"
    && ItemTable.Get(115_060_023).Type == "Gear" && ItemTable.Get(530_126_003).Type == "Consumables" && ItemTable.Get(1).Name == "Item 1", "item names, types and grades");
Check(ItemTable.Grades.All(g => ItemTable.ColorOf(g.Grade) == g.Color) && ItemTable.ColorOf("nonsense") == "#C3C3C3", "each grade has its colour");
look.Reset();
Check(look is { Columns: 1, Rates: true, Size: "Medium", Hidden.Count: 0 }, "the layout resets to how it first looks");
Check(SessionWindow.Cell(0, 2) == (0, 0) && SessionWindow.Cell(1, 2) == (0, 1) && SessionWindow.Cell(2, 2) == (1, 0) && SessionWindow.Cell(3, 4) == (0, 3) && SessionWindow.Cell(3, 1) == (3, 0), "currencies fill each row before the next");
Check(ArnoA2.Meter.SessionGains.Tracked.All(t => SessionWindow.Colors.ContainsKey(t.Name)) && SessionWindow.Colors["Kinah"] != SessionWindow.Colors["Bound Kinah"], "each currency has its own colour");
Check(PingWindow.Reading(42) == "42 ms" && PingWindow.Reading(null) == "—", "the ping reads in milliseconds");
Check(PingWindow.Tint(79) != PingWindow.Tint(80) && PingWindow.Tint(149) != PingWindow.Tint(150) && PingWindow.Tint(null) != PingWindow.Tint(1), "the ping is coloured by how good it is");
hub.OpenPets();
hub.OpenMeter();
Dispatcher.UIThread.RunJobs();
Save(hub, "hub-launched.png");
Check(Text(hub).Contains("Fight log") && Text(hub).Contains("Pet Tracker"), "the chosen tool shows its shortcut");
Check(UpdateCheck.Newer("{\"tag_name\":\"v0.4.0\"}", "0.3.0") is { Version: "0.4.0", Page: "https://github.com/arnosantgaming-jpg/arno-a2-toolkit/releases/tag/v0.4.0" }, "a newer release is offered");
Check(UpdateCheck.Newer("{\"tag_name\":\"v0.3.0\"}", "0.3.0") == null && UpdateCheck.Newer("{\"tag_name\":\"v0.2.9\"}", "0.3.0") == null, "the same or an older release is not offered");
Check(UpdateCheck.Newer("{\"tag_name\":\"v1.0.0/../../evil\"}", "0.3.0") == null && UpdateCheck.Newer("{\"message\":\"Not Found\"}", "0.3.0") == null && UpdateCheck.Newer("[]", "0.3.0") == null && UpdateCheck.Newer("<html>", "0.3.0") == null, "odd answers are ignored");
{
    string folder = Path.Combine(data, "update-test");
    Directory.CreateDirectory(folder);
    string exe = Path.Combine(folder, "app.exe"), incoming = exe + ".new";
    File.WriteAllText(exe, "old");
    File.WriteAllText(incoming, "new");
    File.WriteAllText(exe + ".old", "older");
    SelfUpdate.Swap(exe, incoming);
    Check(File.ReadAllText(exe) == "new" && File.ReadAllText(exe + ".old") == "old" && !File.Exists(incoming), "an update swaps the exe and keeps the old one aside");
    bool refused = false;
    try
    {
        SelfUpdate.Swap(exe, incoming);
    }
    catch (FileNotFoundException)
    {
        refused = true;
    }

    Check(refused && File.ReadAllText(exe) == "new", "a failed swap leaves the working exe in place");
    string sum = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("new")));
    Check(SelfUpdate.Checksum(sum.ToUpperInvariant() + "  app.exe\n") == sum && SelfUpdate.Checksum("not found") == null && SelfUpdate.Checksum("") == null, "a checksum line is read, and anything else refused");
    File.WriteAllText(incoming, "tampered");
    Check(SelfUpdate.Matches(exe, sum) && !SelfUpdate.Matches(incoming, sum), "a download must match its checksum");
    Check(new AvailableUpdate("1.2.3", "https://github.com/a/b/releases/tag/v1.2.3").Downloads == "https://github.com/a/b/releases/download/v1.2.3", "release files are found from the release page");
    Check(!SelfUpdate.Possible, "the plain Linux build doesn't update itself");
}

Check(!Text(hub).Contains("Update to v"), "no update prompt until a newer release is found");
hub.OfferUpdate(new("9.9.9", "https://github.com/arnosantgaming-jpg/arno-a2-toolkit/releases/tag/v9.9.9"));
Dispatcher.UIThread.RunJobs();
Check(Text(hub).Contains("Update to v9.9.9"), "a newer release shows the update prompt");
Save(hub, "hub-update.png");
hub.ShowDrawer(HubWindow.PhoneDrawer);
for (int i = 0; i < 5; i++)
    Dispatcher.UIThread.RunJobs();
Check(Text(hub).Contains("Open the map to phones"), "the menu's Phone Map opens the phone switch");
Save(hub, "hub-phone-drawer.png");
hub.ShowDrawer(HubWindow.MeterDrawer);
Thread.Sleep(400);
Save(hub, "hub-meter-drawer.png");
Check(Text(hub).Contains("Background opacity"), "the meter's settings open in a drawer");
hub.ShowDrawer(HubWindow.MapDrawer);
Thread.Sleep(400);
Save(hub, "hub-map-drawer.png");
Check(Text(hub).Contains("Open in window") && Text(hub).Contains("Best spots"), "the map opens in a drawer");
hub.ShowDrawer(HubWindow.FinderDrawer);
Thread.Sleep(400);
Save(hub, "hub-pets-drawer.png");
Check(Text(hub).Contains("pets"), "the finder opens in a drawer");
hub.OpenResources();
Dispatcher.UIThread.RunJobs();
Check(Text(hub).Contains("Resource Tracker") && Text(hub).Contains("Hidden Cube Tracker"), "the Resource Tracker launches from its card");
hub.ShowDrawer(HubWindow.EventsDrawer);
Thread.Sleep(400);
Save(hub, "hub-events-drawer.png");
Check(Text(hub).Contains("Event Alerts") && Text(hub).Contains("Shugo Festival"), "the event alerts open in a drawer from the menu");
foreach (var (key, file) in new[] { (HubWindow.GearDrawer, "hub-gear.png"), (HubWindow.SubtitlesPage, "hub-subtitles.png"), (HubWindow.SubtitleLogPage, "hub-subtitle-log.png") })
{
    hub.ShowDrawer(key);
    Thread.Sleep(300);
    Save(hub, file);
}

Check(Text(hub).Contains("Keep a log"), "the subtitles' log opens on its tab in the hub");
hub.ShowDrawer(HubWindow.ResourceDrawer);
Thread.Sleep(400);
Save(hub, "hub-resource-drawer.png");
Check(Text(hub).Contains("Resource Tracker") && Text(hub).Contains("Settings") && Text(hub).Contains("Shellfish"), "the Resource Tracker's settings open in a drawer");
hub.ShowDrawer(HubWindow.ResourceMapDrawer);
Thread.Sleep(400);
Save(hub, "hub-resource-map.png");
Check(Text(hub).Contains("Gather") && Text(hub).Contains("Best spots") && Text(hub).Contains("nodes"), "the resource map opens in a drawer with ranked nodes");
hub.OpenCubes();
Dispatcher.UIThread.RunJobs();
hub.ShowDrawer(HubWindow.CubeDrawer);
Thread.Sleep(400);
Save(hub, "hub-cube-drawer.png");
Check(Text(hub).Contains("Hidden Cube Tracker") && Text(hub).Contains("Settings") && Text(hub).Contains("Skip checked spots"), "the Hidden Cube Tracker's settings open in a drawer");
hub.ShowDrawer(HubWindow.CubeMapDrawer);
Thread.Sleep(400);
Save(hub, "hub-cube-map.png");
Check(Text(hub).Contains("Best spots") && Text(hub).Contains("spots"), "the cube map opens in a drawer with ranked spots");
{
    var barsLook = new BarSettings();
    int barsChanged = 0;
    var barsPanel = new BarsSettingsPanel(barsLook, () => barsChanged++);
    var barsHost = new Window { Width = 700, Height = 900, Content = barsPanel };
    barsHost.Show();
    Dispatcher.UIThread.RunJobs();
    Check(Text(barsPanel).Contains("Crimson") && Text(barsPanel).Contains("Below 30 %") && Text(barsPanel).Contains("Stamina bar"), "the bars' settings are on their page");
    barsHost.Close();
    var gainsLook = new SessionLook { Columns = 3 };
    var gainsPanel = new GainsSettingsPanel(gainsLook, () => { }, () => { });
    var gainsHost = new Window { Width = 700, Height = 900, Content = gainsPanel };
    gainsHost.Show();
    Dispatcher.UIThread.RunJobs();
    Check(Text(gainsPanel).Contains("Abyss Points") && Text(gainsPanel).Contains("Columns") && Text(gainsPanel).Contains("Reset session"), "Session Gains' settings are on their page");
    gainsHost.Close();
    var logPanel = new ItemLogSettingsPanel(new ItemLogLook(), () => { }, () => { });
    var logHost = new Window { Width = 700, Height = 900, Content = logPanel };
    logHost.Show();
    Dispatcher.UIThread.RunJobs();
    Check(Text(logPanel).Contains("Heroic") && Text(logPanel).Contains("Materials") && Text(logPanel).Contains("Clear log") && Text(logPanel).Contains("aion2data.com"), "the item log's settings are on their page");
    logHost.Close();
}

hub.OpenSession();
hub.OpenItemLog();
hub.OpenBars();
Dispatcher.UIThread.RunJobs();
foreach (var (key, shows) in new[] { ("session", "Currencies"), ("itemlog", "Grades"), ("bars", "Stamina") })
{
    hub.ShowDrawer(key == "session" ? HubWindow.SessionGainsPage : key == "itemlog" ? HubWindow.ItemLogPage : HubWindow.BarsPage);
    Thread.Sleep(300);
    Save(hub, $"hub-{key}-settings.png");
    Check(Text(hub).Contains(shows), $"the {key} overlay's settings open in the hub");
}

{
    // Arrange overlays lines a dropped overlay up with the screen and its neighbours.
    var screenArea = new PixelRect(0, 0, 1920, 1080);
    var meterBox = new PixelRect(24, 140, 300, 200);
    Check(OverlayArranger.Snap(new PixelRect(9, 352, 200, 100), new[] { meterBox }, screenArea, OverlayArranger.Reach) == new PixelPoint(0, 340), "an overlay dropped near the screen's edge and under another lines up with both");
    Check(OverlayArranger.Snap(new PixelRect(331, 600, 200, 100), new[] { meterBox }, screenArea, OverlayArranger.Reach) == new PixelPoint(324, 600), "an overlay dropped beside another meets its edge");
    Check(OverlayArranger.Snap(new PixelRect(700, 500, 200, 100), new[] { meterBox }, screenArea, OverlayArranger.Reach) == new PixelPoint(700, 500), "one dropped away from everything stays where it was put");
    Check(OverlayArranger.Snap(new PixelRect(1800, 1050, 200, 100), Array.Empty<PixelRect>(), screenArea, OverlayArranger.Reach) == new PixelPoint(1720, 980), "an overlay can't be left partly off the screen");

    hub.Arrange();
    Check(hub.Arranging.On, "the main window starts arranging");
    hub.Arrange();
    Check(!hub.Arranging.On, "and ends it again");

    var framed = new Window { Title = KdeWindowRules.SessionTitle, Width = 280, Height = 120, Content = new Border { Background = Avalonia.Media.Brushes.Black, Child = new TextBlock { Text = "Kinah +12,000", Foreground = Avalonia.Media.Brushes.White, Margin = new Thickness(16, 30) } } };
    framed.Show();
    var arranger = new OverlayArranger(() => new[] { framed });
    arranger.Start();
    for (int i = 0; i < 3; i++)
        Dispatcher.UIThread.RunJobs();
    Save(framed, "arrange-session.png");
    Check(arranger is { On: true, Count: 1 }, "Arrange overlays outlines every open overlay");
    arranger.Stop();
    Check(arranger is { On: false, Count: 0 }, "Done ends arranging and takes the outlines away");
    framed.Close();
}

hub.Close();

foreach (var key in ArnoA2.App.Map.WorldMaps.Order)
{
    var nodes = ArnoA2.App.Map.ResourceAtlas.Region(key);
    var worldMap = ArnoA2.App.Map.WorldMaps.All[key];
    var tiles = ArnoA2.App.Map.SpawnAtlas.Region(key).Tiles.Select(t => (t.Column, t.Row)).ToHashSet();
    int inside = nodes.Count(n => tiles.Contains(((int)(n.X * worldMap.Grid), (int)(n.Y * worldMap.Grid))));
    Check(nodes.Count > 200 && inside == nodes.Count, $"every {key} node lands on a map tile ({nodes.Count})");
}
Check(ArnoA2.App.Map.ResourceAtlas.Names.All(n => ArnoA2.App.Map.ResourceAtlas.Kinds.Any(k => k.Kind == n.Kind)), "every node name has a kind");

Directory.CreateDirectory(data);
var resources = new ResourceLayer(maps, data);
var gather = new ResourceWindow(resources);
gather.Show();
Dispatcher.UIThread.RunJobs();
maps.Accept(state.Positions.View(now));
Dispatcher.UIThread.RunJobs();
Save(gather, "resources.png");
Check(Text(gather).Contains("Odyle") && Text(gather).Contains("Shellfish") && Text(gather).Contains(" m "), "the Resource Tracker lists each kind with the closest node");
Check(resources.Hotspots.Count > 0 && resources.Target != null && resources.Guidance().Contains(" m "), "the Resource Tracker ranks nearby spots");
resources.Choose("Odyle", false);
Check(!resources.Shows("Odyle") && resources.Dots.Count > 0 && resources.Dots.Count < ArnoA2.App.Map.ResourceAtlas.Region("verteron").Count, "hiding a kind takes its dots off the map");
foreach (var kind in ArnoA2.App.Map.ResourceAtlas.Kinds.Select(k => k.Kind))
    resources.Choose(kind, false);
Check(resources.Hotspots.Count == 0 && resources.Guidance() == "Choose something to gather", "with nothing chosen the tool says so");
foreach (var kind in ArnoA2.App.Map.ResourceAtlas.Kinds.Select(k => k.Kind))
    resources.Choose(kind, true);
Check(resources.Dots.Select(d => d.Shape).Distinct().Count() == 7, "each kind of resource has its marker shape");
Check(petMap.Dots.All(d => d.Shape == MarkerShape.Paw), "pet spawns draw as paws");
Check(maps.Mini.Window == null && maps.Mini.Active.Contains(resources), "an open tool waits for the mini-map's switch");
maps.Mini.Switch(true);
gather.MiniMap!.StopCamera();
Dispatcher.UIThread.RunJobs();
Thread.Sleep(100);
Save(gather.MiniMap, "resource-minimap.png");
Check(maps.Mini.Active.Count == 2 && maps.Mini.Active[0] == petMap && maps.Mini.Active[1] == resources, "the pet tracker and the resource tracker share one mini-map, blue ring first");
var shared = gather.MiniMap;
gather.Close();
Dispatcher.UIThread.RunJobs();
Check(maps.Mini.Window == shared && maps.Mini.Active.Count == 1, "the mini-map stays for the tool still running");
tracker.Close();
maps.Mini.Switch(false);
Dispatcher.UIThread.RunJobs();
Check(gather.MiniMap == null && File.Exists(Path.Combine(data, "resource-settings.json")), "closing the tool closes its mini-map and saves");
foreach (var (key, count) in new[] { ("verteron", 1440), ("altgard", 1371) })
{
    var cubeSpots = ArnoA2.App.Map.CubeAtlas.Region(key);
    var worldMap = ArnoA2.App.Map.WorldMaps.All[key];
    var tiles = ArnoA2.App.Map.SpawnAtlas.Region(key).Tiles.Select(t => (t.Column, t.Row)).ToHashSet();
    Check(cubeSpots.Count == count && cubeSpots.All(c => tiles.Contains(((int)(c.X * worldMap.Grid), (int)(c.Y * worldMap.Grid)))), $"every {key} cube spot lands on a map tile ({cubeSpots.Count})");
}
Check(ArnoA2.App.Map.CubeAtlas.Region("abyss").Count == 0, "the Abyss has no cube data");

maps.SetRegion("verteron");
var tracked = new TrackerWindow(state, petMap);
tracked.Show();
var gathering = new ResourceWindow(resources);
gathering.Show();
var cubeMap = new CubeLayer(maps, data);
var seek = new CubeWindow(cubeMap);
seek.Show();
Dispatcher.UIThread.RunJobs();
Check(maps.Mini.Window == null, "launching tools doesn't open the mini-map");
maps.Accept(state.Positions.View(now));
maps.SetRegion("verteron");
Dispatcher.UIThread.RunJobs();
Save(seek, "cubes.png");
Check(cubeMap.Hotspots.Count > 0 && cubeMap.Dots.All(d => d.Shape == MarkerShape.Cube) && Text(seek).Contains(" m "), "the Hidden Cube Tracker ranks spots with distances");
Check(cubeMap.Names(cubeMap.Hotspots[0].Ids).Length > 0 && !cubeMap.Names(cubeMap.Hotspots[0].Ids).Contains("Hidden"), "spots are named by their area");
var checkedSpot = cubeMap.Hotspots[0];
cubeMap.Check(checkedSpot);
Check(cubeMap.CheckedCount > 0 && !cubeMap.Hotspots.Any(h => Math.Abs(h.X - checkedSpot.X) < 1e-9 && Math.Abs(h.Y - checkedSpot.Y) < 1e-9), "a checked spot leaves the ranking");
cubeMap.Preferences.ShowChecked = false;
cubeMap.Redraw();
Check(cubeMap.Dots.Count == ArnoA2.App.Map.CubeAtlas.Region("verteron").Count - cubeMap.CheckedCount, "checked spots can be hidden from the map");
cubeMap.Preferences.ShowChecked = true;
cubeMap.ClearChecked();
Check(cubeMap.CheckedCount == 0, "checked spots can be forgotten");
maps.Mini.Switch(true);
seek.MiniMap!.StopCamera();
Dispatcher.UIThread.RunJobs();
Thread.Sleep(100);
Save(seek.MiniMap, "cube-minimap.png");
Check(maps.Mini.Active.Select(l => l.Ring).SequenceEqual(new[] { 0, 1, 2 }), "all three tools share the mini-map, blue, green, purple");
gathering.Close();
Dispatcher.UIThread.RunJobs();
Check(maps.Mini.Active.Select(l => l.Ring).SequenceEqual(new[] { 0, 2 }) && maps.Mini.Window != null, "closing a tool takes its marks off the mini-map");
seek.Close();
gathering.Close();
tracked.Close();
Dispatcher.UIThread.RunJobs();
Check(maps.Mini.Window == null, "the mini-map closes with the last tool");

maps.Preferences.LearnSpawns = true;
maps.ForgetLearned();
var soldier = ArnoA2.App.Map.SpawnAtlas.Region("verteron").Points[0];
var verteronMap = ArnoA2.App.Map.WorldMaps.All["verteron"];
var newPlace = ArnoA2.App.Map.SpawnAtlas.Region("verteron").Points.Where(p => p.NpcId == soldier.NpcId).Aggregate(soldier, (a, _) => a) with { X = 0.05, Y = 0.05 };
var (farX, farY) = verteronMap.World(newPlace.X, newPlace.Y);
var (nearX, nearY) = verteronMap.World(soldier.X, soldier.Y);
var mobMetre = 100f;
state.Positions.Observe(new ZoneEntered(1010, null, null), null, now);
void Appear(int entity, double x, double y) => state.Positions.Observe(new NpcAppeared(entity, soldier.NpcId, (float)x, (float)y), null, now);
Appear(90001, nearX + 20 * mobMetre, nearY);
Appear(90002, nearX + 20 * mobMetre, nearY);
Check(maps.Learned.Count == 0, "mobs near a known spawn teach nothing");
Appear(90003, farX, farY);
Check(maps.Learned.Count == 0, "one sighting is not a spawn");
Appear(90003, farX, farY);
Check(maps.Learned.Count == 0, "the same mob twice is not a spawn");
Appear(90004, farX + 100 * mobMetre, farY);
Check(maps.Learned.Count == 0, "a second mob 100 m away is a wanderer, not the same spawn");
Appear(90005, farX + 5 * mobMetre, farY);
Check(maps.Learned.Count == 1, "a second mob at the same new place teaches a spawn");
Appear(90006, farX, farY);
Appear(90007, farX, farY);
Check(maps.Learned.Count == 1, "a learned place isn't learned twice");
Check(new ArnoA2.App.Map.LearnedSpawns(data).Count == 1, "learned spawns survive a restart");
petMap.SetTarget("Pet", soldier.PetId);
Check(petMap.Dots.Count(d => d.Learned) == 1, "a learned spawn shows on the pet maps, marked");
maps.Preferences.LearnSpawns = false;
Appear(90008, farX + 400 * mobMetre, farY);
Appear(90009, farX + 400 * mobMetre, farY);
Check(maps.Learned.Count == 1, "learning can be turned off");
maps.Preferences.LearnSpawns = true;
maps.ForgetLearned();
Check(maps.Learned.Count == 0 && petMap.Dots.All(d => !d.Learned), "learned spawns can be forgotten");
petMap.SetTarget("Unfinished");

var reloaded = new ResourceLayer(maps, data);
Check(reloaded.Preferences.Kinds.Count == ArnoA2.App.Map.ResourceAtlas.Kinds.Length, "the choice of resources is remembered");

var settings = new Window { Width = 500, Height = 720, Content = new ScrollViewer { Content = new StackPanel { Children = { new PetSettingsPanel(state, petMap), new ToolkitSettingsPanel(state) } } } };
settings.Show();
Save(settings, "settings.png");
Check(Text(settings).Contains("Capture"), "settings sections");

maps.Preferences.MiniShape = "Round";
tracker.ToggleMiniMap();
var mini = tracker.MiniMap!;
mini.StopCamera(); // headings below are set by hand
mini.Resize(MiniMapWindow.FullSize / 2);
Dispatcher.UIThread.RunJobs();
Check(mini.Bounds.Width == 150 && mini.Bounds.Height == 150 + MiniMapWindow.Footer, "the mini-map shrinks to half size");
Save(mini, "minimap-half.png");
mini.Resize(MiniMapWindow.FullSize);
Dispatcher.UIThread.RunJobs();
Thread.Sleep(400);
foreach (var b in mini.GetVisualDescendants().OfType<Border>().Where(b => b.Child is StackPanel { Orientation: Avalonia.Layout.Orientation.Horizontal } sp && sp.Children.OfType<GoldSlider>().Any()))
    b.IsVisible = true; // show the hover controls for the screenshot
foreach (var b in mini.GetVisualDescendants().OfType<Border>().Where(b => b.Child is TextBlock { Text: "✥ Move" }))
    b.IsVisible = true;
Save(mini, "minimap-round.png");
var slider = mini.GetVisualDescendants().OfType<GoldSlider>().Single();
var pill = slider.GetVisualAncestors().OfType<Border>().First();
var sliderBox = slider.TransformToVisual(pill)!.Value.Transform(new Point(0, 0));
double label = mini.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Opacity").TransformToVisual(pill)!.Value.Transform(new Point(0, 0)).Y + mini.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Opacity").Bounds.Height / 2;
double sliderMiddle = sliderBox.Y + slider.Bounds.Height / 2;
Check(sliderBox.Y >= 0 && sliderBox.Y + slider.Bounds.Height <= pill.Bounds.Height + 0.5, $"opacity slider fits inside its pill ({sliderBox.Y:F1}+{slider.Bounds.Height:F1} in {pill.Bounds.Height:F1})");
Check(Math.Abs(sliderMiddle - pill.Bounds.Height / 2) <= 1 && Math.Abs(label - sliderMiddle) <= 1.5, $"slider and label centred in the pill (label {label:F1}, slider {sliderMiddle:F1}, pill middle {pill.Bounds.Height / 2:F1})");
slider.Value = 0.4;
Check(Math.Abs(mini.GetVisualDescendants().OfType<MapCanvas>().Single().Opacity - 0.4) < 0.01 && Math.Abs(slider.GetVisualAncestors().OfType<Border>().First().Opacity - 1) < 0.01, "opacity fades the whole map, not the controls");
Save(mini, "minimap-faded.png");
slider.Value = 0.8;
mini.ApplyShape(false);
mini.Width = 380;
mini.Height = 260;
Thread.Sleep(200);
Save(mini, "minimap-rectangle.png");
Check(maps.Player != null && maps.Region == "verteron", "position placed on Verteron");

// A long guidance line in a narrow mini-map scrolls instead of being cut off.
mini.Width = 200;
mini.Height = 230;
var marquee = mini.GetVisualDescendants().OfType<MarqueeText>().Single();
marquee.Text = "1038 m NE · Krall Warshaman, Dracuni Herbalist, Forest Spirit";
for (int i = 0; i < 5; i++)
    Dispatcher.UIThread.RunJobs();
Check(marquee.Scrolls && marquee.Bounds.Width <= mini.Width, "long guidance fits the window and scrolls");
marquee.Advance(1.0);
Check(marquee.Offset == 0, "guidance holds still while pausing on its start");
for (int i = 0; i < 30; i++)
    marquee.Advance(0.05);
Check(marquee.Offset > 0, "guidance scrolls after its pause");
double scrolled = marquee.Offset;
marquee.Text = "1037 m NE · Krall Warshaman, Dracuni Herbalist, Forest Spirit";
marquee.Advance(0.05);
Check(marquee.Offset > scrolled, "guidance keeps scrolling when its distance changes");
Save(mini, "minimap-scrolling.png");

// Turning with the camera: the player becomes an arrow pointing the camera way, and the
// map can turn about the player so that way points up.
var canvas = mini.Canvas;
slider.Value = 1;
mini.ApplyShape(true);
mini.Width = 300;
mini.Height = 330;
for (int i = 0; i < 5; i++)
    Dispatcher.UIThread.RunJobs();
Thread.Sleep(100);
var middle = new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2);
bool Blue(Point at)
{
    for (int i = 0; i < 3; i++)
        Dispatcher.UIThread.RunJobs();
    using var frame = mini.CaptureRenderedFrame() ?? throw new Exception("no frame");
    var p = canvas.TranslatePoint(at, mini)!.Value;
    var pixel = new byte[4];
    var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixel, System.Runtime.InteropServices.GCHandleType.Pinned);
    try
    {
        frame.CopyPixels(new PixelRect((int)p.X, (int)p.Y, 1, 1), handle.AddrOfPinnedObject(), 4, 4);
    }
    finally
    {
        handle.Free();
    }

    // The arrow's fill is #4FC3F7: strong blue and green, little red (lighter where it is smoothed).
    bool rgba = frame.Format == Avalonia.Platform.PixelFormat.Rgba8888;
    int r = pixel[rgba ? 0 : 2], g = pixel[1], b = pixel[rgba ? 2 : 0];
    return b > 220 && g > 170 && r < 150;
}

canvas.Follow = true;
mini.ShowHeading(90);
Thread.Sleep(100);
Check(canvas.Turned == 0 && Blue(middle + new Vector(7, 0)) && !Blue(middle + new Vector(0, -7)) && !Blue(middle + new Vector(-7, 0)), "north up, looking east: the arrow points right");
Check(Blue(middle), "the arrow covers the middle (the dot has a white centre)");
Save(mini, "minimap-arrow.png");
var player = maps.Player!.Value;
var east = canvas.Screen(player.X + 0.002, player.Y);
Check(east.X > middle.X + 1 && Math.Abs(east.Y - middle.Y) < 0.5, "north up: east is to the right");

canvas.TurnMap = true;
mini.ShowHeading(37);
Check(Math.Abs(canvas.Turned - 37) < 1e-9 && Blue(middle + new Vector(0, -7)) && !Blue(middle + new Vector(7, 0)), "turned with the camera: the arrow points up");
double rad = 37 * Math.PI / 180;
var ahead = canvas.Screen(player.X + 0.002 * Math.Sin(rad), player.Y - 0.002 * Math.Cos(rad));
Check(Math.Abs(ahead.X - middle.X) < 0.5 && ahead.Y < middle.Y - 1, $"what the camera looks at shows straight above the player ({ahead})");
var north = canvas.Screen(player.X, player.Y - 0.002);
Check(north.X < middle.X - 1 && north.Y < middle.Y, "north moves left of up when looking north-east");
foreach (var (x, y) in new[] { (0.1, 0.2), (0.5, 0.5), (0.93, 0.07), (player.X, player.Y) })
{
    var (rx, ry) = canvas.Region(canvas.Screen(x, y));
    Check(Math.Abs(rx - x) < 1e-9 && Math.Abs(ry - y) < 1e-9, $"turned Screen/Region round trip at {x}, {y}");
}

mini.ShowHeading(251);
var spot = canvas.Screen(0.3, 0.6);
Check(Math.Abs(canvas.Region(spot).X - 0.3) < 1e-9 && Math.Abs(canvas.Region(spot).Y - 0.6) < 1e-9, "a click on the turned map lands on the place under it");
Save(mini, "minimap-turned.png");
mini.ApplyShape(false);
mini.Width = 380;
mini.Height = 290;
Save(mini, "minimap-turned-rectangle.png");
mini.ApplyShape(true);
mini.Width = 300;
mini.Height = 330;
for (int i = 0; i < 5; i++)
    Dispatcher.UIThread.RunJobs();

// Panning and zoom follow the pointer on the turned map.
// Grab a place away from the numbered spots (a click on one makes it the target instead).
var grab = new[] { new Vector(-40, -30), new Vector(40, -30), new Vector(-40, 30), new Vector(40, 30), new Vector(0, -60), new Vector(-60, 0) }
    .Select(v => middle + v)
    .MaxBy(p => petMap.Hotspots.Select(h => canvas.Screen(h.X, h.Y)).Select(h => Math.Sqrt((h.X - p.X) * (h.X - p.X) + (h.Y - p.Y) * (h.Y - p.Y))).DefaultIfEmpty(999).Min());
var under = canvas.Region(grab);
var drop = grab + new Vector(25, 35);
var target = petMap.TargetSpot;
mini.MouseDown(canvas.TranslatePoint(grab, mini)!.Value, Avalonia.Input.MouseButton.Left);
mini.MouseMove(canvas.TranslatePoint(drop, mini)!.Value);
mini.MouseUp(canvas.TranslatePoint(drop, mini)!.Value, Avalonia.Input.MouseButton.Left);
var moved = canvas.Region(drop);
Check(petMap.TargetSpot == target && !canvas.Follow && Math.Abs(moved.X - under.X) < 1e-6 && Math.Abs(moved.Y - under.Y) < 1e-6, "dragging the turned map keeps the grabbed place under the pointer");
var anchor = middle + new Vector(30, -20);
var before = canvas.Region(anchor);
canvas.ZoomAt(anchor, 1.25);
var after = canvas.Region(anchor);
Check(Math.Abs(after.X - before.X) < 1e-9 && Math.Abs(after.Y - before.Y) < 1e-9, "zooming the turned map keeps the place under the pointer");
canvas.ZoomAt(anchor, 0.8);
canvas.Follow = true;
// Back on the player once the map's next animation frame has re-centred it.
for (int i = 0; i < 50 && Math.Abs(canvas.Center.X - player.X) + Math.Abs(canvas.Center.Y - player.Y) > 1e-6; i++)
{
    Thread.Sleep(20);
    Dispatcher.UIThread.RunJobs();
}

mini.ShowHeading(null);
Check(canvas.Turned == 0 && Blue(middle + new Vector(0, -6)) && Blue(middle + new Vector(0, 6)) && !Blue(middle), "camera not read: north up with the plain dot");
canvas.TurnMap = false;

// Easing goes the short way round and settles on the reading.
double? shown = 350;
shown = ArnoA2.App.Map.CameraHeading.Ease(shown, 10, 1 / 60.0);
Check(shown is double first && (first > 350 || first < 10), $"easing from 350° to 10° crosses north ({shown})");
for (int i = 0; i < 60; i++)
    shown = ArnoA2.App.Map.CameraHeading.Ease(shown, 10, 1 / 60.0);
Check(shown is double settled && Math.Abs(settled - 10) < 0.1, "easing settles on the reading within a second");
Check(ArnoA2.App.Map.CameraHeading.Ease(10, null, 1 / 60.0) == null, "no reading: no heading");

// The camera cone on a made-up minimap: bright haze 116° wide over speckled sand.
var random = new Random(7);
foreach (double facing in new[] { 0.0, 37, 130, 251, 333 })
{
    var sand = new byte[219 * 147 * 3];
    for (int py = 0; py < 147; py++)
        for (int px = 0; px < 219; px++)
        {
            int i = (py * 219 + px) * 3, n = random.Next(40);
            (sand[i], sand[i + 1], sand[i + 2]) = ((byte)(150 + n), (byte)(120 + n), (byte)(60 + n / 2));
            double angle = (Math.Atan2(px - 109.5, 73.5 - py) * 180 / Math.PI + 360) % 360, off = Math.Abs(((angle - facing) % 360 + 540) % 360 - 180);
            if (off <= 58 && Math.Sqrt((px - 109.5) * (px - 109.5) + (py - 73.5) * (py - 73.5)) > 10)
                for (int c = 0; c < 3; c++)
                    sand[i + c] = (byte)(sand[i + c] + (255 - sand[i + c]) * 0.45);
        }

    double? read = ArnoA2.App.Map.CameraHeading.Read(sand, 219, 147);
    Check(read is double r && Math.Abs(((r - facing) % 360 + 540) % 360 - 180) <= 3, $"the camera cone at {facing}° reads as {read}");
}

var plain = new byte[219 * 147 * 3];
for (int i = 0; i < plain.Length; i++)
    plain[i] = (byte)(100 + random.Next(30));
Check(ArnoA2.App.Map.CameraHeading.Read(plain, 219, 147) == null, "no cone (minimap hidden): no reading, the map stays north up");
tracker.OpenFullMap();
var full = tracker.FullMap!;
Thread.Sleep(400);
Save(full, "fullmap.png");
Check(Text(full).Contains("Best spots"), "full map lists spots");

// The Abyss: no zone id is known for it, so it is recognised from its pet creatures.
var abyss = ArnoA2.App.Map.WorldMaps.All["abyss"];
ArnoA2.App.Map.Positions Seen(int zone, string region)
{
    var seen = new ArnoA2.App.Map.Positions();
    seen.Observe(new ZoneEntered(zone, null, null), null, now);
    var map = ArnoA2.App.Map.WorldMaps.All[region];
    int entity = 1;
    foreach (var point in ArnoA2.App.Map.SpawnAtlas.Region(region).Points.GroupBy(p => p.NpcId).Take(3).Select(g => g.First()))
    {
        var (x, y) = map.World(point.X, point.Y);
        seen.Observe(new NpcAppeared(entity++, point.NpcId, (float)x, (float)y), null, now);
    }

    return seen;
}

Check(Seen(4242, "abyss").Region() == "abyss", "Abyss creatures in a zone without a map: the Abyss");
Check(Seen(0, "abyss").Region() == "abyss", "Abyss creatures before any zone message: the Abyss");
Check(Seen(4242, "verteron").Region() == null, "Verteron creatures in another zone (an instance) do not move the map");
Check(Seen(1110, "abyss").Region() == "altgard", "a known zone wins over the creatures");
Check(Seen(20, "verteron").Region() == "abyss", "zone 20 is the Abyss, even with no creatures recognised");
{
    // The crowd's middle sits 50 m east of the player: once the exact place expires the
    // estimate keeps that offset instead of sliding over to the crowd.
    var still = new ArnoA2.App.Map.Positions();
    still.Observe(new ZoneEntered(1110, 1000f, 1000f), 7, now);
    for (int i = 0; i < 4; i++)
        still.Observe(new EntityMoved(100 + i, 6000f + 300 * (i % 2), 1000f + 300 * (i / 2)), 7, now);
    still.Observe(new PositionReport(7, 1000f, 1000f), 7, now);
    Check(still.View(now) is { Exact: true, X: 1000f }, "an exact place is shown while fresh");
    var later = now + ArnoA2.App.Map.Positions.FixTrust + TimeSpan.FromSeconds(1);
    for (int i = 0; i < 4; i++)
        still.Observe(new EntityMoved(100 + i, 6000f + 300 * (i % 2), 1000f + 300 * (i / 2)), 7, later);
    Check(still.View(later) is { Exact: false, X: 1000f, Y: 1000f }, "after it expires, the player stays put rather than sliding to the crowd");
    var walked = later + TimeSpan.FromSeconds(3);
    for (int i = 0; i < 4; i++)
        still.Observe(new EntityMoved(100 + i, 11000f + 300 * (i % 2), 1000f + 300 * (i / 2)), 7, walked);
    Check(still.View(walked) is { X: > 2000f and < 6500f }, "and follows when the crowd moves with the player");
}
Check(!ArnoA2.App.Map.WorldMaps.All["altgard"].ReadsMinimap && ArnoA2.App.Map.WorldMaps.All["verteron"].ReadsMinimap, "the minimap is not matched on Altgard's tiles");
// Entering it live: an unknown zone, then its creatures come into view.
state.Positions.Observe(new ZoneEntered(4242, null, null), null, now);
int abyssEntity = 900000;
foreach (var point in ArnoA2.App.Map.SpawnAtlas.Region("abyss").Points.Where((_, i) => i % 40 == 0).Take(12))
{
    var (x, y) = abyss.World(point.X, point.Y);
    state.Positions.Observe(new NpcAppeared(abyssEntity++, point.NpcId, (float)x, (float)y), null, now);
}

Thread.Sleep(700);
Save(full, "fullmap-abyss.png");
var regionBox = full.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Items.Contains("Abyss"));
Check(maps.Region == "abyss" && regionBox.SelectedItem as string == "Abyss" && maps.Spawns.Points.Count > 900, "in the Abyss the full map shows it with its spawns");
Check(maps.Spawns.Tiles.All(t => File.Exists(Path.Combine(AppContext.BaseDirectory, "maps", "abyss", $"{t.Column}_{t.Row}.jpg"))), "the Abyss tiles are bundled");

// The game's Abyss minimap: the islands on a pale void, at the scale calibrated in Verteron
// (the Abyss tiles have half the pixels per metre). Made from the tiles themselves.
var terrain = new ArnoA2.App.Map.TerrainCache(Path.Combine(AppContext.BaseDirectory, "maps"));
using (var island = SkiaSharp.SKBitmap.Decode(Path.Combine(AppContext.BaseDirectory, "maps", "abyss", "1_2.jpg")))
{
    (double X, double Y) truth = (0.4131, 0.5317);
    double onTile = ArnoA2.App.Map.MinimapMatcher.OnMap(abyss, 2.74);
    var sky = new byte[219 * 147 * 3];
    var noise = new Random(3);
    for (int py = 0; py < 147; py++)
        for (int px = 0; px < 219; px++)
        {
            var c = island.GetPixel((int)(truth.X * abyss.Span - 1024 + (px - 109.5) * onTile), (int)(truth.Y * abyss.Span - 2048 + (py - 73.5) * onTile));
            int i = (py * 219 + px) * 3, n = noise.Next(12);
            bool voidPixel = 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue < 50;
            (sky[i], sky[i + 1], sky[i + 2]) = voidPixel ? ((byte)(140 + n), (byte)(147 + n), (byte)(139 + n)) : (c.Red, c.Green, c.Blue);
        }

    var found = ArnoA2.App.Map.MinimapMatcher.Locate(terrain, abyss, sky, 219, 147, 0.42, 0.53, 120, 2.74);
    double off = found == null ? double.MaxValue : Math.Sqrt(Math.Pow(found.X - truth.X, 2) + Math.Pow(found.Y - truth.Y, 2)) * abyss.Metres;
    Check(off < 4, $"the Abyss minimap is found on the tiles ({off:F1} m off, score {found?.Score:F2})");
    var dark = ArnoA2.App.Map.MinimapMatcher.Locate(terrain, abyss with { VoidGray = null }, sky, 219, 147, 0.42, 0.53, 120, 2.74);
    Check(dark == null || Math.Sqrt(Math.Pow(dark.X - truth.X, 2) + Math.Pow(dark.Y - truth.Y, 2)) * abyss.Metres > 20, "without the void repaint the pale void hides the islands (why the Abyss needs it)");
    // Shown position: halfway toward each close minimap match, a far one taken at once.
    double metre = 1 / abyss.Metres;
    maps.AcceptMinimap(new ArnoA2.App.Map.MinimapFix(truth.X, truth.Y, 0.5, 2.74), null, "abyss");
    maps.AcceptMinimap(new ArnoA2.App.Map.MinimapFix(truth.X + 4 * metre, truth.Y, 0.5, 2.74), null, "abyss");
    Check(Math.Abs((maps.Player!.Value.X - truth.X) / metre - 2) < 1e-6, "a minimap match 4 m away moves the marker halfway");
    maps.AcceptMinimap(new ArnoA2.App.Map.MinimapFix(truth.X + 60 * metre, truth.Y, 0.5, 2.74), null, "abyss");
    Check(Math.Abs((maps.Player!.Value.X - truth.X) / metre - 60) < 1e-6, "a match 58 m away is taken at once");
    Check(Math.Abs(ArnoA2.App.Map.MinimapMatcher.OnMap(ArnoA2.App.Map.WorldMaps.All["verteron"], 2.74) - 2.74) < 1e-9 && Math.Abs(ArnoA2.App.Map.MinimapMatcher.OnMap(ArnoA2.App.Map.WorldMaps.All["altgard"], 2.74) - 2.74 / 2) < 0.03, "one minimap calibration serves Verteron and, at half the tile pixels per metre, Altgard");
}
// The phone map: nothing without the link's key, and tiles can't reach outside the maps folder.
{
    var board = new PhoneBoard(maps, new PetLayer(state, maps), new ResourceLayer(maps, store.Folder), new CubeLayer(maps, store.Folder), "", _ => { });
    Check(!board.Running && board.Link == null, "the phone map is off until it's turned on");
    Check(board.Start(0), "the phone map starts");
    using var web = new System.Net.Http.HttpClient();
    string Url(string path) => $"http://127.0.0.1:{board.Port}{path}";
    string secret = board.Link?.Split("?k=")[1] ?? throw new Exception("no link (no network here?)");
    (int Status, string Body) Get(string path, System.Net.Http.HttpMethod? method = null)
    {
        var asking = web.SendAsync(new System.Net.Http.HttpRequestMessage(method ?? System.Net.Http.HttpMethod.Get, Url(path)));
        while (!asking.IsCompleted)
            Dispatcher.UIThread.RunJobs();
        var reply = asking.Result;
        var reading = reply.Content.ReadAsStringAsync();
        while (!reading.IsCompleted)
            Dispatcher.UIThread.RunJobs();
        return ((int)reply.StatusCode, reading.Result);
    }

    Check(Get("/").Status == 403 && Get("/state?k=wrong").Status == 403 && Get("/tile?region=verteron&c=3&r=3").Status == 403, "the phone map answers nothing without the key");
    Check(Get($"/?k={secret}").Body.Contains("wakeLock"), "the key opens the phone page");
    var live = Get($"/state?k={secret}");
    Check(live.Status == 200 && live.Body.Contains("\"region\"") && live.Body.Contains("\"cubes\""), "the phone gets the map's state");
    Check(Get($"/dots?k={secret}&layer=cubes").Body.StartsWith('['), "the phone gets a tool's dots");
    Check(Get($"/tile?k={secret}&region=..&c=0&r=0").Status == 404 && Get($"/tile?k={secret}&region=verteron&c=../../x&r=0").Status == 404, "a tile request can't leave the maps folder");
    Check(Get($"/do?k={secret}&a=nothing", System.Net.Http.HttpMethod.Post).Status == 400, "the phone can only ask for known actions");
    var pressed = new List<string>();
    board.Toolkit = () => new { status = "Connected", tools = new[] { new { key = "ping", on = false } } };
    board.Command = (what, tool) =>
    {
        pressed.Add(what + ":" + tool);
        return tool == "ping";
    };
    Check(Get($"/state?k={secret}").Body.Contains("\"toolkit\"") && Get($"/state?k={secret}").Body.Contains("\"ping\""), "the phone gets the toolkit's tools");
    Check(Get($"/do?k={secret}&a=toggle&tool=ping", System.Net.Http.HttpMethod.Post).Status == 200 && Get($"/do?k={secret}&a=toggle&tool=game", System.Net.Http.HttpMethod.Post).Status == 400
        && pressed.SequenceEqual(new[] { "toggle:ping", "toggle:game" }), "the phone switches only the toolkit's own tools");
    var hello = Get("/hello");
    Check(hello.Status == 200 && hello.Body.Contains("arno-a2-toolkit") && !hello.Body.Contains(secret), "the phone app can find the toolkit without the key, and gets no key from it");
    Action<bool, bool>? answerPair = null;
    string? asker = null;
    board.PairAsked = (device, _, answer) => (asker, answerPair) = (device, answer);
    string Id(string body) => System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("id").GetString()!;
    string firstAsk = Id(Get("/pair?device=Pixel%209", System.Net.Http.HttpMethod.Post).Body);
    Dispatcher.UIThread.RunJobs();
    Check(asker == "Pixel 9" && Get($"/pair?id={firstAsk}").Status == 202 && Get("/pair?device=Other", System.Net.Http.HttpMethod.Post).Status == 409, "a phone asking to connect waits for the PC, one at a time");
    answerPair!(false, true);
    Check(Get($"/pair?id={firstAsk}").Status == 403, "Deny keeps the key from the phone");
    string secondAsk = Id(Get("/pair?device=Pixel%209&phone=abc-123", System.Net.Http.HttpMethod.Post).Body);
    Dispatcher.UIThread.RunJobs();
    Check(Get("/pair?id=guess").Status == 404, "a wrong request id gets nothing");
    answerPair!(true, true);
    var given = Get($"/pair?id={secondAsk}");
    Check(given.Status == 200 && given.Body.Contains(secret) && Get($"/pair?id={secondAsk}").Status == 404, "Allow gives the key once");
    var again = Get("/pair?device=Pixel%209&phone=abc-123", System.Net.Http.HttpMethod.Post);
    Check(board.Phones.SequenceEqual(new[] { "abc-123" }) && again.Body.Contains(secret), "a remembered phone connects without asking");
    board.ForgetPhones();
    Check(!Get("/pair?device=Pixel%209&phone=abc-123", System.Net.Http.HttpMethod.Post).Body.Contains(secret), "a forgotten phone has to ask again");
    Dispatcher.UIThread.RunJobs();
    answerPair!(false, false);
    var pairWindow = new PairWindow("Pixel 9", TimeSpan.FromMinutes(1), (_, _) => { });
    pairWindow.Show();
    Check(Text(pairWindow).Contains("Pixel 9 found the toolkit") && Text(pairWindow).Contains("Allow") && Text(pairWindow).Contains("Remember this phone"), "the PC asks before a phone connects, and can remember it");
    Save(pairWindow, "phone-pair.png");
    pairWindow.Close();
    Check(board.Code() != null, "the link becomes a QR code");
    Check(PhoneServer.Network(System.Net.IPAddress.Parse("192.168.1.74"), 24) == "192.168.1.0/24" && PhoneServer.Network(System.Net.IPAddress.Parse("10.20.135.7"), 20) == "10.20.128.0/20", "the home network is worked out from the address");
    Check(string.Join(" ", LinuxFirewall.Ufw("192.168.1.0/24", 8766)) == "/usr/bin/ufw allow from 192.168.1.0/24 to any port 8766 proto tcp", "ufw opens the port to the home network only");
    Check(LinuxFirewall.Firewalld("192.168.1.0/24", 8766)[2].Contains("source address=192.168.1.0/24 port port=8766 protocol=tcp accept"), "firewalld opens the port to the home network only");
    Check(WindowsFirewall.Add(8766).Contains("localport=8766 remoteip=localsubnet"), "Windows opens the port to the local subnet only");
    var phonePanel = new Window { Width = 620, Height = 620, Content = new PhoneSettings(board, _ => { }) };
    phonePanel.Show();
    Check(phonePanel.GetVisualDescendants().OfType<Image>().Single().IsVisible && Text(phonePanel).Contains("Open the map to phones"), "the settings show the link's code while it's on");
    Save(phonePanel, "phone-settings.png");
    phonePanel.Close();
    board.NewLink();
    Check(board.Link?.Split("?k=")[1] != secret && Get($"/state?k={secret}").Status is 403 or 0, "a new link shuts out the old one");
    board.Stop();
    Check(!board.Running, "the phone map stops");
}
var (centreX, centreY) = abyss.Normalize(abyss.World(0.5, 0.5).X, abyss.World(0.5, 0.5).Y);
Check(Math.Abs(centreX - 0.5) < 1e-9 && Math.Abs(centreY - 0.5) < 1e-9, "Abyss map transform round trip");

// HP bars: menu close X, visibility and readings.
{
    byte[] Corner(bool cross, bool text = false)
    {
        const int w = 70, h = 60;
        var rgb = new byte[w * h * 3];
        void Dot(int x, int y) { int i = 3 * (y * w + x); rgb[i] = rgb[i + 1] = rgb[i + 2] = 230; }
        if (cross)
            for (int t = -12; t <= 12; t++)
            {
                Dot(37 + t, 30 + t);
                Dot(37 + t, 30 - t);
            }
        if (text)
            for (int x = 10; x < 60; x++)
                for (int y = 10; y < 18; y++)
                    if ((x + y) % 3 == 0)
                        Dot(x, y);
        return rgb;
    }
    var (ax, ay, aw, ah) = MenuWatch.Area(1920, 1080);
    Check((ax, ay, aw, ah) == (1850, 5, 70, 60) && MenuWatch.Area(2560, 1440) == (2467, 7, 93, 80), "the menu corner follows the window size");
    Check(MenuWatch.HasClose(Corner(true), 70, 60), "a menu's close X is seen");
    Check(!MenuWatch.HasClose(Corner(false), 70, 60) && !MenuWatch.HasClose(Corner(false, text: true), 70, 60), "an empty corner or text is no close X");
    var arrow = new byte[70 * 60 * 3];
    for (int y = 0; y < MenuWatch.Arrow.Length; y++)
        for (int x = 0; x < MenuWatch.Arrow[y].Length; x++)
            if (MenuWatch.Arrow[y][x] == '#')
            {
                int i = 3 * ((20 + y) * 70 + 15 + x);
                (arrow[i], arrow[i + 1], arrow[i + 2]) = (250, 234, 190);
            }
    Check(MenuWatch.HasBack(arrow, 70, 60) && MenuWatch.MenuShown(arrow, 70, 60) && !MenuWatch.HasClose(arrow, 70, 60), "a full-screen menu's gold back arrow is seen");
    Check(!MenuWatch.HasBack(Corner(true), 70, 60) && !MenuWatch.HasBack(Corner(false, text: true), 70, 60), "an X or text is no back arrow");
    var solid = Enumerable.Repeat((byte)230, 70 * 60 * 3).ToArray();
    Check(!MenuWatch.MenuShown(solid, 70, 60), "a bright sky is no menu");
    Check(BarsWindow.Visibility(true, false, false, false, false, false) == 0, "the shortcut hides the bars");
    Check(BarsWindow.Visibility(false, false, false, false, true, true) is > 0.1 and < 1 && BarsWindow.Visibility(false, false, true, true, true, true) < 0.1 && BarsWindow.Visibility(false, false, false, false, false, true) == 1, "idle dims only when chosen, and full fades further");
    Check(BarsWindow.Visibility(false, true, true, true, true, true) == 1, "the pointer brings faded bars back");
    Check(BarsWindow.Reading(30_790, 32_947, "Numbers") == "30,790 / 32,947" && BarsWindow.Reading(16_000, 32_000, "Percent") == "50 %" && BarsWindow.Reading(null, 0, "Numbers") == "", "bar readings");
    Check(BarsWindow.Reading(30_790, 32_947, "Numbers", 12_309) == "30,790 / 32,947 + 12,309" && BarsWindow.Reading(30_790, 32_947, "None", 12_309) == "", "a shield's amount follows the HP reading");
    Check(SessionWindow.Earned(1_470) == "+1,470" && SessionWindow.Earned(0) == "0" && SessionWindow.Earned(-96) == "−96" && SessionWindow.Rate(2_140) == "2.1k/h" && SessionWindow.Rate(850) == "850/h" && SessionWindow.Rate(null) == "—"
        && SessionWindow.Elapsed(TimeSpan.FromSeconds(42)) == "0:42" && SessionWindow.Elapsed(new TimeSpan(1, 5, 9)) == "1:05:09", "session readings");
    Check(BarsWindow.ShieldPart(0.5, 0.2) == (0.5, 0.2) && BarsWindow.ShieldPart(0.9, 0.3) is var (start, wide) && Math.Abs(start - 0.7) < 1e-9 && wide == 0.3, "the shield goes after your HP, or over its end when they don't both fit");
    Check(BarsWindow.Dimensions("Small") == (280, 15) && BarsWindow.Dimensions("odd") == (380, 19), "bar sizes");
    Check(BarsWindow.Countdown(TimeSpan.FromSeconds(12.2)) == "13" && BarsWindow.Countdown(TimeSpan.FromSeconds(0.4)) == "1" && BarsWindow.Countdown(TimeSpan.FromMinutes(5)) == "5m", "timer readings");
    var someAuras = new[] { new ArnoA2.Meter.Aura(1, 5, 9, ArnoA2.Meter.AuraSource.Enemy, "Boss", TimeSpan.FromSeconds(20), DateTimeOffset.UtcNow), new ArnoA2.Meter.Aura(2, 6, 4, ArnoA2.Meter.AuraSource.You, "", TimeSpan.FromSeconds(20), DateTimeOffset.UtcNow) };
    Check(BarsWindow.Shown(someAuras, "All").Count == 2 && BarsWindow.Shown(someAuras, "Debuffs") is [{ Source: ArnoA2.Meter.AuraSource.Enemy }] && BarsWindow.Shown(someAuras, "Off").Count == 0, "timer choices");

    // The chips under the bars, from a debuff and two buffs sent as the game sends them.
    static byte[] V(int value) { var b = new List<byte>(); uint v = (uint)value; do { byte x = (byte)(v & 0x7f); v >>= 7; b.Add(v != 0 ? (byte)(x | 0x80) : x); } while (v != 0); return b.ToArray(); }
    static byte[] J(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
    static byte[] F(byte op, byte family, byte[] body) => J(V(body.Length + 6), new[] { op, family }, body);
    static byte[] Cast(int instance, uint effect, ulong ms, int caster) => F(0x2A, 0x38, J(V(4242), new byte[] { 1, 19 }, V(instance), BitConverter.GetBytes(effect), BitConverter.GetBytes(ms), new byte[8], V(caster), new byte[] { 1, 0, 0 }, BitConverter.GetBytes(-80496f), BitConverter.GetBytes(-60666f), BitConverter.GetBytes(120f)));
    var auraState = new AppState(store, null, daemonPath: null);
    var me = System.Text.Encoding.UTF8.GetBytes("Tester");
    var auraNow = DateTimeOffset.UtcNow;
    auraState.Meter.Data(1, J(F(0x33, 0x36, J(V(4242), new byte[4], new byte[] { 7, (byte)me.Length }, me, new byte[10])),
        F(0x41, 0x36, J(V(20114), new byte[] { 0x0C, 0, 0, 0x6B, 0x0B, 0x20, 0, 0, 2 })), F(0x00, 0x8D, J(V(4242), new byte[] { 2, 1, 0 }, BitConverter.GetBytes(24_000L))),
        Cast(243, 12_000_151, 20_000, 20114), Cast(76, 118_000_071, 8_000, 4242), Cast(80, 114_000_401, 120_000, 4242), Cast(81, 20_111_011, 10_000, 5555)), auraNow);
    var auraBars = new BarsWindow(auraState, new BarSettings(), () => { });
    auraBars.Show();
    Save(auraBars, "bars-timers.png");
    Check(Text(auraBars).Contains("20") && Text(auraBars).Contains("2m"), "timers show under the bars with the time left");
    auraBars.Close();

    // Icons: picked per effect, and a renewal's close id finds the same icon.
    var picks = new Dictionary<string, string> { ["12000151"] = "debuffs/bleed", ["114000401"] = "buffs/gold/food" };
    Check(AuraIcons.For(picks, 12_000_151) == "debuffs/bleed" && AuraIcons.For(picks, 114_000_455) == "buffs/gold/food" && AuraIcons.For(picks, 118_000_071) == null, "an effect's icon, or its family's");
    Check(AuraIcons.Words("buffs/gold/attack-up") == "Attack up" && AuraIcons.All(true).First().StartsWith("debuffs/") && AuraIcons.All(false).First().StartsWith("buffs/"), "icon words, and debuffs offered first for an enemy's");
    Check(AuraIcons.All(false).All(k => AuraIcons.Picture(k) != null), "every icon ships with the toolkit");
    // The game closing: overlays go after a few seconds without it, and come back with it.
    {
        var gameWatch = new GameWatch(lookForWindow: false);
        var t0 = DateTimeOffset.UtcNow;
        Check(!gameWatch.Check(false, t0) && gameWatch.Check(true, t0.AddSeconds(1)) && gameWatch.Check(false, t0.AddSeconds(3)) && !gameWatch.Check(false, t0.AddSeconds(6)) && gameWatch.Check(true, t0.AddSeconds(7)),
            "the game counts as closed a few seconds after it's gone, and open again when it's back");
        Check(new HubSettings().HideWhenClosed, "overlays hide while the game is closed, unless turned off");
    }

    // Names from the game's own text, and the icon each gets from them.
    string? Guessed(uint id, ArnoA2.Meter.AuraSource from) => ArnoA2.Meter.GameNames.Effect(id) is { } e ? AuraIcons.Guess(e.Name, e.Summary, from) : null;
    Check(ArnoA2.Meter.GameNames.Effect(22_101_031) is { Name: "Speed Scroll" } && ArnoA2.Meter.GameNames.Effect(12_000_151)?.Name == "Bleed" && ArnoA2.Meter.GameNames.Effect(22_101_039)?.Name == "Speed Scroll", "effect names, and a close id finds its family's");
    Check(Guessed(22_101_031, ArnoA2.Meter.AuraSource.You) == "buffs/gold/run-speed" && Guessed(22_101_051, ArnoA2.Meter.AuraSource.You) == "buffs/gold/attack-speed"
        && Guessed(22_104_031, ArnoA2.Meter.AuraSource.You) == "buffs/gold/hp-up" && Guessed(20_111_011, ArnoA2.Meter.AuraSource.You) == "buffs/gold/potion"
        && Guessed(12_000_151, ArnoA2.Meter.AuraSource.Enemy) == "debuffs/bleed" && Guessed(117_800_072, ArnoA2.Meter.AuraSource.You) == "buffs/cyan/attack-up"
        && Guessed(100_200_001, ArnoA2.Meter.AuraSource.Ally) == "buffs/green/defence-up" && Guessed(114_000_401, ArnoA2.Meter.AuraSource.You) == "buffs/cyan/attack-speed", "each effect gets an icon from what it does: scrolls gold, your skills cyan, others' green, an enemy's red");
    var iconBars = new BarsWindow(auraState, new BarSettings { Icons = picks }, () => { });
    iconBars.Show();
    Save(iconBars, "bars-timers-icons.png");
    iconBars.Close();
    var pickerHost = new Window { Width = 760, Height = 1500, Background = Navy.Background, Content = new ScrollViewer { Content = new BarsSettingsPanel(new BarSettings { Icons = picks }, () => { }, auraState) } };
    pickerHost.Show();
    Save(pickerHost, "bars-icon-picker.png");
    Check(Text(pickerHost).Contains("Bleed") && Text(pickerHost).Contains("Deals Bleed Damage") && Text(pickerHost).Contains("Icon chosen for you") && Text(pickerHost).Contains("From you"), "the picker lists what's on you by name, with its icon");
    pickerHost.Close();
}

// My Character: the official site's search, sheet and the page, all from made-up answers.
{
    const string search = """{"list":[{"characterId":"AbC%3D","name":"<strong>Testa</strong>","pcId":8,"level":45,"serverId":2316,"serverName":"Kromede","region":"eu"},{"characterId":"XyZ%3D","name":"<strong>Testa</strong>","pcId":30,"level":40,"serverId":2301,"serverName":"Israphel","region":"eu"},{"characterId":"Q%3D","name":"<strong>Testa</strong>r","pcId":8,"level":45,"serverId":2302,"serverName":"Nezekan","region":"eu"}],"pagination":{"page":1,"size":100,"total":3,"endPage":1}}""";
    const string info = """{"profile":{"characterName":"Testa","className":"Gladiator","pcId":8,"characterLevel":45,"combatPower":235235,"serverName":"Kromede","raceName":"Asmodians","titleName":"Winter Welcome"}, "stat":{"statList":[{"type":"STR","name":"Might","value":27,"statSecondList":["Attack increase +2.7%"]},{"type":"INT","name":"Intelligence","value":0,"statSecondList":null},{"type":"Time","name":"Time [Siel]","value":74,"statSecondList":["Combat Speed +7.4%","Double Resist +7.4%"]},{"type":"ItemLevel","name":"아이템레벨","value":3334,"statSecondList":null}]}, "daevanion":{"boardList":[{"name":"Nezekan","openNodeCount":57,"totalNodeCount":88},{"name":"Zikel","openNodeCount":12,"totalNodeCount":88}]},"title":{},"ranking":{"rankingList":null}}""";
    const string equipment = """{"equipment":{"equipmentList":[{"slotPos":3,"slotPosName":"Torso","name":"Test Breastplate","enchantLevel":12,"exceedLevel":0,"grade":"Unique"},{"slotPos":1,"slotPosName":"MainHand","name":"Test Claymore","enchantLevel":15,"exceedLevel":4,"grade":"Unique"},{"slotPos":11,"slotPosName":"Earring2","name":"Test Earring","enchantLevel":15,"exceedLevel":2,"grade":"Epic"},{"slotPos":41,"slotPosName":"Arcana1","name":"Test Chalice","enchantLevel":3,"exceedLevel":0,"grade":"Unique"}],"skinList":[]}, "petwing":{"pet":{"name":"Test Pet","level":2},"wing":{"name":"Test Wings","enchantLevel":0,"grade":"Unique"},"wingSkin":{"name":null}},"skill":{"skillList":[]}}""";

    var found = ArnoA2.App.Armory.ArmoryClient.ParseSearch(search, "eu");
    Check(found.Count == 3 && found[0].Name == "Testa" && found[0].CharacterId == "AbC=" && found[0].Class == PlayerClass.Gladiator && found[1].Class == PlayerClass.Cleric && found[2].Name == "Testar",
        "the site's search: the name without its highlight, the id as the site wants it back, the class");
    var exact = found.Where(f => f.Name == "Testa").ToList();
    Check(ArnoA2.App.Armory.ArmoryClient.Pick(exact, PlayerClass.Gladiator, null) == exact[0], "the only one of your class is you");
    Check(ArnoA2.App.Armory.ArmoryClient.Pick(exact, null, 2301) == exact[1], "the one on your server is you");
    Check(ArnoA2.App.Armory.ArmoryClient.Pick(exact, null, null) == null && ArnoA2.App.Armory.ArmoryClient.Pick(exact, PlayerClass.Ranger, null) == null, "otherwise it's for you to pick");

    var sheet = ArnoA2.App.Armory.ArmoryClient.ParseSheet(info, equipment);
    Check(sheet.Name == "Testa" && sheet.Class == PlayerClass.Gladiator && sheet.Power == 235235 && sheet.ItemLevel == 3334 && sheet.Stats.Count == 3 && sheet.Stats.All(s => s.Type != "ItemLevel")
        && sheet.Stats[2].Effects.Count == 2 && sheet.Stats[1].Effects.Count == 0, "the sheet: stats with what they give, item level apart");
    Check(sheet.Gear.Select(g => g.Slot).SequenceEqual(new[] { "MainHand", "Torso", "Earring2", "Arcana1" }) && sheet.Gear[0].Enchant == 15 && sheet.Gear[0].Exceed == 4
        && sheet.Pet == "Test Pet" && sheet.PetLevel == 2 && sheet.Wing == "Test Wings" && sheet.Boards.Count == 2 && sheet.Boards[0].Open == 57, "the sheet: gear in slot order, pet, wings and boards");
    Check(ArnoA2.App.Armory.ArmoryClient.SlotName("MainHand") == "Main hand" && ArnoA2.App.Armory.ArmoryClient.SlotName("Earring2") == "Earring" && ArnoA2.App.Armory.ArmoryClient.SlotName("Arcana6") == "Arcana", "slot names");

    var site = new RoutedHttp(url => url.Contains("search/v2/character") ? (200, url.Contains("region=eu") ? search : """{"list":[]}""")
        : url.Contains("/api/character/info") ? (200, info) : url.Contains("/api/character/equipment") ? (200, equipment) : (404, ""));
    var client = new ArnoA2.App.Armory.ArmoryClient(site);
    var all = await client.Find("Testa");
    Check(all.Count == 2 && site.Urls.Count(u => u.Contains("search/v2")) == 4 && site.Urls.All(u => u.StartsWith("https://api-search.plaync.com/") || u.StartsWith("https://aion2.plaync.com/")),
        "the search asks every region of the official site, and only it, and keeps exact names");
    var loaded = await client.Load(all[0], DateTimeOffset.Now);
    Check(site.Urls.Any(u => u.Contains("/api/character/info?") && u.Contains("characterId=AbC%3D") && u.Contains("serverId=2316") && u.Contains("region=eu")), "a lookup asks for that character on its server");
    Check(await Throws<HttpRequestException>(() => new ArnoA2.App.Armory.ArmoryClient(new RoutedHttp(_ => (500, ""))).Find("Testa")), "the site being away is told, not hidden");

    string hubFolder = Path.GetDirectoryName(store.Folder)!;
    File.Delete(Path.Combine(hubFolder, "character.json"));
    File.Delete(Path.Combine(hubFolder, "characters.json"));
    if (Directory.Exists(Path.Combine(hubFolder, "sheets")))
        Directory.Delete(Path.Combine(hubFolder, "sheets"), recursive: true);

    // The characters you've played: time counted per day, the bag's totals kept as last seen.
    var book = new CharacterBook();
    var evening = new DateTimeOffset(2026, 12, 27, 23, 59, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 27, 23, 59, 0)));
    book.Played("Arno", 2316, PlayerClass.Gladiator, 5_000, null, evening, TimeSpan.FromMinutes(30));
    book.Played("Arno", 2316, null, null, 120, evening.AddMinutes(2), TimeSpan.FromMinutes(2));
    var arno = book.Entries.Single();
    Check(arno is { PlayedSeconds: 1_920, TodaySeconds: 120, Kinah: 5_000, Abyss: 120, Class: PlayerClass.Gladiator }, "play time adds up, today's starts over at midnight, and totals keep what was last seen");
    book.Played("Arno", 2301, PlayerClass.Cleric, null, null, evening, TimeSpan.FromMinutes(1));
    Check(book.Entries.Count == 2 && book.Recent[0].Server == 2316, "the same name on another server is another character, and the latest played comes first");
    var fresh = HubSettings.Load(hubFolder);
    fresh.MyCharacter = null;
    fresh.MyCharacters.Clear();
    fresh.Save(hubFolder);
    var charHub = new HubWindow(state, maps) { Armory = client };
    charHub.Show();
    charHub.ShowDrawer(HubWindow.CharacterPage);
    await charHub.LookUp("Testa");
    for (int i = 0; i < 5; i++)
        Dispatcher.UIThread.RunJobs();
    Save(charHub, "character-pick.png");
    Check(Text(charHub).Contains("Which one is you?") && Text(charHub).Contains("Kromede") && Text(charHub).Contains("Israphel"), "two of that name: it asks which is you");
    await charHub.LookUp("Testa", all[0]);
    for (int i = 0; i < 5; i++)
        Dispatcher.UIThread.RunJobs();
    charHub.Width = 1280;
    charHub.Height = 1100;
    Dispatcher.UIThread.RunJobs();
    Save(charHub, "character.png");
    string page = Text(charHub);
    Check(page.Contains("235,235") && page.Contains("Test Claymore") && page.Contains("+15") && page.Contains("★4") && !page.Contains("Who are you?") && page.Contains("Might") && page.Contains("Combat Speed +7.4%")
        && page.Contains("Test Pet") && page.Contains("57/88") && page.Contains("3,334") && !page.Contains("아이템"), "the page shows the profile, stats, gear, pet and boards");
    Check(File.Exists(Path.Combine(Path.GetDirectoryName(store.Folder)!, "character.json")), "the lookup is kept for next time");
    Check(charHub.Characters.Entries.SingleOrDefault(e => e.Name == "Testa") is { Level: 45, Power: 235_235, ServerName: "Kromede" }, "a lookup fills in the character's level, combat power and server");
    charHub.Characters.Played("Testa", 2316, PlayerClass.Gladiator, 12_345_678, 4_560, DateTimeOffset.Now, TimeSpan.FromMinutes(95));
    charHub.Characters.Played("Altie", 2302, PlayerClass.Cleric, 880_000, null, DateTimeOffset.Now.AddDays(-1), TimeSpan.FromHours(6));
    charHub.ShowDrawer(HubWindow.CharacterPage);
    for (int i = 0; i < 5; i++)
        Dispatcher.UIThread.RunJobs();
    Save(charHub, "character-list.png");
    page = Text(charHub);
    Check(page.Contains("Your characters") && page.Contains("Altie") && page.Contains("12,345,678") && page.Contains("1 h 35 m") && page.Contains("Yesterday"), "My Character lists every character you've played");
    Check(charHub.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault() is { ItemCount: 2 }, "a dropdown switches between your characters");

    // Each character keeps its own lookup: switching shows that one's, and back again needs no new lookup.
    async Task Settle()
    {
        await charHub.Looking;
        for (int i = 0; i < 5; i++)
            Dispatcher.UIThread.RunJobs();
    }

    charHub.ShowCharacter("Testa", 2301, PlayerClass.Cleric);
    await Settle();
    Check(site.Urls.Any(u => u.Contains("/api/character/info?") && u.Contains("serverId=2301")), "another character of the same name is looked up on its own server");
    Check(ArnoA2.App.Armory.ArmoryClient.LoadSaved(hubFolder, "Testa", 2301) is { Who.ServerId: 2301 } && ArnoA2.App.Armory.ArmoryClient.LoadSaved(hubFolder, "Testa", 2316) is { Who.ServerId: 2316 }, "each character's lookup is kept apart");
    int asked = site.Urls.Count;
    charHub.ShowCharacter("Testa", 2316, PlayerClass.Gladiator);
    await Settle();
    Check(site.Urls.Count == asked && Text(charHub).Contains("Kromede (EU)"), "switching back shows that character's sheet at once, without asking the site again");
    Check(HubSettings.Load(hubFolder).MyCharacters.Count == 2, "every character found is remembered for next time");
    charHub.Close();
}

Console.WriteLine($"{checks} app checks passed; screenshots in {output}");
return 0;

static async Task<bool> Throws<T>(Func<Task> work) where T : Exception
{
    try
    {
        await work();
        return false;
    }
    catch (T)
    {
        return true;
    }
}

sealed class FakeHttp(string body, System.Net.HttpStatusCode code = System.Net.HttpStatusCode.OK) : HttpMessageHandler
{
    public string Sent { get; private set; } = "";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Sent = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancel);
        return new HttpResponseMessage(code) { Content = new StringContent(body) };
    }
}

sealed class ScriptedHttp(params (int Code, string Body)[] answers) : HttpMessageHandler
{
    int next;
    public List<(string Url, string? Auth, string? Key, string Body)> Sent { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Sent.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), request.Headers.TryGetValues("x-goog-api-key", out var k) ? k.First() : null,
            request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancel)));
        var (code, body) = answers[Math.Min(next++, answers.Length - 1)];
        return new HttpResponseMessage((System.Net.HttpStatusCode)code) { Content = new StringContent(body) };
    }
}


sealed class RoutedHttp(Func<string, (int Code, string Body)> answer) : HttpMessageHandler
{
    public List<string> Urls { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        string url = request.RequestUri!.ToString();
        Urls.Add(url);
        var (code, body) = answer(url);
        return Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode)code) { Content = new StringContent(body) });
    }
}
