namespace InteractiveMap;

/// <summary>Turns a position in the game into a pixel on a map picture.</summary>
/// <remarks>
/// The pictures have a 100 metre grid with the game's own coordinates printed along the edges. The numbers here were
/// measured from those grid lines: coordinate = scale * pixel + offset, with pixels counted from the top left.
/// Swapped is for pictures that run along the game's Z axis from left to right.
/// </remarks>
public sealed record Grid(bool Swapped, double ScaleX, double OffsetX, double ScaleY, double OffsetY)
{
    public (double X, double Y) ToPixel(double worldX, double worldZ)
    {
        double across = Swapped ? worldZ : worldX;
        double down = Swapped ? worldX : worldZ;
        return ((across - OffsetX) / ScaleX, (down - OffsetY) / ScaleY);
    }

    /// <summary>How far to turn an arrow that points up, in degrees counterclockwise, to match a direction in the game.</summary>
    public double AngleOf(double forwardX, double forwardZ)
    {
        (double x0, double y0) = ToPixel(0, 0);
        (double x1, double y1) = ToPixel(forwardX, forwardZ);
        return Math.Atan2(x0 - x1, y0 - y1) * 180 / Math.PI;
    }
}

/// <param name="Hotspot">Left, top, right and bottom of the region's name on the island picture.</param>
public sealed record Region(string Id, string Title, int Width, int Height, string PilgrimSha256, string InterloperSha256,
    Grid? Grid, string[] Scenes, int[]? Hotspot = null)
{
    public string FileName(bool interloper) => $"{Id}-{(interloper ? "interloper" : "pilgrim")}.jpg";
    public string Sha256(bool interloper) => interloper ? InterloperSha256 : PilgrimSha256;
}

public static class Regions
{
    /// <summary>The version of github.com/Elektronixx/TLD-Interactive-Map that everything here was measured on.</summary>
    /// <remarks>Its pictures are replaced now and then. A new version needs new hashes, sizes and grids.</remarks>
    public const string SourceCommit = "2c845c6f6cccd39e733e647a0d80c0c686d783e0";

