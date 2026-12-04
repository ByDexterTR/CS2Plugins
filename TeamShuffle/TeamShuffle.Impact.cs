using System.Text.Json;
using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;

namespace TeamShuffle;

public class WinModel
{
  public static readonly double[] Prior = [0.0, 0.6, 2.2, 0.6, 1.4];

  [JsonPropertyName("version")]
  public int Version { get; set; } = 1;

  [JsonPropertyName("weights")]
  public double[] Weights { get; set; } = [.. Prior];

  [JsonPropertyName("maps")]
  public Dictionary<string, double> Maps { get; set; } = [];

  [JsonPropertyName("mean")]
  public double Mean { get; set; }

  [JsonPropertyName("noise")]
  public double Noise { get; set; } = 0.09;

  [JsonPropertyName("samples")]
  public long Samples { get; set; }

  [JsonIgnore]
  public bool Dirty;
}

public partial class TeamShuffle
{
  private const int Slots = 64;
  private const int T = (int)CsTeam.Terrorist;
  private const int Ct = (int)CsTeam.CounterTerrorist;
  private const float EconomyBase = 1000f;
  private const double LearnRate = 0.01;
  private const double LearnPull = 0.01;
  private const double PopulationRate = 0.001;
  private const int MaxSnapshots = 32;
  private const float ScoreFloor = -1.5f;
  private const float ScoreCeiling = 2.5f;

  private readonly record struct Snapshot(float Diff, float Ratio, float Planted, float Economy);

  private struct Death
  {
    public int Slot;
    public int Killer;
    public float Time;
    public float Penalty;
    public bool Refunded;
  }

  private struct Alive
  {
    public int T;
    public int Ct;
    public float EquipT;
    public float EquipCt;
    public int LastT;
    public int LastCt;
  }

  private WinModel model = new();
  private string currentMap = "";

  private readonly uint[] slotOwner = new uint[Slots];
  private readonly int[] slotTeam = new int[Slots];
  private readonly float[] roundScore = new float[Slots];
  private readonly int[] slotHealth = new int[Slots];
  private readonly int[] slotEquipment = new int[Slots];
  private readonly int[] lifeKills = new int[Slots];
  private readonly int[] aliveSlots = new int[Slots];
  private readonly int[,] dealt = new int[Slots, Slots];
  private readonly int[,] firstHealth = new int[Slots, Slots];
  private readonly List<Death> deaths = new(Slots);
  private readonly List<Snapshot> snapshots = new(MaxSnapshots);

  private bool impactLive;
  private bool bombPlanted;
  private bool firstKillTaken;
  private int aliveCount;
  private int planterSlot = -1;
  private int defuserSlot = -1;
  private int clutchT = -1;
  private int clutchCt = -1;
  private int clutchTEnemies;
  private int clutchCtEnemies;
  private float lastWinT = 0.5f;

  private string ModelFile => Path.Combine(ModuleDirectory, "model.json");

  private void LoadModel()
  {
    try
    {
      if (File.Exists(ModelFile))
        model = JsonSerializer.Deserialize<WinModel>(File.ReadAllText(ModelFile)) ?? new WinModel();
    }
    catch (Exception ex)
    {
      model = new WinModel();
      Logger.LogError("TeamShuffle: {File} okunamadi: {Message}", ModelFile, ex.Message);
    }

    if (model.Weights.Length != WinModel.Prior.Length || model.Weights.Any(w => !double.IsFinite(w)))
      model.Weights = [.. WinModel.Prior];

    if (!double.IsFinite(model.Mean))
      model.Mean = 0.0;

    model.Noise = double.IsFinite(model.Noise) ? Math.Clamp(model.Noise, 0.005, 1.0) : 0.09;
  }

  private void SaveModel()
  {
    if (!model.Dirty)
      return;

    string payload;

    try
    {
      payload = JsonSerializer.Serialize(model, StatsJson);
    }
    catch (Exception ex)
    {
      Logger.LogError("TeamShuffle: model yazilamadi: {Message}", ex.Message);
      return;
    }

    model.Dirty = false;
    WriteFile(ModelFile, payload);
  }

  private void LearnPopulation(double score, double spread)
  {
    model.Mean += PopulationRate * (score - model.Mean);
    model.Noise = Math.Clamp(model.Noise + PopulationRate * (spread - model.Noise), 0.005, 1.0);
    model.Dirty = true;
  }

  private void ResetImpact()
  {
    impactLive = false;
    bombPlanted = false;
    firstKillTaken = false;
    planterSlot = -1;
    defuserSlot = -1;
    clutchT = -1;
    clutchCt = -1;
    lastWinT = 0.5f;

    Array.Clear(slotOwner);
    Array.Clear(roundScore);
    Array.Clear(lifeKills);
    Array.Clear(dealt);
    deaths.Clear();
    snapshots.Clear();
  }

