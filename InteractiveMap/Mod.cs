using HarmonyLib;
using Il2Cpp;
using Il2CppTLD.Scenes;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;

[assembly: MelonInfo(typeof(InteractiveMap.Mod), "Interactive Map", "1.0.0", "Trey1116")]
[assembly: MelonGame("Hinterland", "TheLongDark")]

namespace InteractiveMap;

public sealed class Mod : MelonMod
{
    internal static MelonLogger.Instance Log { get; private set; } = null!;

    private static Panel_Map? s_GameMap;
    private static bool s_Showing;

    private readonly MapView m_View = new();
    private readonly List<(Vector3 Position, Vector3 Forward)> m_Players = new();
    private readonly List<Marker> m_Markers = new();
    private readonly List<UICamera> m_MutedCameras = new();
    private MapFiles m_Files = null!;

    private bool m_WasOpen, m_UseGameMap, m_Broken;
    private Region? m_Here, m_Wanted, m_Shown, m_DownloadFirst;
    private float m_DownloadAt;
    private bool m_Inside, m_Interloper;
    private Task<bool>? m_Request;

    public override void OnInitializeMelon()
    {
        Log = LoggerInstance;
        Settings.Current.AddToModSettings("Interactive Map");
        m_Files = new MapFiles(Path.Combine(MelonEnvironment.UserDataDirectory, "InteractiveMap"), text => Log.Msg(text));
    }

    public override void OnDeinitializeMelon() => m_Files.Dispose();

    public override void OnSceneWasInitialized(int buildIndex, string sceneName)
    {
        if (Regions.ForScene(sceneName) is not { } region) { return; }
        m_DownloadFirst = region;
        // The save's difficulty is known a little after its scene.
        m_DownloadAt = Time.realtimeSinceStartup + 10;
    }

    private void DownloadInAdvance()
    {
        if (m_DownloadFirst == null || Time.realtimeSinceStartup < m_DownloadAt) { return; }
        if (Settings.Current.Enabled)
        {
            bool interloper = UseInterloperMap();
            m_Files.Request(m_DownloadFirst, interloper);
            m_Files.Request(Regions.Island, interloper);
            if (Settings.Current.DownloadAll)
            {
                foreach (Region region in Regions.All) { m_Files.Request(region, interloper); }
            }
        }
        m_DownloadFirst = null;
    }

    // The game opens and closes its map during Update, so by now this frame's state is known.
    public override void OnLateUpdate()
    {
        if (m_Broken) { return; }
        try
        {
            DownloadInAdvance();
            Tick();
        }
        catch (Exception e)
        {
            // An error here would come back every frame, so leave the game's map alone until the next start.
            m_Broken = true;
            Log.Error($"The interactive map stopped, and the game's own map is back: {e}");
            try { HideMap(); } catch (Exception inner) { Log.Error(inner.Message); }
        }
    }

    private void Tick()
    {
        bool open = s_GameMap != null && s_GameMap && s_GameMap.IsEnabled();
        if (!open)
        {
            if (m_WasOpen) { HideMap(); }
            m_WasOpen = false;
            return;
        }
        if (!m_WasOpen)
        {
            m_WasOpen = true;
            m_UseGameMap = false;
            m_Interloper = UseInterloperMap();
            FindPlayer();
            Want(m_Here);
        }
        if (!Settings.Current.Enabled || m_Here == null) { return; }

        if (Input.GetKeyDown(Settings.Current.SwitchKey)) { m_UseGameMap = !m_UseGameMap; }
        if (m_UseGameMap || InterfaceManager.IsPanelEnabled<Panel_Confirmation>())
        {
            HideMap();
            return;
        }

        if (m_Shown != m_Wanted && !TryShow()) { return; }
        HandleInput();
        if (m_Shown == m_Wanted) { m_View.Draw(PlayerMarker(), TeammateMarkers()); }
    }

    private void Want(Region? region)
    {
        m_Wanted = region;
        m_Request = region == null ? null : m_Files.Request(region, m_Interloper);
    }

    /// <summary>Returns true when a map is on screen, which is the previous one while the next one downloads.</summary>
    private bool TryShow()
    {
        if (m_Request is { IsCompleted: true })
        {
            bool shown = m_Request.Result && m_View.Show(m_Wanted!, m_Files.PathOf(m_Wanted!, m_Interloper));
            if (shown)
            {
                m_Shown = m_Wanted;
                TakeInput();
                return true;
            }
            if (m_Request.Result) { m_Files.Forget(m_Wanted!, m_Interloper); }
            m_Request = null;
            // Keep the picture that is up. Without one, the game's map stays, and opening it again tries again.
            if (m_Shown != null) { m_Wanted = m_Shown; }
        }
        return m_Shown != null;
    }

