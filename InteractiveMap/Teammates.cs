using System.Collections;
using System.Reflection;
using UnityEngine;

namespace InteractiveMap;

/// <summary>Reads other players from Sky Co-op Reborn when it is installed, without needing it.</summary>
internal static class Teammates
{
    private static bool s_Searched;
    private static FieldInfo? s_Players, s_Id, s_Position, s_Rotation, s_Action, s_IsSpectator;
    private static MethodInfo? s_IsTeammate;

    internal static void Collect(List<(Vector3 Position, Vector3 Forward)> result)
    {
        result.Clear();
        if (!s_Searched) { Search(); }
        if (s_Players?.GetValue(null) is not IEnumerable players) { return; }

        bool spectator = s_IsSpectator?.GetValue(null) is true;
        foreach (object? entry in players)
        {
            // Sky Co-op turns a player's object off when that player is in another scene.
            if (entry is not MonoBehaviour player || !player || !player.gameObject.activeSelf) { continue; }
            if (s_Action!.GetValue(entry)?.ToString() == "Death") { continue; }
            if (!spectator && s_IsTeammate!.Invoke(null, new[] { s_Id!.GetValue(entry) }) is not true) { continue; }
            var rotation = (Quaternion)s_Rotation!.GetValue(entry)!;
            result.Add(((Vector3)s_Position!.GetValue(entry)!, rotation * Vector3.forward));
        }
    }

    private static void Search()
    {
        s_Searched = true;
        Assembly? mod = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "SkyCoopClient");
        if (mod == null) { return; }

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        Type? manager = mod.GetType("SkyCoop.PlayersManager");
        Type? player = mod.GetType("SkyCoop.Comps+NetworkPlayer");
        s_IsTeammate = mod.GetType("SkyCoopClient.SquadHUD")?.GetMethod("IsTeammate", Any, new[] { typeof(int) });
        s_Id = player?.GetField("m_PlayerID", Any);
        s_Position = player?.GetField("m_Position", Any);
        s_Rotation = player?.GetField("m_Rotation", Any);
        s_Action = player?.GetField("m_Action", Any);
        s_IsSpectator = manager?.GetField("s_Spectator", Any);
        if (s_IsTeammate != null && s_Id != null && s_Position != null && s_Rotation != null && s_Action != null)
        {
            s_Players = manager?.GetField("s_Players", Any);
        }
        if (s_Players == null) { Mod.Log.Warning("This version of Sky Co-op doesn't share its players, so teammates won't show."); }
    }
}
