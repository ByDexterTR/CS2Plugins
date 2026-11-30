using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace ByDexter.Shared;

public static class HudGuard
{
  private const int BlockTicks = 16;
  private const int MaxSlots = 64;
  private const int BoardLength = MaxSlots * 2 + 1;
  private const string BoardKey = "ByDexter.HudBoard";

  private static readonly int[] Board = Obtain();

  private static int[] Obtain()
  {
    if (AppDomain.CurrentDomain.GetData(BoardKey) is int[] board)
      return board;

    board = new int[BoardLength];
    AppDomain.CurrentDomain.SetData(BoardKey, board);
    return board;
  }

  public static bool Blocked(int slot)
  {
    if ((uint)slot >= MaxSlots)
      return false;

    int left = Board[slot] - Server.TickCount;
    return left > 0 && left <= BlockTicks;
  }

  public static bool Blocked(CCSPlayerController? player) =>
    player != null && player.IsValid && Blocked(player.Slot);
}