    public static readonly Region[] All =
    {
        new("mystery-lake", "Mystery Lake", 4235, 4650,
            "fa89e28c94602a717c54ce8d90b955066261619ac5a3b2d5e14a590e266fc56e",
            "d29131821bd2d6fb2419031d7df062b23f04a1ef72e7f552d213eaad3ec32c56",
            new(false, 0.499500, -240.96, -0.499500, 2041.21), new[] { "LakeRegion" },
            new[] { 2022, 1005, 2276, 1068 }),
        new("coastal-highway", "Coastal Highway", 4028, 3128,
            "16baa22d62d14eb26f5e99d6918968117ef1ae4d18b708469cf7e002dfb52f21",
            "626f66a3483896b8841fae2a8eb84d4e8564c4b15290eed55ccf6f0287533db9",
            new(false, 0.665779, -1440.61, -0.665779, 1441.28), new[] { "CoastalRegion" },
            new[] { 2897, 1352, 3206, 1413 }),
        new("pleasant-valley", "Pleasant Valley", 4936, 4864,
            "917bf2cc0c838bf6cd3cd538936f69e063577aef3e855679c721c150af95f4d6",
            "103804bed3af54c8ea77257e134a0d98db5ffe2da04eda76acab0c288389fd2b",
            new(true, 0.664894, -141.22, 0.664452, 106.31), new[] { "RuralRegion" },
            new[] { 2735, 735, 3035, 798 }),
        new("desolation-point", "Desolation Point", 2490, 2493,
            "472d6bce38523cf5d581d80012bc950eb21fa9e09ac57322b133b4868c01d5ac",
            "acdb26a2525a29577c6cba32e2393c7d649595ed7d86a179c91323974a82b27d",
            new(false, 0.667111, -79.05, -0.667557, 1779.77), new[] { "WhalingStationRegion" },
            new[] { 3225, 1548, 3540, 1611 }),
        new("timberwolf-mountain", "Timberwolf Mountain", 3067, 3648,
            "d250c69bb6a19b010ab5f402d1471128fd6a128ebeb96e1a52fcdf5efc0b5371",
            "ad42f58d4f2f5e5579beda4f45915fb31e72d2a5841b5c4252a563d5aa6afeec",
            new(false, 0.682128, -42.29, -0.681663, 2041.24), new[] { "CrashMountainRegion" },
            new[] { 2938, 434, 3313, 493 }),
        new("forlorn-muskeg", "Forlorn Muskeg", 3308, 3894,
            "7d43ce2a45fb7ac04d3474571761ef21485553e0928cf9c5e7594e601597471f",
            "df5c45f017295b40677be01b47d9bfbd01805e9107ea36b86aef401d87139048",
            new(false, 0.662691, -249.70, -0.662691, 2241.75), new[] { "MarshRegion" },
            new[] { 1747, 1332, 2046, 1394 }),
        new("broken-railroad", "Broken Railroad", 2506, 2424,
            "bb0e8f8c9269ce19c6e856b2288fdd865af295cbe73bda78c0e07fb0fa852a0f",
            "448e238280e3bb3cc1c142f5168b9aac82ac34eab2e5eb8082aa03a72e1f8e1c",
            new(true, 0.715820, 52.40, 0.716332, -346.92), new[] { "TracksRegion" },
            new[] { 1312, 1266, 1628, 1329 }),
        new("mountain-town", "Mountain Town", 3171, 4235,
            "e2601f580416d026f1e3cd2f80cfd746de128a986451774a266e8addafeeaf1c",
            "4ae36882057ce6f4e079514e62ebaf77ea16dbba77efc185da2df3a0e56d668a",
            new(false, 0.657462, 156.28, -0.657030, 2542.38), new[] { "MountainTownRegion" },
            new[] { 1587, 795, 1876, 855 }),
        new("hushed-river-valley", "Hushed River Valley", 3025, 3326,
            "79545ad3dc3056e03dfeae7bd353850dd9a596468874e8e3b42f75d92a559244",
            "4b0760dbff8cd393484930dde06d259fd7f15492cbe594b1f14bc65374d558c2",
            new(false, 0.655738, -41.97, -0.656168, 1942.32), new[] { "RiverValleyRegion" },
            new[] { 1405, 366, 1769, 429 }),
        new("bleak-inlet", "Bleak Inlet", 3672, 3974,
            "3182f22ce827f21ad0112e2a60b616c0587875d76ca2b48eae1de107fd146d22",
            "c63ff340722883b623dd3081ba26470fc573eb1d3a6f9cb9ec96e27ee09d2ffb",
            new(false, 0.658328, -1357.60, -0.657895, 1457.89), new[] { "CanneryRegion" },
            new[] { 2358, 1570, 2585, 1629 }),
        new("ash-canyon", "Ash Canyon", 3313, 3917,
            "eac792d8b0dcbe537238f62b2bc9a12af117e892f8c3580d479cc4407fccab77",
            "08228917b3d115c2272409974d77d49b4f7f43c2fa1f2748609dcf1f03770c68",
            new(false, 0.651466, -1078.18, -0.651466, 1078.83), new[] { "AshCanyonRegion" },
            new[] { 3425, 300, 3650, 360 }),
        new("blackrock", "Blackrock", 3870, 4171,
            "1bc4403604c6f600cae549312fbe91c78e8fd01eb82f300a68c6728d099c0619",
            "2047202e2024e1c4ed57e3745a5b83bcde34144a33002adeaf11c28619352f31",
            new(false, 0.661376, -1280.03, -0.661376, 1176.72), new[] { "BlackrockRegion" },
            new[] { 2617, 205, 2828, 265 }),
        new("ravine", "Ravine", 2275, 1436,
            "8bb041ede06ea9e680bef53c5ea271b731031a07d653a419b57920c13d06a4b4",
            "d4649125fa95b79b69e6e9490743aeb03a70f8d1ca4e1d835d9b606b5a528167",
            new(false, 0.665336, -1272.19, -0.664452, 542.86), new[] { "RavineTransitionZone" },
            new[] { 2459, 1212, 2662, 1294 }),
        new("winding-river-carter-hydro-dam", "Winding River", 3826, 3375,
            "7b0b1ceb81d4fe43c4ab1404f0d36d22f061e638642cecb0547b292db7531b45",
            "934693186f4c4664ba378ad4a4f1e0346f8d26e48071b90c20fa9e51dd87e081",
            new(false, 0.424989, -610.96, -0.424628, 951.38), new[] { "DamRiverTransitionZoneB" },
            new[] { 2459, 1132, 2715, 1192 }),
        new("crumbling-highway", "Crumbling Highway", 2097, 1867,
            "45e77ded680d97351375f6815dc2b6d73d7ea584fdb4754e60440988ea14eb45",
            "45e77ded680d97351375f6815dc2b6d73d7ea584fdb4754e60440988ea14eb45",
            new(false, 0.427350, -47.86, -0.427350, 850.43), new[] { "HighwayTransitionZone" },
            new[] { 3039, 1805, 3375, 1882 }),
        new("keepers-pass", "Keeper's Pass", 1859, 2461,
            "6072bc21911ed6212d1c8367163016df268346351e9925176fe32434cdd9495f",
            "a9f14a6600d90cdd6d813d7b4f29d81b87b79866b9c598981bc4ade57ff26862",
            new(false, -0.678426, 1179.38, 0.680272, -382.31), new[] { "BlackrockTransitionZone", "CanyonRoadTransitionZone" },
            new[] { 2222, 567, 2485, 643 }),
        new("far-range-branch-line", "Far Range Branch Line", 3194, 1542,
            "f1d5c0f64ac5bcb835741fd15b28876725064848a3d017b20f8343ae31099cdb",
            "124b90908a6bdcbe3b059878146c61d16af0118b878c3890ee4dec9f28143f8f",
            new(true, -0.662252, 1356.95, -0.662252, 353.64), new[] { "LongRailTransitionZone" },
            new[] { 741, 1591, 1127, 1667 }),
        new("transfer-pass", "Transfer Pass", 1987, 2146,
            "a6f2b387db475032e4c02e192d81129a4199a366781401d16a65fa8d5ca2be61",
            "7fbc379fafc7ed547bd9c00f902b406e09ce13ceccd63a0dfc6539dfcc94b26c",
            new(false, 0.662691, -857.65, -0.660502, 853.17), new[] { "HubRegion" },
            new[] { 655, 1294, 924, 1356 }),
        new("forsaken-airfield", "Forsaken Airfield", 4715, 5251,
            "14cebba4f23a871d63f8dddfe74e4e4a6bad82729fb5028b0008caac2225edeb",
            "c412af26a36b7b6e99f4b076a78f2a10a64823da0081608e20247429914b5816",
            new(false, 0.661376, -1557.87, -0.661376, 1557.54), new[] { "AirfieldRegion" },
            new[] { 193, 1379, 524, 1440 }),
        new("zone-of-contamination", "Zone of Contamination", 3203, 3803,
            "d5967a120da7ff4591d2792bda3992721a9591e0d3b40ab462afbe78bc7e3225",
            "dc178b6682db22c212759454aeb28ba66bec176aafcdb983a70a07a21779bdd9",
            new(false, 0.660939, -1055.19, -0.660066, 853.14), new[] { "MiningRegion" },
            new[] { 814, 1176, 1093, 1269 }),
        new("sundered-pass", "Sundered Pass", 4254, 5006,
            "1c6187e35067c0034d7696e53b4ff2c09730ba7e8962e3a7dcf479c5142a81f5",
            "338b4f0288a94f052f7532a07c3162c7d4e37023525a717cc44d99239e280b04",
            new(false, -0.663570, 1360.72, 0.663570, -1460.05), new[] { "MountainPassRegion" },
            new[] { 589, 945, 860, 1008 }),
        // The scene name is a guess, because it is only in the Iron Road DLC. The island picture is older than Port Remnant.
        new("ir-port-remnant", "Port Remnant (Iron Road)", 2882, 3409,
            "4e1d751419108385224914157f7392912334cfe2a98dd1f521ecf91b2be66d64",
            "23a32afd862d6023d8939bc3438d4aca0ba1930b995e0ef18a14320ae2c23fbc",
            new(false, 0.665336, -958.88, -0.664452, 859.47), new[] { "PortRemnantRegion", "PortRemnant" }),
        new("transition-cave", "Transition Cave", 2048, 2048,
            "294c82c0e52fcfb2ee890ea4f77a006e779ff22a45dbc54ab6e19e223c759b87",
            "294c82c0e52fcfb2ee890ea4f77a006e779ff22a45dbc54ab6e19e223c759b87",
            null, new string[0],
            new[] { 610, 1060, 780, 1140 }),
        new("langston-mine", "Langston Mine", 2048, 2048,
            "2a00f3162e6bf19a86d8a5a11fcb0a22a8c401c300df4c7b73526977a4183aac",
            "2a00f3162e6bf19a86d8a5a11fcb0a22a8c401c300df4c7b73526977a4183aac",
            null, new string[0],
            new[] { 910, 1035, 1025, 1100 }),
        new("game-world", "Great Bear Island", 4017, 2048,
            "3d17711796bed70409fe806cf890c1aa31300eefb089e76225a7b90314da716e",
            "3d17711796bed70409fe806cf890c1aa31300eefb089e76225a7b90314da716e",
            null, new string[0]),
    };

    public static readonly Region Island = All[^1];

    public static Region? ForScene(string? scene)
    {
        if (string.IsNullOrEmpty(scene)) { return null; }
        foreach (Region region in All)
        {
            foreach (string name in region.Scenes)
            {
                // Parts of a region are scenes of their own, such as LakeRegion_WILDLIFE.
                if (scene.Equals(name, StringComparison.OrdinalIgnoreCase)
                    || scene.StartsWith(name + "_", StringComparison.OrdinalIgnoreCase)) { return region; }
            }
        }
        return null;
    }

    public static Region? AtIslandPixel(double x, double y)
    {
        const int Margin = 25;
        foreach (Region region in All)
        {
            if (region.Hotspot is { } r && x >= r[0] - Margin && x <= r[2] + Margin && y >= r[1] - Margin && y <= r[3] + Margin)
            {
                return region;
            }
        }
        return null;
    }
}
