using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace SocietyMammet;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IAetheryteList AetheryteList { get; private set; } = null!;

    private const string Command = "/asq";

    public Configuration Config { get; }
    public SocietyData Data { get; }
    public GameState State { get; } = new();

    public XpRecorder Recorder { get; } = new();

    /// <summary>Click a planned society: gearset, teleport, flag.</summary>
    public Travel Travel { get; }

    /// <summary>XP per quest from recorded turn-ins, falling back to the formula.</summary>
    public XpTable Xp { get; private set; } = null!;

    /// <summary>Today's plan from the latest read (null until logged in).</summary>
    public Plan? Plan { get; private set; }

    private readonly WindowSystem windows = new("SocietyMammet");
    private readonly MainWindow mainWindow;
    private readonly Widget widget;

    /// <summary>The widget, for the main window's "show the widget again" button.</summary>
    public Widget Widget => widget;
    private readonly IDtrBarEntry dtrEntry;
    private DateTime lastRead = DateTime.MinValue;
    private bool readFailed;

    /// <summary>What the current plan was made from; a read that changes none of it keeps the plan.</summary>
    private List<object?> planKey = new();

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Data = new SocietyData(new DalamudSheets(DataManager));
        Xp = new XpTable(Data, Config.XpSamples);
        Travel = new Travel(this);
        Log.Information($"Society Mammet: {Data.Societies.Count} societies, {Data.QuestToSociety.Count} daily quests");

        mainWindow = new MainWindow(this);
        widget = new Widget(this, mainWindow);
        windows.AddWindow(mainWindow);
        windows.AddWindow(widget);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Society Mammet. '/asq widget' brings back a widget closed with ×, or else shows or hides it. '/asq xp' plans for leveling, '/asq rep' for reputation, '/asq mode' switches between them.",
        });

        dtrEntry = DtrBar.Get("Society Mammet");
        dtrEntry.OnClick = _ => mainWindow.Toggle();

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += mainWindow.OpenSettings;
        Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Framework.Update -= OnUpdate;
        Travel.Dispose();
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= mainWindow.OpenSettings;
        CommandManager.RemoveHandler(Command);
        dtrEntry.Remove();
        windows.RemoveAllWindows();
    }

    private void OnUpdate(IFramework framework)
    {
        if (!ClientState.IsLoggedIn)
        {
            dtrEntry.Shown = false;
            if (State.Valid || Plan != null)
            {
                // Don't leave the last character's plan on screen, or their XP as the next one's starting point.
                State.Invalidate();
                Recorder.Reset();
                ClearPlan();
            }
            return;
        }

        var now = DateTime.UtcNow;
        if ((now - lastRead).TotalSeconds < 1)
            return;
        lastRead = now;

        try
        {
            State.Read(Data, now);
            if (State.Valid)
            {
                CountRankUps();
                RecordXp(now);
                var key = PlanKey();
                if (Plan == null || !key.SequenceEqual(planKey))
                {
                    Plan = Planner.Build(Data, State.PlanInput(Config.FillWithCombat, Xp, Config.Mode, Config.LatestFirst));
                    planKey = key;
                }
            }
            else
                ClearPlan();
            readFailed = false;
        }
        catch (Exception e)
        {
            // Log once per failure streak, not every second.
            if (!readFailed)
                Log.Error(e, "Failed to read allied society state");
            readFailed = true;
        }

        dtrEntry.Shown = Config.ShowServerInfoBar && State.Valid;
        if (dtrEntry.Shown)
        {
            var taken = State.Societies.Values.Sum(s => s.Accepted);
            dtrEntry.Text = $"ASQ {State.Allowances}/{SocietyData.AllowancesPerDay}";
            dtrEntry.Tooltip = $"{State.Allowances} allied society allowances left"
                + (taken > 0 ? $", {taken} quest{(taken == 1 ? "" : "s")} in your journal" : "")
                + $"\nReset in {Fmt.Until(now, State.NextResetUtc)}";
        }
    }

    private void ClearPlan()
    {
        Plan = null;
        planKey.Clear();
    }

    /// <summary>Everything Planner.Build reads that can change, so it only runs when the answer could be different.</summary>
    private List<object?> PlanKey()
    {
        var key = new List<object?> { State.ContentId, State.Allowances, State.LevelCap, Config.FillWithCombat, Config.Mode, Config.LatestFirst, Xp };
        foreach (var s in Data.Societies)
            if (State[s.Id] is { } st)
                key.Add((st.Rank, st.Reputation, st.Needed, st.Accepted, st.Done, st.RankUpsToday, st.Unlock));
        foreach (var c in Data.CombatClasses.Concat(Data.Crafters).Concat(Data.Gatherers))
            key.Add((State.ClassLevels.GetValueOrDefault(c.ExpArrayIndex), State.ClassExp.GetValueOrDefault(c.ExpArrayIndex)));
        return key;
    }

    /// <summary>
    /// Sets each society's RankUpsToday from the ranks saved at the first read of this game day (saved in the config,
    /// so reloading the plugin mid-day keeps them). A rank-up before the plugin's first read of the day isn't seen.
    /// </summary>
    private void CountRankUps()
    {
        var snap = Config.RankSnapshots.FirstOrDefault(x => x.ContentId == State.ContentId);
        var changed = false;
        if (snap == null || snap.ResetUtc != State.NextResetUtc)
        {
            Config.RankSnapshots.RemoveAll(x => x.ContentId == State.ContentId);
            snap = new RankSnapshot { ContentId = State.ContentId, ResetUtc = State.NextResetUtc };
            Config.RankSnapshots.Add(snap);
            changed = true;
        }
        foreach (var s in Data.Societies)
        {
            if (State[s.Id] is not { } st)
                continue;
            if (!snap.Ranks.TryGetValue(s.Id, out var start) || start <= 0)
            {
                // First sight today, or unlocked today (unlocking isn't a rank-up).
                if (!snap.Ranks.TryGetValue(s.Id, out var old) || old != st.Rank)
                {
                    snap.Ranks[s.Id] = st.Rank;
                    changed = true;
                }
                st.RankUpsToday = 0;
                continue;
            }
            // Only rank-ups to a rank below max open bonus quests.
            st.RankUpsToday = Math.Max(0, Math.Min(st.Rank, s.MaxRank - 1) - start);
        }
        if (changed)
            Config.Save();
    }

    private void RecordXp(DateTime now)
    {
        var samples = Recorder.Update(Data, now, State.CurrentExpIndex, State.CurrentClassJob, State.CurrentLevel,
            State.CurrentExp, State.LevelCap, State.JustCompleted);
        // Only XP societies (Pixies onward): the rest are planned by days to max rank, not XP.
        samples.RemoveAll(x => !Data.ById.TryGetValue(x.Society, out var so) || !so.GivesXp);
        if (samples.Count == 0)
            return;
        Config.XpSamples.AddRange(samples);
        if (Config.XpSamples.Count > 500)
            Config.XpSamples.RemoveRange(0, Config.XpSamples.Count - 500);
        Config.Save();
        Xp = new XpTable(Data, Config.XpSamples);
        Log.Information($"Society Mammet: {Recorder.Status}");
    }

    public void ClearXp()
    {
        Config.XpSamples.Clear();
        Config.Save();
        Xp = new XpTable(Data, Config.XpSamples);
    }

    /// <summary>The next row with quests left whose class isn't the one you're on, for "switch to …".</summary>
    public PlanRow? SwitchHint()
    {
        if (Plan == null || !Data.ExpArrayIndex.TryGetValue(State.CurrentClassJob, out var current))
            return null;
        var next = Plan.Rows.FirstOrDefault(r => r.Left > 0 && r.Class != null);
        return next != null && next.Class!.ExpArrayIndex != current ? next : null;
    }

    /// <summary>Opens the map with a flag on a society's quest-giver.</summary>
    public void FlagSociety(Society s) => Flag(s.Spot);

    /// <summary>Opens the map with a flag on a spot.</summary>
    public void Flag(MapSpot s)
    {
        if (s.Valid)
            GameGui.OpenMapWithMapLink(new MapLinkPayload(s.Territory, s.Map, s.X, s.Y));
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("widget", StringComparison.OrdinalIgnoreCase))
        {
            // Closed with ×: bring it back. Otherwise switch it on or off.
            if (Config.ShowWidget && widget.Dismissed)
                widget.Restore();
            else
            {
                Config.ShowWidget = !Config.ShowWidget;
                widget.Restore();
                Config.Save();
            }
            return;
        }
        var a = args.Trim().ToLowerInvariant();
        if (a is "xp" or "level" or "leveling" or "rep" or "reputation" or "mode")
        {
            SetMode(a == "mode" ? (Config.Mode == PlanMode.Leveling ? PlanMode.Reputation : PlanMode.Leveling)
                : a.StartsWith("rep") ? PlanMode.Reputation : PlanMode.Leveling);
            return;
        }
        if (a.Length > 0)
        {
            Chat.PrintError($"Society Mammet: unknown option '{a}'. Use /asq, /asq widget, /asq xp, /asq rep or /asq mode.");
            return;
        }
        mainWindow.Toggle();
    }

    /// <summary>Switches the plan mode and replans on the next read.</summary>
    public void SetMode(PlanMode mode)
    {
        Config.Mode = mode;
        Config.Save();
    }

    public static string ModeName(PlanMode m) => m == PlanMode.Leveling ? "Leveling" : "Reputation";
}
