using System.Text.Json;
using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Entities;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;
using static CounterStrikeSharp.API.Core.Listeners;
using ByDexter.Shared;

namespace WardenMarker;

public class MarkerRingConfig
{
  [JsonPropertyName("colors")]
  public List<string> Colors { get; set; } = new()
  {
    "#00AFFF", "#FF3232", "#00FF00", "#FFFB00", "#FFFFFF", "#FF004B"
  };

  [JsonPropertyName("sizes")]
  public List<float> Sizes { get; set; } = new() { 100f, 150f, 200f, 250f, 300f };

  [JsonPropertyName("widths")]
  public List<float> Widths { get; set; } = new() { 2f, 4f, 6f, 8f, 10f };

  [JsonPropertyName("default_color")]
  public string DefaultColor { get; set; } = "#00AFFF";

  [JsonPropertyName("default_size")]
  public float DefaultSize { get; set; } = 150f;

  [JsonPropertyName("default_width")]
  public float DefaultWidth { get; set; } = 4f;
}

public class MarkerDiscConfig
{
  [JsonPropertyName("enabled")]
  public bool Enabled { get; set; } = true;

  [JsonPropertyName("glow")]
  public bool Glow { get; set; } = true;

  [JsonPropertyName("glow_range")]
  public int GlowRange { get; set; } = 4096;

  [JsonPropertyName("alphas")]
  public List<int> Alphas { get; set; } = new() { 64, 128, 178, 255 };

  [JsonPropertyName("default_alpha")]
  public int DefaultAlpha { get; set; } = 178;
}

public class WardenMarkerConfig : BasePluginConfig
{
  [JsonPropertyName("marker_cmd")]
  public string Commands { get; set; } = "css_marker,css_isaret";

  [JsonPropertyName("marker_flag")]
  public string Flag { get; set; } = "@jailbreak/warden";

  [JsonPropertyName("marker_default_key")]
  public string DefaultKey { get; set; } = "use";

  [JsonPropertyName("marker_cooldown")]
  public float Cooldown { get; set; } = 0.3f;

  [JsonPropertyName("marker_max_distance")]
  public float MaxDistance { get; set; } = 8192f;

  [JsonPropertyName("marker_clear_on_roundend")]
  public bool ClearOnRoundEnd { get; set; } = true;

  [JsonPropertyName("marker_clear_on_death")]
  public bool ClearOnDeath { get; set; } = false;

  [JsonPropertyName("marker_ring")]
  public MarkerRingConfig Ring { get; set; } = new();

  [JsonPropertyName("marker_disc")]
  public MarkerDiscConfig Disc { get; set; } = new();
}

public class MarkerRingSettings
{
  [JsonPropertyName("color")]
  public string Color { get; set; } = "";

  [JsonPropertyName("size")]
  public float Size { get; set; }

  [JsonPropertyName("width")]
  public float Width { get; set; }
}

public class MarkerDiscSettings
{
  [JsonPropertyName("enabled")]
  public bool Enabled { get; set; } = true;

  [JsonPropertyName("glow")]
  public bool Glow { get; set; } = true;

  [JsonPropertyName("alpha")]
  public int Alpha { get; set; }
}

public class MarkerSettings
{
  [JsonPropertyName("key")]
  public string Key { get; set; } = "use";

  [JsonPropertyName("ring")]
  public MarkerRingSettings Ring { get; set; } = new();

  [JsonPropertyName("disc")]
  public MarkerDiscSettings Disc { get; set; } = new();
}

public partial class WardenMarker : BasePlugin, IPluginConfig<WardenMarkerConfig>
{
  public override string ModuleName => "WardenMarker";
  public override string ModuleVersion => "1.0.2";
  public override string ModuleAuthor => "ByDexter";
  public override string ModuleDescription => "https://github.com/ByDexterTR/CS2Plugins";

  private string ChatPrefix => Localizer["chat_prefix"];

  public WardenMarkerConfig Config { get; set; } = new();

  private const int MaxSlots = 64;

  private readonly Marker?[] _markers = new Marker?[MaxSlots];
  private readonly MarkerSettings?[] _slots = new MarkerSettings?[MaxSlots];
  private readonly ulong[] _oldButtons = new ulong[MaxSlots];
  private readonly float[] _nextPlace = new float[MaxSlots];

  private readonly Dictionary<ulong, MarkerSettings> _saved = new();
  private readonly object _saveLock = new();
  private int _saveVersion;
  private int _writtenVersion;
  private string[] _flags = Array.Empty<string>();
  private string SavePath => Path.Combine(ModuleDirectory, "WardenMarker.json");

  private WasdMenuManager _menus = null!;

