using SHCDESE.API;

namespace Pathfinding.UnitCommands
{
    // Anforderungen GRP-01 (G7): the one owner rule for player-issued manual commands. Cursor
    // witnesses, click admission and execution, formation selection/preview and the Shift queue all
    // ask it, so a selection is never accepted by one stage and rejected by the next.
    // In the map editor the user commands every player chosen with SetEditorPlayerID; the saved AI
    // flag does not make such an order AI behaviour. Outside the editor an AI-owned tribe's orders
    // come from the AI. The editor is local only, so in multiplayer this is exactly
    // "valid and not AI". Genuine AI behaviour (AI siege decisions, AI route settings) keeps reading
    // IsAIPlayer directly.
    internal static class ManualCommandOwner
    {
        internal static bool Is(int player)
        {
            var players = GamePlayerManagerAPI.Instance;
            return players.IsPlayerIdValid(player) &&
                (!players.IsAIPlayer(player) || APIShared.GameModes.GameModeHelper.IsMapEditor());
        }
    }
}
