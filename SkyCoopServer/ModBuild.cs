namespace SkyCoopServer
{
    // Which release of this fork the DLLs came from. Tag build-31 is build 31.
    // The build workflow fills in the number. 0 means a build without a release, which joins and accepts anyone.
    public static class ModBuild
    {
        public static int Number = 0;

        public const string c_ReleasesPage = "github.com/Trey1116/SkyCoopImproved/releases";

        // Marks a refused join as "your build differs", followed by the host's build number.
        public const string c_RejectMarker = "SkyCoopBuild";
    }
}
