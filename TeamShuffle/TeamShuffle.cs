using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Extensions;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using static CounterStrikeSharp.API.Core.Listeners;

namespace TeamShuffle;

public class TeamShuffleConfig : BasePluginConfig
{
  [JsonPropertyName("ConfigVersion")]
  public override int Version { get; set; } = 2;

  [JsonPropertyName("shuffle_mode")]
  public string ShuffleMode { get; set; } = "points";

  [JsonPropertyName("shuffle_streak_round")]
  public int ShuffleStreakRound { get; set; } = 3;

  [JsonPropertyName("shuffle_interval_round")]
  public int ShuffleIntervalRound { get; set; } = 5;

  [JsonPropertyName("shuffle_points_ratio")]
  public float ShufflePointsRatio { get; set; } = 0.3f;

  [JsonPropertyName("shuffle_points_min_round")]
  public int ShufflePointsMinRound { get; set; } = 3;

  [JsonPropertyName("shuffle_cmd")]
  public string ShuffleCommands { get; set; } = "css_shuffle,css_karistir";

  [JsonPropertyName("shuffle_cmd_flag")]
  public string ShuffleCommandFlag { get; set; } = "@css/generic,@css/ban";

  [JsonPropertyName("shuffle_debug_cmd")]
  public string ShuffleDebugCommands { get; set; } = "css_debugshuffle";

  [JsonPropertyName("shuffle_debug_flag")]
  public string ShuffleDebugFlag { get; set; } = "@css/root";

  [JsonPropertyName("disable_valve_balance")]
  public bool DisableValveBalance { get; set; } = true;

  [JsonPropertyName("disable_changeteam")]
  public bool DisableChangeTeam { get; set; } = true;

  [JsonPropertyName("disable_select_spec")]
  public bool DisableSelectSpec { get; set; } = true;

  [JsonPropertyName("shuffle_spec_immune_flag")]
  public string ShuffleSpecImmuneFlag { get; set; } = "@css/ban";

  [JsonPropertyName("shuffle_min_players")]
  public int ShuffleMinPlayers { get; set; } = 4;

  [JsonPropertyName("shuffle_priority")]
  public int ShufflePriority { get; set; } = 1;

  [JsonPropertyName("shuffle_limitteams")]
  public int ShuffleLimitTeams { get; set; } = 2;

  [JsonPropertyName("rating_prior_rounds")]
  public int RatingPriorRounds { get; set; } = 30;

  [JsonPropertyName("rating_memory_rounds")]
  public int RatingMemoryRounds { get; set; } = 500;

  [JsonPropertyName("rating_inactive_days")]
  public int RatingInactiveDays { get; set; } = 30;

  [JsonPropertyName("rating_economy_weight")]
  public float RatingEconomyWeight { get; set; } = 0.35f;

  [JsonPropertyName("rating_health_weight")]
  public float RatingHealthWeight { get; set; } = 0.3f;

  [JsonPropertyName("rating_style_weight")]
  public float RatingStyleWeight { get; set; } = 1f;

  [JsonPropertyName("rating_damage_share")]
  public float RatingDamageShare { get; set; } = 0.35f;

  [JsonPropertyName("rating_flash_share")]
  public float RatingFlashShare { get; set; } = 0.15f;

  [JsonPropertyName("rating_trade_window")]
  public float RatingTradeWindow { get; set; } = 4f;

  [JsonPropertyName("rating_trade_refund")]
  public float RatingTradeRefund { get; set; } = 0.5f;

  [JsonPropertyName("rating_multikill_bonus")]
  public float RatingMultiKillBonus { get; set; } = 0.03f;

  [JsonPropertyName("rating_clutch_bonus")]
  public float RatingClutchBonus { get; set; } = 0.04f;

  [JsonPropertyName("rating_round_end_share")]
  public float RatingRoundEndShare { get; set; } = 0.5f;

  [JsonPropertyName("rating_learn")]
  public bool RatingLearn { get; set; } = true;

  [JsonPropertyName("shuffle_tolerance_ratio")]
  public float ShuffleToleranceRatio { get; set; } = 0.15f;

  [JsonPropertyName("shuffle_announce")]
  public bool ShuffleAnnounce { get; set; } = true;
}