  public void OnConfigParsed(WardenMarkerConfig config)
  {
    if (config.MaxDistance < 256f)
      config.MaxDistance = 256f;
    if (config.Cooldown < 0f)
      config.Cooldown = 0f;

    if (config.Ring.Colors.Count == 0)
      config.Ring.Colors.Add("#FFFFFF");
    if (config.Ring.Sizes.Count == 0)
      config.Ring.Sizes.Add(150f);
    if (config.Ring.Widths.Count == 0)
      config.Ring.Widths.Add(4f);
    if (config.Disc.Alphas.Count == 0)
      config.Disc.Alphas.Add(178);

    if (!config.Ring.Colors.Contains(config.Ring.DefaultColor))
      config.Ring.DefaultColor = config.Ring.Colors[0];
    if (!config.Ring.Sizes.Contains(config.Ring.DefaultSize))
      config.Ring.DefaultSize = config.Ring.Sizes[0];
    if (!config.Ring.Widths.Contains(config.Ring.DefaultWidth))
      config.Ring.DefaultWidth = config.Ring.Widths[0];
    if (!config.Disc.Alphas.Contains(config.Disc.DefaultAlpha))
      config.Disc.DefaultAlpha = config.Disc.Alphas[0];

    _flags = Util.Split(config.Flag);
    Config = config;
  }

  public override void Load(bool hotReload)
  {
    LoadSaved();

    _menus = new WasdMenuManager(this,
      () => Localizer["menu.scroll"],
      () => Localizer["menu.select"],
      () => Localizer["menu.exit"]);

    foreach (var name in Util.Split(Config.Commands))
      AddCommand(name, "Marker menusunu acar", OnMarkerCommand);

    RegisterListener<OnServerPrecacheResources>(m => m.AddResource(MarkerRing.DiscModel));
    RegisterListener<OnTick>(OnTick);
    RegisterListener<OnMapEnd>(ClearAll);
    RegisterListener<OnClientPutInServer>(OnClientPutInServer);
    RegisterListener<OnClientAuthorized>(OnClientAuthorized);
    RegisterListener<OnClientDisconnectPost>(OnClientDisconnectPost);

    AddCommandListener("player_ping", OnPingCommand);

    RegisterEventHandler<EventPlayerDeath>(OnPlayerDeath);
    RegisterEventHandler<EventPlayerTeam>(OnPlayerTeam);
    RegisterEventHandler<EventRoundEnd>(OnRoundEnd);
    RegisterEventHandler<EventRoundStart>(OnRoundStart);

    if (hotReload)
    {
      foreach (var player in Utilities.GetPlayers())
      {
        if (player.IsValid && !player.IsBot && player.Slot < MaxSlots)
          _slots[player.Slot] = Resolve(player);
      }
    }
  }

  public override void Unload(bool hotReload)
  {
    _menus.Clear();
    ClearAll();
  }

  private void OnClientPutInServer(int slot)
  {
    _eligibleDirty = true;
    if (slot < 0 || slot >= MaxSlots)
      return;

    _oldButtons[slot] = 0;
    _nextPlace[slot] = 0f;
    _slots[slot] = Resolve(Utilities.GetPlayerFromSlot(slot));
  }

  private void OnClientAuthorized(int slot, SteamID steamId)
  {
    _eligibleDirty = true;
    if (slot < 0 || slot >= MaxSlots)
      return;

    var player = Utilities.GetPlayerFromSlot(slot);
    if (player != null && player.IsValid && !player.IsBot)
      _slots[slot] = Resolve(player);
  }

  private void OnClientDisconnectPost(int slot)
  {
    _eligibleDirty = true;
    if (slot < 0 || slot >= MaxSlots)
      return;

    _slots[slot] = null;
    _oldButtons[slot] = 0;
    Clear(slot);
  }

  private HookResult OnPlayerDeath(EventPlayerDeath ev, GameEventInfo info)
  {
    if (Config.ClearOnDeath && ev.Userid != null && ev.Userid.IsValid)
      Clear(ev.Userid.Slot);

    return HookResult.Continue;
  }

  private HookResult OnPlayerTeam(EventPlayerTeam ev, GameEventInfo info)
  {
    _eligibleDirty = true;
    if (ev.Userid != null && ev.Userid.IsValid && ev.Team != (int)CsTeam.CounterTerrorist)
      Clear(ev.Userid.Slot);

    return HookResult.Continue;
  }

  private HookResult OnRoundEnd(EventRoundEnd ev, GameEventInfo info)
  {
    if (Config.ClearOnRoundEnd)
      ClearAll();

    return HookResult.Continue;
  }

