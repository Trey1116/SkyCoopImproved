using LiteNetLib;
using LiteNetLib.Utils;

namespace SkyCoopServer
{
    // Which screen a joining player is on. Sent as a number, so only add new ones at the end.
    public enum JoinStage
    {
        Connected,
        GotServerData,
        ChoosingRegion,
        ChoosingSurvivor,
        ChoosingFeats,
        MessageOpen,
        MainMenu,
        OtherScreen,
        LoadingWorld,
    }

    // Writes down how far joining players get. Without this a player who is still picking a region,
    // and a player whose game is stuck, look the same in the host's log: nothing at all.
    public static class JoinWatch
    {
        public const int c_FirstWarningSeconds = 60;

        public static string Describe(JoinStage Stage)
        {
            switch (Stage)
            {
                case JoinStage.Connected: return "connected, hasn't confirmed our server data yet";
                case JoinStage.GotServerData: return "got our server data";
                case JoinStage.ChoosingRegion: return "choosing a region";
                case JoinStage.ChoosingSurvivor: return "choosing a survivor";
                case JoinStage.ChoosingFeats: return "choosing feats";
                case JoinStage.MessageOpen: return "a message box is open";
                case JoinStage.MainMenu: return "in the main menu, no join screen is open";
                case JoinStage.OtherScreen: return "on a screen that isn't part of joining";
                case JoinStage.LoadingWorld: return "loading the world";
                default: return $"unknown step {(int)Stage}";
            }
        }

        public static void OnStage(NetPeer Client, NetDataReader Reader, Server ServerInstance)
        {
            JoinStage Stage = (JoinStage)Reader.GetInt();
            DataStr.PlayerData Player = ServerInstance.m_PlayersData.GetPlayer(Client.Id);
            if (Player == null || Player.m_ReachedWorld)
            {
                return;
            }

            Player.m_JoinStage = Stage;
            Player.m_JoinStageSince = DateTime.UtcNow;
            Logger.Log(ConsoleColor.Cyan, $"[Join] {Player.m_PlayerName}: {Describe(Stage)}");
        }

        public static void OnReachedWorld(DataStr.PlayerData Player, string SceneName)
        {
            if (!Player.m_ReachedWorld)
            {
                Player.m_ReachedWorld = true;
                Logger.Log(ConsoleColor.Green, $"[Join] {Player.m_PlayerName} is in the world ({SceneName}), {(int)(DateTime.UtcNow - Player.m_ConnectedAt).TotalSeconds} s after connecting");
            }
        }

        public static void UpdateEverySecond(Server ServerInstance)
        {
            DateTime Now = DateTime.UtcNow;
            List<NetPeer> Peers = new List<NetPeer>();
            ServerInstance.m_Instance.GetConnectedPeers(Peers);

            foreach (NetPeer Peer in Peers)
            {
                DataStr.PlayerData Player = ServerInstance.m_PlayersData.GetPlayer(Peer.Id);
                if (Player == null || Player.m_ReachedWorld)
                {
                    continue;
                }

                int Waited = (int)(Now - Player.m_ConnectedAt).TotalSeconds;
                if (Waited < Player.m_NextJoinWarning)
                {
                    continue;
                }

                // 1, 2, 4, 8... minutes
                Player.m_NextJoinWarning = Math.Max(Player.m_NextJoinWarning, Waited) * 2;
                Logger.Log(ConsoleColor.Yellow, $"[Join] {Player.m_PlayerName} (client {Peer.Id}) still isn't in the world after {Waited} s. Last step: {Describe(Player.m_JoinStage)}, for {(int)(Now - Player.m_JoinStageSince).TotalSeconds} s.");
            }
        }
    }
}