public partial class TeamShuffle : BasePlugin, IPluginConfig<TeamShuffleConfig>
{
  public override string ModuleName => "TeamShuffle";
  public override string ModuleVersion => "1.0.5";
  public override string ModuleAuthor => "ByDexter";
  public override string ModuleDescription => "https://github.com/ByDexterTR/CS2Plugins";

  private const string BlockSound = "EndMatch.ItemRevealSingle";

  private const int CurrentConfigVersion = 2;

  private string ChatPrefix => Localizer["chat_prefix"];

  public TeamShuffleConfig Config { get; set; } = new();

  private readonly Dictionary<ulong, PlayerStats> stats = new();
  private readonly Dictionary<int, CsTeam> planned = new();
  private int lastWinner;
  private int winStreak;
  private int roundsSinceShuffle;
  private bool pending;
  private bool wasWarmup = true;
  private bool pistolRound;
  private bool roundLive;
  private CCSGameRulesProxy? gameRulesProxy;
  private ConVar<bool>? cvHalftime;
  private ConVar<int>? cvMaxRounds;
  private ConVar<float>? cvJoinGraceTime;
  private readonly HashSet<uint> spawnedThisRound = [];
  private int upgradedFrom;

  public void OnConfigParsed(TeamShuffleConfig config)
  {
    if (config.Version < CurrentConfigVersion)
    {
      upgradedFrom = Math.Max(1, config.Version);
      config.Version = CurrentConfigVersion;
    }

    config.ShuffleStreakRound = Math.Max(1, config.ShuffleStreakRound);
    config.ShuffleIntervalRound = Math.Max(1, config.ShuffleIntervalRound);
    config.ShuffleMinPlayers = Math.Max(2, config.ShuffleMinPlayers);
    config.ShuffleLimitTeams = Math.Max(2, config.ShuffleLimitTeams);
    config.ShufflePriority = Math.Clamp(config.ShufflePriority, 0, 3);
    config.RatingPriorRounds = Math.Max(1, config.RatingPriorRounds);
    config.RatingMemoryRounds = Math.Max(10, config.RatingMemoryRounds);
    config.RatingInactiveDays = Math.Max(1, config.RatingInactiveDays);
    config.RatingEconomyWeight = Math.Clamp(config.RatingEconomyWeight, 0f, 1f);
    config.RatingHealthWeight = Math.Clamp(config.RatingHealthWeight, 0f, 1f);
    config.RatingStyleWeight = Math.Clamp(config.RatingStyleWeight, 0f, 3f);
    config.RatingDamageShare = Math.Clamp(config.RatingDamageShare, 0f, 0.9f);
    config.RatingFlashShare = Math.Clamp(config.RatingFlashShare, 0f, 0.9f - config.RatingDamageShare);
    config.RatingTradeWindow = Math.Clamp(config.RatingTradeWindow, 0f, 10f);
    config.RatingTradeRefund = Math.Clamp(config.RatingTradeRefund, 0f, 1f);
    config.RatingMultiKillBonus = Math.Clamp(config.RatingMultiKillBonus, 0f, 0.5f);
    config.RatingClutchBonus = Math.Clamp(config.RatingClutchBonus, 0f, 0.5f);
    config.RatingRoundEndShare = Math.Clamp(config.RatingRoundEndShare, 0f, 1f);
    config.ShufflePointsRatio = Math.Clamp(config.ShufflePointsRatio, 0.01f, 10f);
    config.ShufflePointsMinRound = Math.Max(0, config.ShufflePointsMinRound);
    config.ShuffleToleranceRatio = Math.Clamp(config.ShuffleToleranceRatio, 0f, 10f);
    Config = config;
  }

  public override void Load(bool hotReload)
  {
    RegisterEventHandler<EventPlayerHurt>(OnPlayerHurt);
    RegisterEventHandler<EventPlayerSpawn>(OnPlayerSpawn);
    RegisterEventHandler<EventPlayerDeath>(OnPlayerDeath);
    RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);
    RegisterEventHandler<EventRoundMvp>(OnRoundMvp);
    RegisterEventHandler<EventWarmupEnd>(OnWarmupEnd);
    RegisterEventHandler<EventRoundPrestart>(OnRoundPrestart);
    RegisterEventHandler<EventRoundStart>(OnRoundStart);
    RegisterEventHandler<EventRoundFreezeEnd>(OnRoundFreezeEnd);
    RegisterEventHandler<EventBombPlanted>(OnBombPlanted);
    RegisterEventHandler<EventBombDefused>(OnBombDefused);
    RegisterEventHandler<EventRoundEnd>(OnRoundEnd);
    RegisterEventHandler<EventPlayerConnectFull>(OnPlayerConnectFull);
    AddCommandListener("jointeam", OnJoinTeam);
    RegisterListener<OnMapStart>(OnMapStarted);
    RegisterListener<OnMapEnd>(SaveAll);

