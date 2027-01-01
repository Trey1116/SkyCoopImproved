using MelonLoader;
using System.Reflection;

//This is a C# comment. Comments have no impact on compilation.

[assembly: AssemblyTitle(BuildInfo.ModName)]
[assembly: AssemblyCopyright($"Created by {BuildInfo.ModAuthor}")]

[assembly: AssemblyVersion(BuildInfo.ModVersion)]
[assembly: AssemblyFileVersion(BuildInfo.ModVersion)]
[assembly: MelonInfo(typeof(SkyCoop.ModMain), BuildInfo.ModName, BuildInfo.ModVersion, BuildInfo.ModAuthor)]

//This tells MelonLoader that the mod is only for The Long Dark.
[assembly: MelonGame("Hinterland", "TheLongDark")]

// packaging/GameTest plays the mod in the real game
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SkyCoopGameTest")]

internal static class BuildInfo
{
	internal const string ModName = "Sky Co-op REBORN";
	internal const string ModAuthor = "Filigrani & REDcat";
	internal const string ModVersion = "1.0.0";
}