  private HookResult OnRoundStart(EventRoundStart ev, GameEventInfo info)
  {
    for (int slot = 0; slot < MaxSlots; slot++)
    {
      if (_markers[slot] is not { } marker || MarkerRing.IsAlive(marker))
        continue;

      var player = Utilities.GetPlayerFromSlot(slot);
      if (Config.ClearOnRoundEnd || player == null || !player.IsValid || player.TeamNum != (byte)CsTeam.CounterTerrorist)
      {
        Clear(slot);
        continue;
      }

      MarkerRing.Destroy(marker);
      _markers[slot] = MarkerRing.Create(marker.Center, Get(player), Config);
    }

    return HookResult.Continue;
  }

  private HookResult OnPingCommand(CCSPlayerController? player, CommandInfo info)
  {
    if (player == null || !player.IsValid || player.Slot >= MaxSlots)
      return HookResult.Continue;

    if (Get(player).Key != "ping" || !CanUse(player))
      return HookResult.Continue;

    if (Server.CurrentTime >= _nextPlace[player.Slot])
      PlaceFromEyes(player);

    return HookResult.Handled;
  }

  private const int EligibleTicks = 32;

  private readonly List<CCSPlayerController> _eligible = new(16);
  private int _eligibleAt;
  private bool _eligibleDirty = true;

  private void RebuildEligible(int tick)
  {
    _eligible.Clear();
    _eligibleDirty = false;
    _eligibleAt = tick;

    foreach (var player in Util.Players())
    {
      if (!player.IsValid)
        continue;

      int slot = player.Slot;
      if ((uint)slot >= MaxSlots)
        continue;

      if (player.TeamNum != (byte)CsTeam.CounterTerrorist || player.IsBot)
      {
        _oldButtons[slot] = 0;
        continue;
      }

      var key = Get(player).Key;
      if ((key != "use" && key != "inspect") || !HasAccess(player))
      {
        _oldButtons[slot] = 0;
        continue;
      }

      _eligible.Add(player);
    }
  }

  private void OnTick()
  {
    int tick = Server.TickCount;
    if (_eligibleDirty || (uint)(tick - _eligibleAt) >= EligibleTicks)
      RebuildEligible(tick);

    for (int i = 0; i < _eligible.Count; i++)
    {
      var player = _eligible[i];
      if (!player.IsValid)
      {
        _eligibleDirty = true;
        continue;
      }

      int slot = player.Slot;
      var wanted = Get(player).Key == "inspect" ? PlayerButtons.Inspect : PlayerButtons.Use;

      if (!Util.TryGetButtons(player, out var buttons))
      {
        _oldButtons[slot] = 0;
        continue;
      }

      var old = (PlayerButtons)_oldButtons[slot];
      _oldButtons[slot] = (ulong)buttons;

      if ((buttons & wanted) == 0 || (old & wanted) != 0 || _menus.IsOpen(player))
        continue;

      if (CanPlace(player))
        PlaceFromEyes(player);
    }
  }

  private bool CanPlace(CCSPlayerController player) =>
    Server.CurrentTime >= _nextPlace[player.Slot] && CanUse(player);

  private bool CanUse(CCSPlayerController player) =>
    player.TeamNum == (byte)CsTeam.CounterTerrorist && Util.IsAlive(player) && HasAccess(player);

  private bool HasAccess(CCSPlayerController player)
  {
    if (_flags.Length == 0)
      return true;

    foreach (var flag in _flags)
    {
      if (AdminManager.PlayerHasPermissions(player, flag))
        return true;
    }

    return false;
  }

  private void PlaceFromEyes(CCSPlayerController player)
  {
    var pawn = player.PlayerPawn.Value as CCSPlayerPawn;
    if (pawn == null || !pawn.IsValid || pawn.AbsOrigin == null)
      return;

    var hit = NativeTrace.TraceFromEyes(pawn);
    if (hit == null || hit.Value.Length() == 0)
    {
      player.PrintToChat(NativeTrace.LastError != null
        ? $" {CC.Orchid}{ChatPrefix}{CC.Default} {Localizer["marker.trace_unavailable", NativeTrace.LastError]}"
        : $" {CC.Orchid}{ChatPrefix}{CC.Default} {Localizer["marker.no_hit"]}");
      return;
    }

    var eye = new System.Numerics.Vector3(pawn.AbsOrigin.X, pawn.AbsOrigin.Y, pawn.AbsOrigin.Z + pawn.ViewOffset.Z);
    if (System.Numerics.Vector3.Distance(eye, hit.Value) > Config.MaxDistance)
    {
      player.PrintToChat($" {CC.Orchid}{ChatPrefix}{CC.Default} {Localizer["marker.no_hit"]}");
      return;
    }

    Place(player, hit.Value);
  }

  private void Place(CCSPlayerController player, System.Numerics.Vector3 center)
  {
    int slot = player.Slot;
    _nextPlace[slot] = Server.CurrentTime + Config.Cooldown;

    if (_markers[slot] is { } existing)
    {
      if (MarkerRing.Move(existing, center))
        return;

      MarkerRing.Destroy(existing);
    }

    _markers[slot] = MarkerRing.Create(center, Get(player), Config);
  }

