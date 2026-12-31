using LiteNetLib;
using MelonLoader.Utils;
using SkyCoop;
using SkyCoopServer;

namespace SkyCoopClient
{
    // What the player sees when the host refuses them because it runs another build.
    public static class UpdateOnJoin
    {
        static Task? s_Task = null;
        static int s_TaskBuild = 0;
        static int s_WaitingForRestart = 0;

        public static bool TryGetHostBuild(DisconnectInfo Info, out int HostBuild)
        {
            HostBuild = 0;
            return Info.Reason == DisconnectReason.ConnectionRejected
                && Info.AdditionalData != null
                && Info.AdditionalData.TryGetString(out string Marker)
                && Marker == ModBuild.c_RejectMarker
                && Info.AdditionalData.TryGetInt(out HostBuild)
                && HostBuild > 0;
        }

        public static void OnHostHasOtherBuild(int HostBuild)
        {
            SkyCoop.Logger.Log(ConsoleColor.Yellow, $"[Update] Host runs build {HostBuild}, this is build {ModBuild.Number}");

            if (s_Task != null)
            {
                return;
            }

            if (HostBuild == s_WaitingForRestart)
            {
                ShowRestartMessage(HostBuild);
            }
            else if (HostBuild < ModBuild.Number)
            {
                MenuHook.DoOKMessage("Host has an older build", $"The host runs build {HostBuild} and you have build {ModBuild.Number}.\nThe host has to update from {ModBuild.c_ReleasesPage}");
            }
            else if (!Settings.m_Options.m_AutoUpdate)
            {
                MenuHook.DoOKMessage("Host has a newer build", $"The host runs build {HostBuild} and you have build {ModBuild.Number}.\nAutomatic updates are off. Get it from {ModBuild.c_ReleasesPage}");
            }
            else
            {
                MenuHook.DoPleaseWait("Updating Sky Co-op...", $"The host runs build {HostBuild} and you have build {ModBuild.Number}.\nDownloading build {HostBuild} and backing up your saves.");

                string[] Dlls = { typeof(ModMain).Assembly.Location, typeof(Server).Assembly.Location };
                string GameFolder = MelonEnvironment.GameRootDirectory;
                string Saves = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hinterland", "TheLongDark");
                s_TaskBuild = HostBuild;
                s_Task = Task.Run(() => ModUpdater.Install(HostBuild, ModUpdater.c_DownloadUrl, Dlls, GameFolder, Saves));
            }
        }

        // Dialogs only work from the game's main thread, so the result is picked up here.
        public static void Update()
        {
            if (s_Task == null || !s_Task.IsCompleted)
            {
                return;
            }

            Task Finished = s_Task;
            s_Task = null;
            MenuHook.RemovePleaseWait();

            if (Finished.IsCompletedSuccessfully)
            {
                SkyCoop.Logger.Log(ConsoleColor.Green, $"[Update] Build {s_TaskBuild} is installed, waiting for a restart");
                s_WaitingForRestart = s_TaskBuild;
                ShowRestartMessage(s_TaskBuild);
            }
            else
            {
                SkyCoop.Logger.Log(ConsoleColor.Red, "[Update] Failed: " + Finished.Exception);
                string Reason = Finished.Exception?.GetBaseException().Message ?? "Cancelled";
                MenuHook.DoOKMessage("Update failed", $"{Reason}\nYou still have build {ModBuild.Number}. You can get build {s_TaskBuild} from {ModBuild.c_ReleasesPage}");
            }
        }

        static void ShowRestartMessage(int Build)
        {
            MenuHook.DoOKMessage("Sky Co-op updated", $"Build {Build} is installed.\nClose the game, start it again, then join.");
        }
    }
}