    private void HideMap()
    {
        if (m_View.Visible) { m_View.Hide(); }
        m_Shown = null;
        s_Showing = false;
        foreach (UICamera camera in m_MutedCameras)
        {
            if (camera) { camera.useMouse = true; }
        }
        m_MutedCameras.Clear();
    }

    /// <summary>Keeps clicks from reaching the buttons of the game's map, which is still there underneath.</summary>
    private void TakeInput()
    {
        s_Showing = true;
        if (m_MutedCameras.Count > 0) { return; }
        BetterList<UICamera> cameras = UICamera.list;
        for (int i = 0; i < cameras.size; i++)
        {
            UICamera camera = cameras[i];
            if (!camera || !camera.useMouse) { continue; }
            camera.useMouse = false;
            m_MutedCameras.Add(camera);
        }
    }

    private void HandleInput()
    {
        if (Cursor.lockState == CursorLockMode.Locked) { Cursor.lockState = CursorLockMode.None; }
        if (!Cursor.visible) { Cursor.visible = true; }

        (double X, double Y)? click = m_View.HandleMouse();
        if (Input.GetMouseButtonDown(1))
        {
            Want(m_Shown == Regions.Island ? m_Here : Regions.Island);
        }
        else if (click is { } at && m_Shown == Regions.Island && Regions.AtIslandPixel(at.X, at.Y) is { } region)
        {
            Want(region);
        }
        else if (Input.GetKeyDown(Settings.Current.CentreKey))
        {
            if (m_Shown == m_Here) { m_View.CentreOnPlayer(); }
            else { Want(m_Here); }
        }
    }

    private static bool UseInterloperMap()
    {
        if (Settings.Current.Loot != LootVersion.Automatic) { return Settings.Current.Loot == LootVersion.InterloperAndMisery; }
        return ExperienceModeManager.GetCurrentExperienceModeType() is ExperienceModeType.Interloper or ExperienceModeType.Misery;
    }

    private void FindPlayer()
    {
        SceneSet scene = GameManager.m_ActiveSceneSet;
        m_Inside = scene && !scene.m_IsOutdoors;
        SceneSet outdoors = m_Inside ? GameManager.m_LastOutdoorSceneSet : scene;
        string? name = outdoors ? outdoors.name : null;
        if (name == null && m_Inside) { name = GameManager.m_SceneTransitionData.m_LastOutdoorScene; }
        m_Here = Regions.ForScene(name);
        if (m_Here == null) { Log.Msg($"No interactive map for {name ?? "this place"}, so this is the game's map."); }
    }

    private Marker? PlayerMarker()
    {
        if (!Settings.Current.ShowPlayer || m_Shown != m_Here || m_Here?.Grid is not { } grid) { return null; }
        if (m_Inside)
        {
            // The game remembers the last door that was used to go from outdoors to indoors.
            Vector3 door = GameManager.m_SceneTransitionData.m_PosBeforeInteriorLoad;
            return door == Vector3.zero ? null : ToMarker(grid, door, Vector3.forward, true);
        }
        Transform player = GameManager.GetPlayerTransform();
        Camera camera = GameManager.GetMainCamera();
        return player ? ToMarker(grid, player.position, camera ? camera.transform.forward : player.forward, false) : null;
    }

    private List<Marker> TeammateMarkers()
    {
        m_Markers.Clear();
        if (Settings.Current.ShowTeammates && !m_Inside && m_Shown == m_Here && m_Here?.Grid is { } grid)
        {
            Teammates.Collect(m_Players);
            foreach ((Vector3 position, Vector3 forward) in m_Players) { m_Markers.Add(ToMarker(grid, position, forward, false)); }
        }
        return m_Markers;
    }

    private static Marker ToMarker(Grid grid, Vector3 position, Vector3 forward, bool isDoor)
    {
        (double x, double y) = grid.ToPixel(position.x, position.z);
        return new Marker(x, y, grid.AngleOf(forward.x, forward.z), isDoor);
    }

    [HarmonyPatch(typeof(Panel_Map), nameof(Panel_Map.Enable), typeof(bool), typeof(bool))]
    private static class RememberPanel
    {
        private static void Postfix(Panel_Map __instance) => s_GameMap = __instance;
    }

    [HarmonyPatch]
    private static class SkipGameMapControls
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Panel_Map), nameof(Panel_Map.DoMouseControls));
            yield return AccessTools.Method(typeof(Panel_Map), nameof(Panel_Map.DoGamepadControls));
            yield return AccessTools.Method(typeof(Panel_Map), nameof(Panel_Map.CheckForHoverState));
            yield return AccessTools.Method(typeof(Panel_Map), nameof(Panel_Map.MagnetTowardsHoveredIcon));
            yield return AccessTools.Method(typeof(Panel_Map), nameof(Panel_Map.MaybeFollowMouseWithCrosshair));
        }

        private static bool Prefix() => !s_Showing;
    }
}