  private HookResult OnRoundFreezeEnd(EventRoundFreezeEnd @event, GameEventInfo info)
  {
    ResetImpact();

    if (IsWarmup())
      return HookResult.Continue;

    foreach (var player in Utilities.GetPlayers())
    {
      if (player.IsValid && !player.IsHLTV && Util.IsAlive(player))
        Join(player);
    }

    var alive = Scan(-1);
    lastWinT = WinT(alive, false);
    Record(alive, false);
    impactLive = true;

    return HookResult.Continue;
  }

  private void Join(CCSPlayerController player)
  {
    int slot = player.Slot;
    int team = player.TeamNum;

    if (slot < 0 || slot >= Slots || (team != T && team != Ct))
      return;

    slotOwner[slot] = player.EntityHandle.Raw;
    slotTeam[slot] = team;
    slotHealth[slot] = -1;
    roundScore[slot] = 0f;
    lifeKills[slot] = 0;

    for (int i = 0; i < Slots; i++)
    {
      dealt[slot, i] = 0;
      dealt[i, slot] = 0;
    }
  }

  private void ImpactSpawn(CCSPlayerController player)
  {
    int slot = player.Slot;
    if (slot < 0 || slot >= Slots)
      return;

    if (slotOwner[slot] != player.EntityHandle.Raw)
      Join(player);
    else
      slotHealth[slot] = -1;

    Server.NextFrame(RefreshWinT);
  }

  private void RefreshWinT()
  {
    if (impactLive)
      lastWinT = WinT(Scan(-1), bombPlanted);
  }

