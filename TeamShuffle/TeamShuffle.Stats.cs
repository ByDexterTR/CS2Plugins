using System.Text.Json;
using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;

namespace TeamShuffle;

public class PlayerStats
{
  public const int CurrentVersion = 2;

  [JsonPropertyName("version")]
  public int Version { get; set; } = 1;

  [JsonPropertyName("updated")]
  public long Updated { get; set; }

  [JsonPropertyName("played")]
  public long PlayedAt { get; set; }

  [JsonPropertyName("rounds")]
  public int Rounds { get; set; }

  [JsonPropertyName("mu")]
  public double Mu { get; set; }

  [JsonPropertyName("sigma")]
  public double Sigma { get; set; }

  [JsonPropertyName("kills")]
  public int Kills { get; set; }

  [JsonPropertyName("deaths")]
  public int Deaths { get; set; }

  [JsonPropertyName("assists")]
  public int Assists { get; set; }

  [JsonPropertyName("flash_assists")]
  public int FlashAssists { get; set; }

  [JsonPropertyName("mvp")]
  public int Mvp { get; set; }

  [JsonPropertyName("first_kills")]
  public int FirstKills { get; set; }

  [JsonPropertyName("first_deaths")]
  public int FirstDeaths { get; set; }

  [JsonPropertyName("traded")]
  public int Traded { get; set; }

  [JsonPropertyName("damage_types")]
  public Dictionary<string, int> DamageTypes { get; set; } = [];

  [JsonPropertyName("kill_zones")]
  public Dictionary<string, int> KillZones { get; set; } = [];

  [JsonPropertyName("kill_types")]
  public Dictionary<string, int> KillTypes { get; set; } = [];

  [JsonPropertyName("multi_kills")]
  public Dictionary<string, int> MultiKills { get; set; } = [];

  [JsonPropertyName("clutches")]
  public Dictionary<string, int> Clutches { get; set; } = [];

  [JsonIgnore]
  public bool Dirty;

  public bool Empty() => Rounds == 0 && Kills == 0 && Deaths == 0;

  public static int Bucket(Dictionary<string, int> source, string key) =>
    source.TryGetValue(key, out int value) ? value : 0;

  public static void Add(Dictionary<string, int> source, string key, int amount = 1) =>
    source[key] = Bucket(source, key) + amount;

  public static void Merge(Dictionary<string, int> target, Dictionary<string, int> source)
  {
    foreach (var (key, value) in source)
      Add(target, key, value);
  }
}

public partial class TeamShuffle
{
  private const float AutosaveInterval = 300f;

  private const double RatingScale = 0.1;

  private const int SeedRounds = 60;

  private const double SeedSwing = 0.1;

  private static readonly JsonSerializerOptions StatsJson = new() { WriteIndented = true };

  private static readonly object WriteLock = new();

  private readonly HashSet<ulong> loadedStats = [];
  private readonly Dictionary<ulong, int> pendingLoads = new();
  private int loadSequence;

  private string StatsDirectory => Path.Combine(ModuleDirectory, "players");

  private string StatsFile(ulong steamId) => Path.Combine(StatsDirectory, $"{steamId}.json");

  private static string HitGroup(int hitGroup) => hitGroup switch
  {
    1 => "head",
    2 => "chest",
    3 => "stomach",
    4 or 5 => "arm",
    6 or 7 => "leg",
    _ => "other"
  };

  private double PriorVariance => model.Noise / Config.RatingPriorRounds;

  private PlayerStats NewStats() => new()
  {
    Version = PlayerStats.CurrentVersion,
    Mu = model.Mean,
    Sigma = Math.Sqrt(PriorVariance)
  };

  private void Seed(PlayerStats entry)
  {
    double precision = 1.0 / PriorVariance;
    double mean = model.Mean;

    if (entry.Rounds > 0)
    {
      double observed = Math.Min(entry.Rounds, SeedRounds) / model.Noise;
      double score = model.Mean + SeedSwing * (entry.Kills - entry.Deaths) / entry.Rounds;

      mean = (mean * precision + score * observed) / (precision + observed);
      precision += observed;
    }

    entry.Mu = mean;
    entry.Sigma = Math.Sqrt(1.0 / precision);
    entry.PlayedAt = entry.PlayedAt > 0 ? entry.PlayedAt : entry.Updated;
    entry.Version = PlayerStats.CurrentVersion;
    entry.Dirty = true;
  }

  private void Observe(PlayerStats entry, double score, long now)
  {
    double prior = PriorVariance;
    double variance = entry.Sigma * entry.Sigma;

    if (entry.PlayedAt > 0 && now > entry.PlayedAt)
      variance += prior * (now - entry.PlayedAt) / 86400.0 / Config.RatingInactiveDays;

    double memory = Config.RatingMemoryRounds;
    variance = Math.Min(variance + model.Noise / (memory * memory), prior);

    double residual = score - entry.Mu;
    double gain = variance / (variance + model.Noise);

    entry.Mu += gain * residual;
    entry.Sigma = Math.Sqrt((1.0 - gain) * variance);
    entry.PlayedAt = now;
    entry.Rounds++;
    entry.Dirty = true;

    LearnPopulation(score, residual * residual - variance);
  }

