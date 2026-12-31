using ModSettings;
using UnityEngine;

namespace InteractiveMap;

internal enum LootVersion { Automatic, PilgrimToStalker, InterloperAndMisery }

internal sealed class Settings : JsonModSettings
{
    internal static readonly Settings Current = new();

    [Name("Use the interactive map")]
    [Description("Shows the community map in place of the game's map. Regions it doesn't have keep the game's map.")]
    public bool Enabled = true;

    [Name("Loot shown")]
    [Description("The map comes in two versions. Automatic picks the one for your difficulty.")]
    [Choice("Automatic", "Pilgrim, Voyageur, Stalker", "Interloper, Misery")]
    public LootVersion Loot = LootVersion.Automatic;

    [Name("Show my position")]
    [Description("Shows a live arrow where you are. Inside a building, it marks the door you went in through.")]
    public bool ShowPlayer = true;

    [Name("Show teammates")]
    [Description("Shows your Sky Co-op teammates in the same region.")]
    public bool ShowTeammates = true;

    [Name("Arrow size")]
    [Slider(0.5f, 3f, 26)]
    public float ArrowSize = 1f;

    [Name("Switch to the game's map")]
    [Description("Press while the map is open to go back and forth between this map and the game's own.")]
    public KeyCode SwitchKey = KeyCode.Tab;

    [Name("Centre on me")]
    [Description("Press while the map is open.")]
    public KeyCode CentreKey = KeyCode.Space;

    [Name("Download all maps in advance")]
    [Description("About 50 MB, once. When off, each map downloads the first time you need it.")]
    public bool DownloadAll = true;
}