  private void Clear(int slot)
  {
    if (slot < 0 || slot >= MaxSlots)
      return;

    if (_markers[slot] is { } marker)
      MarkerRing.Destroy(marker);

    _markers[slot] = null;
  }

  private void ClearAll()
  {
    for (int slot = 0; slot < MaxSlots; slot++)
      Clear(slot);
  }

  private MarkerSettings Get(CCSPlayerController player)
  {
    int slot = player.Slot;
    if (slot >= 0 && slot < MaxSlots && _slots[slot] is { } cached)
      return cached;

    var settings = Resolve(player);
    if (slot >= 0 && slot < MaxSlots)
      _slots[slot] = settings;

    return settings;
  }

  private MarkerSettings Resolve(CCSPlayerController? player)
  {
    var settings = new MarkerSettings
    {
      Key = NormalizeKey(Config.DefaultKey),
      Ring = new MarkerRingSettings
      {
        Color = Config.Ring.DefaultColor,
        Size = Config.Ring.DefaultSize,
        Width = Config.Ring.DefaultWidth
      },
      Disc = new MarkerDiscSettings
      {
        Enabled = Config.Disc.Enabled,
        Glow = Config.Disc.Glow,
        Alpha = Config.Disc.DefaultAlpha
      }
    };

    ulong steamId = SteamId(player);
    if (steamId == 0)
      return settings;

    lock (_saveLock)
    {
      if (!_saved.TryGetValue(steamId, out var stored))
        return settings;

      settings.Key = NormalizeKey(stored.Key);
      settings.Ring.Color = Config.Ring.Colors.Contains(stored.Ring.Color) ? stored.Ring.Color : Config.Ring.DefaultColor;
      settings.Ring.Size = Config.Ring.Sizes.Contains(stored.Ring.Size) ? stored.Ring.Size : Config.Ring.DefaultSize;
      settings.Ring.Width = Config.Ring.Widths.Contains(stored.Ring.Width) ? stored.Ring.Width : Config.Ring.DefaultWidth;
      settings.Disc.Enabled = stored.Disc.Enabled;
      settings.Disc.Glow = stored.Disc.Glow;
      settings.Disc.Alpha = Config.Disc.Alphas.Contains(stored.Disc.Alpha) ? stored.Disc.Alpha : Config.Disc.DefaultAlpha;
    }

    return settings;
  }

  private static string NormalizeKey(string key) => key.ToLowerInvariant() switch
  {
    "inspect" or "f" => "inspect",
    "ping" or "mouse3" => "ping",
    "off" or "kapali" => "off",
    _ => "use"
  };

  private static ulong SteamId(CCSPlayerController? player)
  {
    if (player == null || !player.IsValid || player.IsBot)
      return 0UL;

    ulong id = player.AuthorizedSteamID?.SteamId64 ?? 0UL;
    return id > 76561197960265728UL && (id & 0xFFFFFFFFUL) != 0xFFFFFFFFUL ? id : 0UL;
  }

  private void Remember(CCSPlayerController player)
  {
    _eligibleDirty = true;
    ulong steamId = SteamId(player);
    if (steamId == 0)
      return;

    var settings = Get(player);

    lock (_saveLock)
    {
      _saved[steamId] = new MarkerSettings
      {
        Key = settings.Key,
        Ring = new MarkerRingSettings { Color = settings.Ring.Color, Size = settings.Ring.Size, Width = settings.Ring.Width },
        Disc = new MarkerDiscSettings { Enabled = settings.Disc.Enabled, Glow = settings.Disc.Glow, Alpha = settings.Disc.Alpha }
      };
    }

    SaveAsync();
  }

  private void LoadSaved()
  {
    try
    {
      if (!File.Exists(SavePath))
        return;

      var stored = JsonSerializer.Deserialize<Dictionary<string, MarkerSettings>>(File.ReadAllText(SavePath));
      if (stored == null)
        return;

      foreach (var (key, value) in stored)
      {
        if (ulong.TryParse(key, out var steamId) && value != null)
          _saved[steamId] = value;
      }
    }
    catch
    {
    }
  }

  private void SaveAsync()
  {
    Dictionary<string, MarkerSettings> snapshot;
    int version;
    lock (_saveLock)
    {
      snapshot = _saved.ToDictionary(entry => entry.Key.ToString(), entry => entry.Value);
      version = ++_saveVersion;
    }

    var path = SavePath;
    Task.Run(() =>
    {
      try
      {
        var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
        lock (_saveLock)
        {
          if (version < _writtenVersion)
            return;

          File.WriteAllText(path, json);
          _writtenVersion = version;
        }
      }
      catch
      {
      }
    });
  }
}