  private float Rating(PlayerStats entry) =>
    (float)Math.Max(0.05, 1.0 + (entry.Mu - model.Mean) / RatingScale);

  private void LoadStats(CCSPlayerController player)
  {
    ulong steamId = Util.SteamId(player);
    if (steamId == 0UL || player.IsBot || player.IsHLTV)
      return;

    if (!loadedStats.Add(steamId))
      return;

    string path = StatsFile(steamId);
    int token = ++loadSequence;
    pendingLoads[steamId] = token;

    Task.Run(() =>
    {
      PlayerStats? loaded = null;

      try
      {
        if (File.Exists(path))
          loaded = JsonSerializer.Deserialize<PlayerStats>(File.ReadAllText(path));
      }
      catch (Exception ex)
      {
        Logger.LogError("TeamShuffle: {File} okunamadi: {Message}", path, ex.Message);
        return;
      }

      Server.NextFrame(() => FinishLoad(steamId, token, loaded));
    });
  }

  private void FinishLoad(ulong steamId, int token, PlayerStats? loaded)
  {
    if (!pendingLoads.TryGetValue(steamId, out int current) || current != token)
      return;

    pendingLoads.Remove(steamId);

    if (loaded == null)
      return;

    if (loaded.Version < PlayerStats.CurrentVersion || loaded.Sigma <= 0.0)
      Seed(loaded);

    MergeLoaded(steamId, loaded);
  }

  private void MergeLoaded(ulong steamId, PlayerStats loaded)
  {
    if (!stats.TryGetValue(steamId, out var live))
    {
      stats[steamId] = loaded;
      return;
    }

    double prior = 1.0 / PriorVariance;
    double stored = 1.0 / (loaded.Sigma * loaded.Sigma);
    double fresh = 1.0 / (live.Sigma * live.Sigma);
    double fused = stored + fresh - prior;

    if (live.Rounds > 0 && fused > 0.0)
    {
      loaded.Mu = (loaded.Mu * stored + live.Mu * fresh - model.Mean * prior) / fused;
      loaded.Sigma = Math.Sqrt(1.0 / fused);
    }

    loaded.Rounds += live.Rounds;
    loaded.Kills += live.Kills;
    loaded.Deaths += live.Deaths;
    loaded.Assists += live.Assists;
    loaded.FlashAssists += live.FlashAssists;
    loaded.Mvp += live.Mvp;
    loaded.FirstKills += live.FirstKills;
    loaded.FirstDeaths += live.FirstDeaths;
    loaded.Traded += live.Traded;
    loaded.PlayedAt = Math.Max(loaded.PlayedAt, live.PlayedAt);

    PlayerStats.Merge(loaded.DamageTypes, live.DamageTypes);
    PlayerStats.Merge(loaded.KillZones, live.KillZones);
    PlayerStats.Merge(loaded.KillTypes, live.KillTypes);
    PlayerStats.Merge(loaded.MultiKills, live.MultiKills);
    PlayerStats.Merge(loaded.Clutches, live.Clutches);

    loaded.Dirty = loaded.Dirty || live.Dirty;

    stats[steamId] = loaded;
  }

  private void SaveStats(ulong steamId, PlayerStats entry)
  {
    if (steamId == 0UL || !entry.Dirty || entry.Empty())
      return;

    entry.Updated = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    string path = StatsFile(steamId);
    string payload;

    try
    {
      payload = JsonSerializer.Serialize(entry, StatsJson);
    }
    catch (Exception ex)
    {
      Logger.LogError("TeamShuffle: {SteamId} yazilamadi: {Message}", steamId, ex.Message);
      return;
    }

    entry.Dirty = false;
    WriteFile(path, payload);
  }

  private void WriteFile(string path, string payload)
  {
    Task.Run(() =>
    {
      try
      {
        lock (WriteLock)
        {
          Directory.CreateDirectory(Path.GetDirectoryName(path)!);
          string temp = path + ".tmp";
          File.WriteAllText(temp, payload);
          File.Move(temp, path, true);
        }
      }
      catch (Exception ex)
      {
        Logger.LogError("TeamShuffle: {File} yazilamadi: {Message}", path, ex.Message);
      }
    });
  }

  private void SaveAll()
  {
    foreach (var (steamId, entry) in stats)
    {
      if (!pendingLoads.ContainsKey(steamId))
        SaveStats(steamId, entry);
    }

    SaveModel();
  }

  private List<(CCSPlayerController Player, float Rating)> Rated(List<CCSPlayerController> players)
  {
    var rated = new List<(CCSPlayerController Player, float Rating)>(players.Count);

    foreach (var player in players)
    {
      ulong key = Util.SteamId(player);
      float rating = key != 0UL && stats.TryGetValue(key, out var entry) ? Rating(entry) : 1f;
      rated.Add((player, rating));
    }

    return rated
      .OrderByDescending(e => e.Rating)
      .ThenBy(_ => Random.Shared.Next())
      .ToList();
  }
}