    foreach (var name in Util.Split(Config.ShuffleCommands))
      AddCommand(name, "Takim karistirma", OnShuffleCommand);

    foreach (var name in Util.Split(Config.ShuffleDebugCommands))
      AddCommand(name, "Takim gucu dokumu", OnDebugCommand);

    LoadModel();
    ApplyConVars();
    AddTimer(AutosaveInterval, SaveAll, CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);

    Server.NextWorldUpdate(() =>
    {
      if (upgradedFrom > 0)
        UpgradeConfig();

      if (currentMap.Length == 0)
        currentMap = Server.MapName ?? "";

      foreach (var player in Utilities.GetPlayers())
      {
        if (player == null || !player.IsValid)
          continue;

        LoadStats(player);
      }
    });
  }

  public override void Unload(bool hotReload) => SaveAll();

  private void UpgradeConfig()
  {
    int from = upgradedFrom;
    upgradedFrom = 0;

    try
    {
      string path = Config.GetConfigPath();

      if (File.Exists(path))
        File.Copy(path, Path.ChangeExtension(path, $".v{from}.json"), true);

      Config.Update();
      Logger.LogInformation("TeamShuffle: config surum {From} -> {To} yapisina tasindi", from, CurrentConfigVersion);
    }
    catch (Exception ex)
    {
      Logger.LogError("TeamShuffle: config yazilamadi: {Message}", ex.Message);
    }
  }

  private void OnMapStarted(string mapName)
  {
    currentMap = mapName ?? "";
    roundLive = false;
    gameRulesProxy = null;
    spawnedThisRound.Clear();
    planned.Clear();
    ResetImpact();

    lastWinner = 0;
    winStreak = 0;
    roundsSinceShuffle = 0;
    pending = false;
    wasWarmup = true;

    AddTimer(2.0f, ApplyConVars);
  }

  private void ApplyConVars()
  {
    if (Config.DisableValveBalance)
    {
      Server.ExecuteCommand("mp_autoteambalance 0");
      Server.ExecuteCommand("mp_limitteams 0");
    }
  }

  private CCSGameRules? GameRules()
  {
    if (gameRulesProxy == null || !gameRulesProxy.IsValid)
      gameRulesProxy = Utilities.FindAllEntitiesByDesignerName<CCSGameRulesProxy>("cs_gamerules").FirstOrDefault();

    return gameRulesProxy?.GameRules;
  }

  private bool IsWarmup()
  {
    var rules = GameRules();
    return rules == null || rules.WarmupPeriod;
  }

  private bool CanSpawnNow()
  {
    if (IsWarmup())
      return true;

    var rules = GameRules();
    if (rules == null)
      return false;

    if (rules.FreezePeriod)
      return true;

    if (!roundLive)
      return false;

    cvJoinGraceTime ??= ConVar<float>.Find("mp_join_grace_time");

    float grace = cvJoinGraceTime?.Value ?? 15f;
    float elapsed = Server.CurrentTime - rules.RoundStartTime;

    return elapsed >= 0f && elapsed <= grace;
  }

  private bool MaySpawn(uint raw) => CanSpawnNow() && (IsWarmup() || !spawnedThisRound.Contains(raw));

  private void TryRespawn(CCSPlayerController player)
  {
    if (player == null || !player.IsValid || player.IsBot || player.IsHLTV)
      return;

    uint raw = player.EntityHandle.Raw;
    if (!MaySpawn(raw))
      return;

    static bool Dead(CCSPlayerController? p) =>
      p != null && p.IsValid && !Util.IsAlive(p)
      && (p.Team == CsTeam.Terrorist || p.Team == CsTeam.CounterTerrorist);

    Server.NextFrame(() =>
    {
      var target = new CHandle<CCSPlayerController>(raw).Value;
      if (Dead(target))
        target!.Respawn();
    });

    AddTimer(0.6f, () =>
    {
      var target = new CHandle<CCSPlayerController>(raw).Value;
      if (Dead(target) && MaySpawn(raw))
        target!.Respawn();
    });
  }

  private bool IsPistolRound()
  {
    var rules = GameRules();
    if (rules == null)
      return false;

    cvHalftime ??= ConVar<bool>.Find("mp_halftime");
    cvMaxRounds ??= ConVar<int>.Find("mp_maxrounds");

    bool halftime = cvHalftime?.Value ?? false;
    int maxRounds = cvMaxRounds?.Value ?? 0;

    return rules.TotalRoundsPlayed == 0
      || (halftime && maxRounds / 2 == rules.TotalRoundsPlayed)
      || rules.GameRestart;
  }

  private (float Ct, float T) TeamPower()
  {
    var entries = Rated(Utilities.GetPlayers().Where(IsPlaying).ToList());

    float ct = entries.Where(e => e.Player.Team == CsTeam.CounterTerrorist).Sum(e => e.Rating);
    float t = entries.Where(e => e.Player.Team == CsTeam.Terrorist).Sum(e => e.Rating);

    return (ct, t);
  }

  private static (int Ct, int T) TeamScores()
  {
    int ct = 0;
    int t = 0;

    foreach (var team in Utilities.FindAllEntitiesByDesignerName<CCSTeam>("cs_team_manager"))
    {
      if (team.TeamNum == (int)CsTeam.CounterTerrorist)
        ct = team.Score;
      else if (team.TeamNum == (int)CsTeam.Terrorist)
        t = team.Score;
    }

    return (ct, t);
  }

  private CsTeam? PriorityTeam()
  {
    switch (Config.ShufflePriority)
    {
      case 2:
        return CsTeam.Terrorist;

      case 3:
        return CsTeam.CounterTerrorist;

      case 1:
        var (ct, t) = TeamScores();
        if (ct == t)
          return null;

        return ct < t ? CsTeam.CounterTerrorist : CsTeam.Terrorist;

      default:
        return null;
    }
  }

  private bool BelowMinPlayers() =>
    Utilities.GetPlayers().Count(IsPlaying) < Config.ShuffleMinPlayers;

  private static bool IsPlaying(CCSPlayerController? player) =>
    player != null && player.IsValid && !player.IsBot && !player.IsHLTV
    && (player.Team == CsTeam.Terrorist || player.Team == CsTeam.CounterTerrorist);

  private PlayerStats? GetStats(CCSPlayerController? player)
  {
    if (player == null || !player.IsValid || player.IsBot || player.IsHLTV)
      return null;

    ulong key = Util.SteamId(player);
    if (key == 0UL)
      return null;

    if (!loadedStats.Contains(key))
      LoadStats(player);

    if (!stats.TryGetValue(key, out var entry))
    {
      entry = NewStats();
      stats[key] = entry;
    }

    return entry;
  }

  private HookResult OnPlayerHurt(EventPlayerHurt @event, GameEventInfo info)
  {
    if (impactLive)
      ImpactHurt(@event);

    return HookResult.Continue;
  }

  private HookResult OnPlayerSpawn(EventPlayerSpawn @event, GameEventInfo info)
  {
    var spawned = @event.Userid;
    if (spawned == null || !spawned.IsValid)
      return HookResult.Continue;

    spawnedThisRound.Add(spawned.EntityHandle.Raw);

    if (impactLive)
      ImpactSpawn(spawned);

    return HookResult.Continue;
  }

  private HookResult OnPlayerDisconnect(EventPlayerDisconnect @event, GameEventInfo info)
  {
    var player = @event.Userid;

    if (player != null && player.IsValid)
      spawnedThisRound.Remove(player.EntityHandle.Raw);

    int userId = Util.UserId(player);
    if (userId >= 0)
      planned.Remove(userId);

    if (player != null && player.IsValid && impactLive)
      ImpactLeave(player);

    ulong steamId = Util.SteamId(player);
    if (steamId != 0UL)
    {
      bool loading = pendingLoads.Remove(steamId);

      if (stats.Remove(steamId, out var entry) && !loading)
        SaveStats(steamId, entry);

      loadedStats.Remove(steamId);
    }

    return HookResult.Continue;
  }

  private HookResult OnPlayerDeath(EventPlayerDeath @event, GameEventInfo info)
  {
    if (impactLive)
      ImpactKill(@event);

    return HookResult.Continue;
  }

  private HookResult OnRoundMvp(EventRoundMvp @event, GameEventInfo info)
  {
    if (IsWarmup())
      return HookResult.Continue;

    CCSPlayerController? mvp;

    try
    {
      mvp = @event.Userid;
    }
    catch (NativeException)
    {
      return HookResult.Continue;
    }

    var entry = GetStats(mvp);
    if (entry != null)
    {
      entry.Mvp++;
      entry.Dirty = true;
    }

    return HookResult.Continue;
  }

  private HookResult OnWarmupEnd(EventWarmupEnd @event, GameEventInfo info)
  {
    LeaveWarmup();
    return HookResult.Continue;
  }

  private void LeaveWarmup()
  {
    wasWarmup = false;

    ResetCounters();
    pending = false;
    planned.Clear();

    Equalize();
    ApplyPlanned();
  }

  private HookResult OnRoundPrestart(EventRoundPrestart @event, GameEventInfo info)
  {
    spawnedThisRound.Clear();

    if (IsWarmup())
    {
      planned.Clear();
      return HookResult.Continue;
    }

    ApplyPlanned();
    Equalize();
    ApplyPlanned();

    return HookResult.Continue;
  }

  private void ApplyPlanned()
  {
    if (planned.Count == 0)
      return;

    foreach (var (userId, team) in planned)
    {
      var player = Util.FromUserId(userId);
      if (!IsPlaying(player) || player!.Team == team)
        continue;

      player.SwitchTeam(team);
      player.PrintToChat($" {CC.Orchid}{ChatPrefix}{CC.Default} {Localizer["teamshuffle.moved", TeamName(team)]}");
    }

    planned.Clear();
  }

  private HookResult OnRoundStart(EventRoundStart @event, GameEventInfo info)
  {
    ResetImpact();

    if (IsWarmup())
    {
      wasWarmup = true;
      roundLive = false;
      return HookResult.Continue;
    }

    pistolRound = IsPistolRound();
    roundLive = true;

    if (pistolRound)
    {
      winStreak = 0;
      lastWinner = 0;
    }

    if (wasWarmup)
      LeaveWarmup();

    return HookResult.Continue;
  }

  private HookResult OnRoundEnd(EventRoundEnd @event, GameEventInfo info)
  {
    if (IsWarmup())
      return HookResult.Continue;

    int winner = @event.Winner;

    ImpactEnd(winner);
    roundLive = false;

    if (!pistolRound && (winner == (int)CsTeam.Terrorist || winner == (int)CsTeam.CounterTerrorist))
    {
      if (winner == lastWinner)
        winStreak++;
      else
      {
        lastWinner = winner;
        winStreak = 1;
      }
    }

    roundsSinceShuffle++;

    string mode = Config.ShuffleMode.Trim().ToLowerInvariant();
    bool trigger = pending;
    string reason = Localizer["teamshuffle.reason_manual"];

    if (pistolRound)
      trigger = false;

    if (!trigger && mode == "streak" && winStreak >= Config.ShuffleStreakRound)
    {
      trigger = true;
      reason = Localizer["teamshuffle.reason_streak", winStreak];
    }

    if (!trigger && (mode == "interval" || mode == "auto") && roundsSinceShuffle >= Config.ShuffleIntervalRound)
    {
      trigger = true;
      reason = Localizer["teamshuffle.reason_interval", roundsSinceShuffle];
    }

    if (!trigger && mode == "points" && roundsSinceShuffle >= Config.ShufflePointsMinRound)
    {
      var (ctPower, tPower) = TeamPower();
      float low = Math.Min(ctPower, tPower);

      if (low > 0f)
      {
        float ratio = Math.Abs(ctPower - tPower) / low;

        if (ratio >= Config.ShufflePointsRatio)
        {
          trigger = true;
          reason = Localizer["teamshuffle.reason_points", (int)Math.Round(ratio * 100f)];
        }
      }
    }

    if (!trigger)
      return HookResult.Continue;

    bool manual = pending;
    pending = false;

    if (Shuffle(reason, manual))
      ResetCounters();

    return HookResult.Continue;
  }

  private void ResetCounters()
  {
    winStreak = 0;
    lastWinner = 0;
    roundsSinceShuffle = 0;
  }

  public void OnShuffleCommand(CCSPlayerController? player, CommandInfo info)
  {
    if (!Util.HasAccess(player, Config.ShuffleCommandFlag))
    {
      Reply(player, info, Localizer["teamshuffle.no_access"]);
      return;
    }

    if (IsWarmup())
    {
      Reply(player, info, Localizer["teamshuffle.warmup"]);
      return;
    }

    int count = Utilities.GetPlayers().Count(IsPlaying);
    if (count < Config.ShuffleMinPlayers || count < 2)
    {
      Reply(player, info, Localizer["teamshuffle.not_enough", Config.ShuffleMinPlayers]);
      return;
    }

    pending = true;
    Reply(player, info, Localizer["teamshuffle.queued"]);
  }

  public void OnDebugCommand(CCSPlayerController? player, CommandInfo info)
  {
    if (!Util.HasAccess(player, Config.ShuffleDebugFlag))
    {
      Reply(player, info, Localizer["teamshuffle.no_access"]);
      return;
    }

    var entries = Rated(Utilities.GetPlayers().Where(IsPlaying).ToList());

    float ctPower = entries.Where(e => e.Player.Team == CsTeam.CounterTerrorist).Sum(e => e.Rating);
    float tPower = entries.Where(e => e.Player.Team == CsTeam.Terrorist).Sum(e => e.Rating);
    int ctCount = entries.Count(e => e.Player.Team == CsTeam.CounterTerrorist);
    int tCount = entries.Count - ctCount;

    float low = Math.Min(ctPower, tPower);
    int gap = low > 0f ? (int)Math.Round(Math.Abs(ctPower - tPower) / low * 100f) : 0;

    string header = Localizer["teamshuffle.debug_power",
      ctPower.ToString("0.00"), ctCount, tPower.ToString("0.00"), tCount, gap];

    Reply(player, info, header);

    if (player != null && player.IsValid)
      Reply(player, info, Localizer["teamshuffle.debug_console"]);

    Write(player, header);

    foreach (var entry in entries)
    {
      ulong steamId = Util.SteamId(entry.Player);
      stats.TryGetValue(steamId, out var record);

      int kills = record?.Kills ?? 0;
      int headshots = record == null ? 0 : PlayerStats.Bucket(record.KillZones, "head");

      Write(player, Localizer["teamshuffle.debug_player",
        entry.Player.PlayerName,
        Localizer[entry.Player.Team == CsTeam.CounterTerrorist ? "teamshuffle.team_ct" : "teamshuffle.team_t"],
        entry.Rating.ToString("0.00"),
        (record == null ? 0.0 : record.Sigma / RatingScale).ToString("0.00"),
        record?.Rounds ?? 0,
        kills,
        record?.Deaths ?? 0,
        record?.Assists ?? 0,
        kills > 0 ? headshots * 100 / kills : 0]);
    }
  }

  private static void Write(CCSPlayerController? player, string line)
  {
    if (player != null && player.IsValid)
      player.PrintToConsole(line);
    else
      Server.PrintToConsole(line);
  }

  private void Reply(CCSPlayerController? player, CommandInfo info, string message)
  {
    if (player != null && player.IsValid)
      player.PrintToChat($" {CC.Orchid}{ChatPrefix}{CC.Default} {message}");
    else
      info.ReplyToCommand($"[{ChatPrefix}] {message}");
  }

  private bool Shuffle(string reason, bool manual)
  {
    var players = Utilities.GetPlayers().Where(IsPlaying).ToList();

    if (players.Count < Config.ShuffleMinPlayers || players.Count < 2)
      return false;

    var entries = Rated(players);

    float ctNow = 0f;
    float tNow = 0f;
    int ctCount = 0;

    foreach (var entry in entries)
    {
      if (entry.Player.Team == CsTeam.CounterTerrorist)
      {
        ctNow += entry.Rating;
        ctCount++;
      }
      else
        tNow += entry.Rating;
    }

    var (groupA, groupB, sumA, sumB) = Split(entries);

    bool countsOk = Math.Abs(ctCount * 2 - entries.Count) <= 1;
    float gapNow = Gap(ctNow, tNow);
    bool balanced = countsOk && Math.Min(ctNow, tNow) > 0f && gapNow <= Config.ShuffleToleranceRatio;

    if (!balanced && !manual && countsOk && Gap(sumA, sumB) >= gapNow - 0.01f)
      balanced = true;

    if (balanced)
    {
      if (Config.ShuffleAnnounce)
        Server.PrintToChatAll($" {CC.Orchid}{ChatPrefix}{CC.Default} {Localizer["teamshuffle.already_balanced"]}");

      return true;
    }

    int keepA = 0;
    int keepB = 0;

    foreach (var player in groupA)
    {
      if (player.Team == CsTeam.CounterTerrorist) keepA++;
      else keepB++;
    }

    foreach (var player in groupB)
    {
      if (player.Team == CsTeam.Terrorist) keepA++;
      else keepB++;
    }

    var priority = groupA.Count > groupB.Count ? PriorityTeam() : null;
    var teamA = priority ?? (keepA >= keepB ? CsTeam.CounterTerrorist : CsTeam.Terrorist);
    var teamB = teamA == CsTeam.CounterTerrorist ? CsTeam.Terrorist : CsTeam.CounterTerrorist;

    planned.Clear();
    int moved = Plan(groupA, teamA) + Plan(groupB, teamB);

    if (Config.ShuffleAnnounce)
      Server.PrintToChatAll($" {CC.Orchid}{ChatPrefix}{CC.Default} {Localizer["teamshuffle.shuffled", reason, moved]}");

    return true;
  }

  private static float Gap(float a, float b)
  {
    float low = Math.Min(a, b);
    if (low > 0f)
      return Math.Abs(a - b) / low;

    return a == b ? 0f : float.MaxValue;
  }

  private static (List<CCSPlayerController> A, List<CCSPlayerController> B, float SumA, float SumB) Split(
    List<(CCSPlayerController Player, float Rating)> entries)
  {
    List<(CCSPlayerController Player, float Rating)> a = [];
    List<(CCSPlayerController Player, float Rating)> b = [];
    float sumA = 0f;
    float sumB = 0f;

    int capA = (entries.Count + 1) / 2;
    int capB = entries.Count / 2;

    foreach (var entry in entries)
    {
      if (b.Count >= capB || (a.Count < capA && sumA <= sumB))
      {
        a.Add(entry);
        sumA += entry.Rating;
      }
      else
      {
        b.Add(entry);
        sumB += entry.Rating;
      }
    }

    for (int pass = 0; pass < 8; pass++)
    {
      float diff = Math.Abs(sumA - sumB);
      int bestI = -1;
      int bestJ = -1;
      float bestDiff = diff - 0.001f;

      for (int i = 0; i < a.Count; i++)
      {
        for (int j = 0; j < b.Count; j++)
        {
          float delta = a[i].Rating - b[j].Rating;
          float next = Math.Abs(sumA - sumB - 2f * delta);

          if (next < bestDiff)
          {
            bestDiff = next;
            bestI = i;
            bestJ = j;
          }
        }
      }

      if (bestI < 0)
        break;

      var swap = a[bestI];
      float moved = swap.Rating - b[bestJ].Rating;
      a[bestI] = b[bestJ];
      b[bestJ] = swap;
      sumA -= moved;
      sumB += moved;
    }

    return (a.ConvertAll(e => e.Player), b.ConvertAll(e => e.Player), sumA, sumB);
  }

  private int Plan(List<CCSPlayerController> group, CsTeam team)
  {
    int count = 0;

    foreach (var player in group)
    {
      if (!player.IsValid || player.Team == team)
        continue;

      int userId = Util.UserId(player);
      if (userId < 0)
        continue;

      planned[userId] = team;
      count++;
    }

    return count;
  }

  private void Equalize()
  {
    var players = Utilities.GetPlayers().Where(IsPlaying).ToList();

    if (players.Count < Config.ShuffleMinPlayers || players.Count < 2)
      return;

    var entries = Rated(players);

    var ct = entries.Where(e => e.Player.Team == CsTeam.CounterTerrorist).ToList();
    var t = entries.Where(e => e.Player.Team == CsTeam.Terrorist).ToList();

    if (Math.Abs(ct.Count - t.Count) < Config.ShuffleLimitTeams)
      return;

    var bigger = ct.Count > t.Count ? ct : t;
    var smaller = ct.Count > t.Count ? t : ct;
    var target = ct.Count > t.Count ? CsTeam.Terrorist : CsTeam.CounterTerrorist;

    float biggerPower = bigger.Sum(e => e.Rating);
    float smallerPower = smaller.Sum(e => e.Rating);

    int difference = bigger.Count - smaller.Count;
    int moves = difference / 2;

    if (difference % 2 == 1 && PriorityTeam() == target)
      moves++;
    var pool = bigger.ToList();

    planned.Clear();

    for (int i = 0; i < moves && pool.Count > 0; i++)
    {
      var pick = pool
        .OrderBy(e => Math.Abs(biggerPower - e.Rating - (smallerPower + e.Rating)))
        .First();

      pool.Remove(pick);
      biggerPower -= pick.Rating;
      smallerPower += pick.Rating;

      int userId = Util.UserId(pick.Player);
      if (userId >= 0)
        planned[userId] = target;
    }

    if (planned.Count == 0)
      return;

    ResetCounters();

    if (Config.ShuffleAnnounce)
      Server.PrintToChatAll($" {CC.Orchid}{ChatPrefix}{CC.Default} {Localizer["teamshuffle.equalized", planned.Count]}");
  }

  private static void PlayBlocked(CCSPlayerController player)
  {
    if (!player.IsValid || player.IsBot)
      return;

    player.EmitSound(BlockSound, new RecipientFilter(player), 0.8f);
  }

  private string TeamName(CsTeam team) => team == CsTeam.CounterTerrorist
    ? $"{CC.Blue}{Localizer["teamshuffle.team_ct"]}{CC.Default}"
    : $"{CC.Gold}{Localizer["teamshuffle.team_t"]}{CC.Default}";

  private HookResult OnPlayerConnectFull(EventPlayerConnectFull @event, GameEventInfo info)
  {
    var joined = @event.Userid;
    if (joined != null && joined.IsValid)
      LoadStats(joined);

    int userId = Util.UserId(joined);
    if (userId < 0)
      return HookResult.Continue;

    AddTimer(1.0f, () =>
    {
      var player = Util.FromUserId(userId);
      if (player == null || player.IsBot || player.IsHLTV)
        return;

      if (!Config.DisableChangeTeam || IsWarmup() || BelowMinPlayers())
        return;

      if (player.Team == CsTeam.Terrorist || player.Team == CsTeam.CounterTerrorist)
        return;

      AutoAssign(player);
    });

    return HookResult.Continue;
  }

  public HookResult OnJoinTeam(CCSPlayerController? player, CommandInfo info)
  {
    if (player == null || !player.IsValid || player.IsBot || player.IsHLTV || IsWarmup() || BelowMinPlayers())
      return HookResult.Continue;

    if (!int.TryParse(info.GetArg(1), out int target))
      return HookResult.Continue;

    if (target == (int)CsTeam.Spectator)
    {
      if (!Config.DisableSelectSpec || Util.HasAccess(player, Config.ShuffleSpecImmuneFlag))
        return HookResult.Continue;

      PlayBlocked(player);
      return HookResult.Handled;
    }

    if (!Config.DisableChangeTeam)
      return HookResult.Continue;

    if (player.Team == CsTeam.Terrorist || player.Team == CsTeam.CounterTerrorist)
    {
      if (!Util.IsAlive(player) && MaySpawn(player.EntityHandle.Raw))
      {
        TryRespawn(player);
        return HookResult.Handled;
      }

      PlayBlocked(player);
      return HookResult.Handled;
    }

    AutoAssign(player);
    return HookResult.Handled;
  }

  private void AutoAssign(CCSPlayerController player)
  {
    var others = Utilities.GetPlayers()
      .Where(p => IsPlaying(p) && p.Handle != player.Handle)
      .ToList();

    int ctCount = others.Count(p => p.Team == CsTeam.CounterTerrorist);
    int tCount = others.Count - ctCount;

    CsTeam team;

    var priority = PriorityTeam();

    if (ctCount != tCount)
      team = ctCount < tCount ? CsTeam.CounterTerrorist : CsTeam.Terrorist;
    else if (priority != null)
      team = priority.Value;
    else
    {
      var entries = Rated(others);
      float ctPower = entries.Where(e => e.Player.Team == CsTeam.CounterTerrorist).Sum(e => e.Rating);
      float tPower = entries.Where(e => e.Player.Team == CsTeam.Terrorist).Sum(e => e.Rating);
      team = ctPower <= tPower ? CsTeam.CounterTerrorist : CsTeam.Terrorist;
    }

    player.ChangeTeam(team);
    player.PrintToChat($" {CC.Orchid}{ChatPrefix}{CC.Default} {Localizer["teamshuffle.auto_assigned", TeamName(team)]}");
    TryRespawn(player);
  }
}
