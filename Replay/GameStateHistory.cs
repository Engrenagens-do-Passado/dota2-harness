using System.Text.Json;
using Heldota.EventLog;

namespace Dota2.Replay;

// Keep game-state transitions at the original tick, independently from one-second HUD samples.
// State 5 is still active on this fixture's winner tick. Only state 6 starts the postgame.
internal sealed class GameStateHistory(JsonElement timeline)
{
    internal record Marker(uint Tick, double Seconds, int State, string Name, int? Winner, int? GgTeam, bool? GgCalled);
    internal List<Marker> Markers { get; } = [];
    readonly GameTimeline clock = Clock(timeline);
    ulong? rules;
    bool changed;

    internal static GameTimeline Clock(JsonElement timeline) =>
        new(timeline.GetProperty("hornTick").GetUInt32(),
            timeline.GetProperty("pauses").EnumerateArray().Select(p =>
                (p.GetProperty("startTick").GetUInt32(),
                 p.GetProperty("endTick").ValueKind == JsonValueKind.Number
                    ? p.GetProperty("endTick").GetUInt32() : (uint?)null)).ToArray());

    // dota_shared_enums.pb.go, DOTA_GameState, in the Manta revision pinned by Heldota/cli/go.mod.
    internal static string Name(int code) => code switch
    {
        0 => "INIT",
        1 => "WAIT_FOR_PLAYERS_TO_LOAD",
        2 => "HERO_SELECTION",
        3 => "STRATEGY_TIME",
        4 => "PRE_GAME",
        5 => "GAME_IN_PROGRESS",
        6 => "POST_GAME",
        7 => "DISCONNECT",
        8 => "TEAM_SHOWCASE",
        9 => "CUSTOM_GAME_SETUP",
        10 => "WAIT_FOR_MAP_TO_LOAD",
        11 => "SCENARIO_SETUP",
        12 => "PLAYER_DRAFT",
        _ => "UNKNOWN"
    };

    internal void Observe(LogEvent e)
    {
        if (e.Op == LogOp.Create && e.Class == GameClock.GameRulesClass)
        {
            if (rules != null) throw new InvalidDataException("Multiple game rules entities");
            rules = e.Entity;
        }
        if (e.Entity == rules && e.Op == LogOp.Set && e.Prop is "m_pGameRules.m_nGameState"
            or "m_pGameRules.m_nGameWinner" or "m_pGameRules.m_nGGTeam" or "m_pGameRules.m_bGGCalled")
            changed = true;
    }

    internal void FinishTick(uint tick, GameState state)
    {
        if (!changed) return;
        changed = false;
        if (rules is not ulong id || !state.Entities.TryGetValue(id,out var entity)) return;
        int? Number(string key)
        {
            if (!entity.Props.TryGetValue("m_pGameRules."+key,out var p)) return null;
            return p.Kind switch
            {
                LogValueKind.Int => checked((int)p.Integer),
                LogValueKind.Uint => checked((int)p.Unsigned),
                _ => null
            };
        }
        if (Number("m_nGameState") is not int phase) return;
        static int? Team(int? value) => value is 2 or 3 ? value : null;
        int? winner = Team(Number("m_nGameWinner")), ggTeam = Team(Number("m_nGGTeam"));
        bool? called = entity.Props.TryGetValue("m_pGameRules.m_bGGCalled",out var gg) ? gg.AsBool : null;
        if (Markers.LastOrDefault() is {} last && last.State == phase && last.Winner == winner
            && last.GgTeam == ggTeam && last.GgCalled == called) return;
        Markers.Add(new(tick,clock.GameTimeAt(tick),phase,Name(phase),winner,ggTeam,called));
    }
}