  private void ImpactLeave(CCSPlayerController player)
  {
    int slot = player.Slot;
    if (slot < 0 || slot >= Slots || slotOwner[slot] != player.EntityHandle.Raw)
      return;

    var entry = GetStats(player);
    if (entry != null)
    {
      BucketLife(slot, entry);
      Observe(entry, Math.Clamp(roundScore[slot], ScoreFloor, ScoreCeiling), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    slotOwner[slot] = 0;
  }

  private Alive Scan(int skip)
  {
    var alive = new Alive { LastT = -1, LastCt = -1 };
    aliveCount = 0;

    foreach (var player in Utilities.GetPlayers())
    {
      if (!player.IsValid || player.IsHLTV)
        continue;

      int slot = player.Slot;
      int team = player.TeamNum;

      if (slot == skip || slot < 0 || slot >= Slots || (team != T && team != Ct))
        continue;

      var pawn = player.PlayerPawn.Value;
      if (pawn == null || !pawn.IsValid || pawn.LifeState != (byte)LifeState_t.LIFE_ALIVE)
        continue;

      int equipment = pawn.CurrentEquipmentValue;
      slotEquipment[slot] = equipment;
      aliveSlots[aliveCount++] = slot;

      if (team == T)
      {
        alive.T++;
        alive.EquipT += equipment;
        alive.LastT = slot;
      }
      else
      {
        alive.Ct++;
        alive.EquipCt += equipment;
        alive.LastCt = slot;
      }
    }

    return alive;
  }

  private static Snapshot Features(Alive alive, bool planted)
  {
    float averageT = alive.T > 0 ? alive.EquipT / alive.T : 0f;
    float averageCt = alive.Ct > 0 ? alive.EquipCt / alive.Ct : 0f;

    return new Snapshot(
      alive.T - alive.Ct,
      MathF.Log((alive.T + 1f) / (alive.Ct + 1f)),
      planted ? 1f : 0f,
      MathF.Log((averageT + EconomyBase) / (averageCt + EconomyBase)));
  }

  private static bool Terminal(Alive alive, bool planted, out float winT)
  {
    if (alive.Ct == 0 && (alive.T > 0 || planted))
    {
      winT = 1f;
      return true;
    }

    if (alive.T == 0 && !planted)
    {
      winT = 0f;
      return true;
    }

    winT = 0.5f;
    return false;
  }

  private double MapBias() =>
    currentMap.Length > 0 && model.Maps.TryGetValue(currentMap, out double bias) ? bias : 0.0;

  private double Logit(Snapshot s)
  {
    var w = model.Weights;
    return w[0] + MapBias() + w[1] * s.Diff + w[2] * s.Ratio + w[3] * s.Planted + w[4] * s.Economy;
  }

  private static double Sigmoid(double x) => 1.0 / (1.0 + Math.Exp(-x));

  private float WinT(Alive alive, bool planted) =>
    Terminal(alive, planted, out float winT) ? winT : (float)Sigmoid(Logit(Features(alive, planted)));

  private void Record(Alive alive, bool planted)
  {
    if (snapshots.Count < MaxSnapshots && !Terminal(alive, planted, out _))
      snapshots.Add(Features(alive, planted));
  }

  private void Learn(float outcome)
  {
    if (!Config.RatingLearn || snapshots.Count == 0)
      return;

    var w = model.Weights;
    var prior = WinModel.Prior;
    double bias = MapBias();

    foreach (var s in snapshots)
    {
      double error = Sigmoid(w[0] + bias + w[1] * s.Diff + w[2] * s.Ratio + w[3] * s.Planted + w[4] * s.Economy) - outcome;

      w[0] -= LearnRate * (error + LearnPull * (w[0] - prior[0]));
      w[1] -= LearnRate * (error * s.Diff + LearnPull * (w[1] - prior[1]));
      w[2] -= LearnRate * (error * s.Ratio + LearnPull * (w[2] - prior[2]));
      w[3] -= LearnRate * (error * s.Planted + LearnPull * (w[3] - prior[3]));
      w[4] -= LearnRate * (error * s.Economy + LearnPull * (w[4] - prior[4]));
      bias -= LearnRate * (error + LearnPull * bias);
    }

    if (currentMap.Length > 0)
      model.Maps[currentMap] = bias;

    model.Samples += snapshots.Count;
    model.Dirty = true;
  }

  private bool Tracked(int slot) => slot >= 0 && slot < Slots && slotOwner[slot] != 0;

  private void Credit(int slot, float amount)
  {
    if (Tracked(slot))
      roundScore[slot] += amount;
  }

  private PlayerStats? SlotStats(int slot)
  {
    if (!Tracked(slot))
      return null;

    var player = Utilities.GetPlayerFromSlot(slot);
    return player != null && player.IsValid && player.EntityHandle.Raw == slotOwner[slot] ? GetStats(player) : null;
  }

  private static string DamageType(string weapon)
  {
    if (weapon.Length == 0)
      return "bullet";

    if (weapon.StartsWith("hegrenade", StringComparison.Ordinal))
      return "grenade";

    if (weapon.StartsWith("inferno", StringComparison.Ordinal) || weapon.StartsWith("molotov", StringComparison.Ordinal)
        || weapon.StartsWith("incgrenade", StringComparison.Ordinal))
      return "fire";

    if (weapon.StartsWith("knife", StringComparison.Ordinal) || weapon.StartsWith("bayonet", StringComparison.Ordinal))
      return "knife";

    if (weapon.StartsWith("taser", StringComparison.Ordinal))
      return "taser";

    return "bullet";
  }

  private void ImpactHurt(EventPlayerHurt @event)
  {
    var victim = @event.Userid;
    if (victim == null || !victim.IsValid)
      return;

    int target = victim.Slot;
    if (!Tracked(target))
      return;

    int health = Math.Max(0, @event.Health);
    int before = slotHealth[target] >= 0
      ? slotHealth[target]
      : Math.Clamp(health + @event.DmgHealth, health, Math.Max(100, health));

    slotHealth[target] = health;

    int damage = before - health;
    var attacker = @event.Attacker;

    if (damage <= 0 || attacker == null || !attacker.IsValid)
      return;

    int source = attacker.Slot;
    if (source == target || source < 0 || source >= Slots || attacker.TeamNum == victim.TeamNum)
      return;

    if (dealt[target, source] == 0)
      firstHealth[target, source] = before;

    dealt[target, source] += damage;

    var entry = GetStats(attacker);
    if (entry != null)
    {
      PlayerStats.Add(entry.DamageTypes, DamageType(@event.Weapon ?? ""), damage);
      entry.Dirty = true;
    }
  }

  private void ImpactKill(EventPlayerDeath @event)
  {
    var victim = @event.Userid;
    if (victim == null || !victim.IsValid)
      return;

    int target = victim.Slot;
    int victimTeam = victim.TeamNum;

    if (target < 0 || target >= Slots || (victimTeam != T && victimTeam != Ct))
      return;

    var after = Scan(target);
    var before = after;
    float victimEquipment = slotEquipment[target];

    if (victimTeam == T)
    {
      before.T++;
      before.EquipT += victimEquipment;
    }
    else
    {
      before.Ct++;
      before.EquipCt += victimEquipment;
    }

    float swing = Math.Abs(WinT(after, bombPlanted) - WinT(before, bombPlanted));
    float now = Server.CurrentTime;

    lastWinT = WinT(after, bombPlanted);
    Record(after, bombPlanted);

    var victimStats = GetStats(victim);
    if (victimStats != null)
    {
      victimStats.Deaths++;

      if (!firstKillTaken)
        victimStats.FirstDeaths++;

      victimStats.Dirty = true;
      BucketLife(target, victimStats);
    }

    lifeKills[target] = 0;
    slotHealth[target] = 0;

    var attacker = @event.Attacker;
    int killer = attacker != null && attacker.IsValid ? attacker.Slot : -1;
    bool enemy = killer >= 0 && killer < Slots && killer != target && attacker!.TeamNum != victimTeam
      && (attacker.TeamNum == T || attacker.TeamNum == Ct);

    float economy = 1f;
    if (enemy && Config.RatingEconomyWeight > 0f)
      economy = Math.Clamp(MathF.Pow((victimEquipment + EconomyBase) / (slotEquipment[killer] + EconomyBase), Config.RatingEconomyWeight), 0.5f, 2f);

    float penalty = swing * economy;
    Credit(target, -penalty);
    deaths.Add(new Death { Slot = target, Killer = enemy ? killer : -1, Time = now, Penalty = penalty });

    if (!enemy)
    {
      if (killer >= 0 && killer != target && attacker!.TeamNum == victimTeam)
        Credit(killer, -swing);

      firstKillTaken = true;
      TrackClutch(after);
      return;
    }

    RefundTrades(target, attacker!.TeamNum, now);

    float killerPart = 1f - Config.RatingDamageShare - Config.RatingFlashShare;
    int total = 0;

    for (int i = 0; i < Slots; i++)
      total += dealt[target, i];

    if (total > 0)
    {
      for (int i = 0; i < Slots; i++)
      {
        int share = dealt[target, i];
        if (share == 0)
          continue;

        float part = Config.RatingDamageShare * share / total;

        if (i == killer)
          killerPart += part;
        else
          Credit(i, swing * part);
      }
    }
    else
      killerPart += Config.RatingDamageShare;

    var assister = @event.Assister;
    bool flashed = @event.Assistedflash && assister != null && assister.IsValid
      && assister.Slot != killer && assister.TeamNum != victimTeam;

    if (flashed)
    {
      Credit(assister!.Slot, swing * Config.RatingFlashShare);

      var flasher = GetStats(assister);
      if (flasher != null)
      {
        flasher.FlashAssists++;
        flasher.Dirty = true;
      }
    }
    else
    {
      killerPart += Config.RatingFlashShare;

      if (assister != null && assister.IsValid && assister.Slot != killer && assister.TeamNum != victimTeam)
      {
        var helper = GetStats(assister);
        if (helper != null)
        {
          helper.Assists++;
          helper.Dirty = true;
        }
      }
    }

    int killerHealth = slotHealth[killer] >= 0 ? slotHealth[killer] : 100;
    int victimHealth = dealt[target, killer] > 0 ? firstHealth[target, killer] : 100;
    float health = Math.Clamp(1f + Config.RatingHealthWeight * (victimHealth - killerHealth) / 100f, 0.6f, 1.5f);

    string weapon = DamageType(@event.Weapon ?? "");
    float style = 0f;

    if (@event.Headshot) style += 0.05f;
    if (@event.Penetrated > 0) style += 0.10f;
    if (@event.Noscope) style += 0.15f;
    if (@event.Thrusmoke) style += 0.10f;
    if (@event.Attackerblind) style += 0.15f;
    if (@event.Attackerinair) style += 0.10f;

    style = Math.Min(1f + style * Config.RatingStyleWeight, 1.6f);

    Credit(killer, swing * killerPart * economy * health * style);

    if (++lifeKills[killer] >= 2)
      Credit(killer, Config.RatingMultiKillBonus);

    var killerStats = GetStats(attacker);
    if (killerStats != null)
    {
      killerStats.Kills++;

      if (!firstKillTaken)
        killerStats.FirstKills++;

      PlayerStats.Add(killerStats.KillZones, @event.Headshot ? "head" : HitGroup(@event.Hitgroup));

      if (weapon != "bullet") PlayerStats.Add(killerStats.KillTypes, weapon);
      if (@event.Headshot) PlayerStats.Add(killerStats.KillTypes, "headshot");
      if (@event.Penetrated > 0) PlayerStats.Add(killerStats.KillTypes, "wallbang");
      if (@event.Noscope) PlayerStats.Add(killerStats.KillTypes, "noscope");
      if (@event.Thrusmoke) PlayerStats.Add(killerStats.KillTypes, "smoke");
      if (@event.Attackerblind) PlayerStats.Add(killerStats.KillTypes, "blind");
      if (@event.Attackerinair) PlayerStats.Add(killerStats.KillTypes, "air");

      killerStats.Dirty = true;
    }

    firstKillTaken = true;
    TrackClutch(after);
  }

  private void RefundTrades(int victim, int traderTeam, float now)
  {
    if (Config.RatingTradeRefund <= 0f)
      return;

    for (int i = 0; i < deaths.Count; i++)
    {
      var death = deaths[i];

      if (death.Refunded || death.Killer != victim || now - death.Time > Config.RatingTradeWindow
          || slotTeam[death.Slot] != traderTeam)
        continue;

      death.Refunded = true;
      deaths[i] = death;
      Credit(death.Slot, death.Penalty * Config.RatingTradeRefund);

      var traded = SlotStats(death.Slot);
      if (traded != null)
      {
        traded.Traded++;
        traded.Dirty = true;
      }
    }
  }

  private void TrackClutch(Alive alive)
  {
    if (clutchT < 0 && alive.T == 1 && alive.Ct >= 2)
    {
      clutchT = alive.LastT;
      clutchTEnemies = Math.Min(alive.Ct, 5);
    }

    if (clutchCt < 0 && alive.Ct == 1 && alive.T >= 2)
    {
      clutchCt = alive.LastCt;
      clutchCtEnemies = Math.Min(alive.T, 5);
    }
  }

  private HookResult OnBombPlanted(EventBombPlanted @event, GameEventInfo info)
  {
    if (!impactLive)
      return HookResult.Continue;

    var alive = Scan(-1);
    float gain = WinT(alive, true) - WinT(alive, false);
    var planter = @event.Userid;

    bombPlanted = true;
    planterSlot = planter != null && planter.IsValid ? planter.Slot : -1;

    if (gain > 0f)
      Credit(planterSlot, gain);

    lastWinT = WinT(alive, true);
    Record(alive, true);

    return HookResult.Continue;
  }

  private HookResult OnBombDefused(EventBombDefused @event, GameEventInfo info)
  {
    if (impactLive)
    {
      var defuser = @event.Userid;
      defuserSlot = defuser != null && defuser.IsValid ? defuser.Slot : -1;
    }

    return HookResult.Continue;
  }

  private void ImpactEnd(int winner)
  {
    if (!impactLive)
      return;

    impactLive = false;

    if (winner == T || winner == Ct)
      Settle(winner);

    long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    for (int slot = 0; slot < Slots; slot++)
    {
      var entry = SlotStats(slot);
      if (entry == null)
        continue;

      var player = Utilities.GetPlayerFromSlot(slot);
      if (player == null || (player.TeamNum != T && player.TeamNum != Ct))
        continue;

      BucketLife(slot, entry);
      Observe(entry, Math.Clamp(roundScore[slot], ScoreFloor, ScoreCeiling), now);
    }

    Array.Clear(slotOwner);
  }

  private void Settle(int winner)
  {
    float outcome = winner == T ? 1f : 0f;
    float residual = Math.Abs(outcome - lastWinT);
    var alive = Scan(-1);

    if (winner == Ct && Tracked(defuserSlot))
      Credit(defuserSlot, residual);
    else
    {
      float share = residual * Config.RatingRoundEndShare;
      int winners = winner == T ? alive.T : alive.Ct;
      int losers = winner == T ? alive.Ct : alive.T;

      if (winners == 0 && winner == T)
        Credit(planterSlot, share);

      for (int i = 0; i < aliveCount; i++)
      {
        int slot = aliveSlots[i];
        bool won = slotTeam[slot] == winner;

        if (won && winners > 0)
          Credit(slot, share / winners);
        else if (!won && losers > 0)
          Credit(slot, -share / losers);
      }
    }

    int clutcher = winner == T ? clutchT : clutchCt;
    int enemies = winner == T ? clutchTEnemies : clutchCtEnemies;

    if (Tracked(clutcher) && slotTeam[clutcher] == winner)
    {
      Credit(clutcher, Config.RatingClutchBonus * (enemies - 1));

      var entry = SlotStats(clutcher);
      if (entry != null)
      {
        PlayerStats.Add(entry.Clutches, enemies.ToString());
        entry.Dirty = true;
      }
    }

    Learn(outcome);
  }

  private void BucketLife(int slot, PlayerStats entry)
  {
    int kills = lifeKills[slot];
    lifeKills[slot] = 0;

    if (kills < 2)
      return;

    PlayerStats.Add(entry.MultiKills, Math.Min(kills, 5).ToString());
    entry.Dirty = true;
  }
}
