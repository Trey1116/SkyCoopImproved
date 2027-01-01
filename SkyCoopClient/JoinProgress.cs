using Il2Cpp;
using SkyCoop;
using SkyCoopServer;
using UnityEngine;

namespace SkyCoopClient
{
    // Follows one join from "connected" to "in the world", tells the host which screen it is on,
    // and ends a join that can't continue with a message instead of leaving the player in front of nothing.
    public class JoinProgress
    {
        // The host can't answer while its own game is frozen on a loading screen, so this has to be longer than a slow load.
        const float c_ServerDataTimeoutSeconds = 60;
        // Screens overlap for a moment when one opens the next.
        const float c_SettleSeconds = 1;

        float m_WaitingSince = -1;
        bool m_Done = false;
        JoinStage m_Sent = JoinStage.Connected;
        JoinStage m_Seen = JoinStage.Connected;
        float m_SeenSince = 0;

        public void OnConnected()
        {
            m_WaitingSince = Time.realtimeSinceStartup;
        }

        public void OnServerData()
        {
            m_WaitingSince = -1;
            Report(JoinStage.GotServerData);
        }

        public void Update()
        {
            float Now = Time.realtimeSinceStartup;

            if (!ModMain.Client.m_IsReady)
            {
                if (m_WaitingSince >= 0 && Now - m_WaitingSince > c_ServerDataTimeoutSeconds)
                {
                    m_WaitingSince = -1;
                    Fail("The host let you in but never sent the data about its server.\nTry joining again.");
                }
                return;
            }

            if (m_Done)
            {
                return;
            }

            if (!Minimalizer.s_LoadingFlag && ModMain.IsGameplayScene())
            {
                m_Done = true; // The scene change itself tells the host.
                return;
            }

            JoinStage Stage = GetStage();
            if (Stage != m_Seen)
            {
                m_Seen = Stage;
                m_SeenSince = Now;
            }
            else if (Stage != m_Sent && Now - m_SeenSince > c_SettleSeconds)
            {
                Report(Stage);
            }
        }

        // Watching must never get in the way of the join itself.
        public void StopWatching(Exception Error)
        {
            m_Done = true;
            m_WaitingSince = -1;
            SkyCoop.Logger.Log(ConsoleColor.Red, $"[Join] Stopped watching the join: {Error}");
        }

        void Report(JoinStage Stage)
        {
            m_Sent = Stage;
            SkyCoop.Logger.Log(ConsoleColor.Cyan, $"[Join] Me: {JoinWatch.Describe(Stage)}");
            ClientSend.SendJoinStage(Stage);
        }

        static JoinStage GetStage()
        {
            if (Minimalizer.s_LoadingFlag)
            {
                return JoinStage.LoadingWorld;
            }
            if (InterfaceManager.IsPanelEnabled<Panel_Confirmation>())
            {
                return JoinStage.MessageOpen;
            }
            if (InterfaceManager.IsPanelEnabled<Panel_SelectWorldMap>() || InterfaceManager.IsPanelEnabled<Panel_SelectRegion_Map>())
            {
                return JoinStage.ChoosingRegion;
            }
            if (InterfaceManager.IsPanelEnabled<Panel_SelectSurvivor>())
            {
                return JoinStage.ChoosingSurvivor;
            }
            if (InterfaceManager.IsPanelEnabled<Panel_MainMenu>())
            {
                GameObject Feats = InterfaceManager.GetPanel<Panel_MainMenu>().m_SelectFeatWindow;
                return Feats && Feats.activeInHierarchy ? JoinStage.ChoosingFeats : JoinStage.MainMenu;
            }
            return JoinStage.OtherScreen;
        }

        // Leaves the server and says why, to the player and in the host's log.
        public static void Fail(string Reason)
        {
            SkyCoop.Logger.Log(ConsoleColor.Red, $"[Join] Can't finish joining: {Reason}");
            ModMain.Client.DisconnectWithReason(Reason);
            MenuHook.RemovePleaseWait();
            MenuHook.DoJoinFailed(Reason);
        }
    }
}
