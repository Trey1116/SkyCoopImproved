using LiteNetLib;
using LiteNetLib.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SkyCoopServer
{
    // A snow shelter built by a player. The server owns its condition, the players only show it.
    public class SnowShelterState
    {
        public const float c_HoursRuinedBeforeRemoval = 72; // Same as the game

        public string GUID { get; set; } = "";
        public float[] Position { get; set; } = new float[3];
        public float[] Rotation { get; set; } = new float[] { 0, 0, 0, 1 };
        public float Condition { get; set; } = 1; // 0 is collapsed, 1 is like new
        public float DailyDecay { get; set; } // How much of the condition is lost, comes from the game's own prefab
        public float BlizzardHourlyDecay { get; set; }
        public float HoursRuined { get; set; }
        public float UpdatedAt { get; set; } // In-game hours of the server

        private float m_LastSentCondition = -1;

        public bool IsRuined()
        {
            return Condition <= 0;
        }

        // Same rules as SnowShelter.Update, and SnowShelter.Deserialize for the time nobody was around.
        public void Age(float Now, bool IsBlizzard)
        {
            float Elapsed = Now - UpdatedAt;
            UpdatedAt = Now;
            if (!(Elapsed > 0)) { return; }

            if (IsRuined())
            {
                HoursRuined += Elapsed;
                return;
            }

            // After a longer break nobody knows how the weather was, the game leaves blizzards out then as well.
            float BlizzardHours = IsBlizzard ? Math.Min(Elapsed, 1) : 0;
            Condition -= Elapsed / 24f * DailyDecay + BlizzardHours * BlizzardHourlyDecay;
            if (Condition < 0.0001f)
            {
                Condition = 0;
                HoursRuined = 0;
            }
        }

        // Sending every tiny change would be a message per second for each shelter.
        public bool ShouldSend()
        {
            return m_LastSentCondition != Condition && (IsRuined() || Math.Abs(m_LastSentCondition - Condition) >= 0.01f);
        }

        // The original RebornV1 can't load a scene file with Infinity or NaN in it.
        public void Sanitize()
        {
            GUID ??= "";
            Position = Finite(Position, new float[3]);
            Rotation = Finite(Rotation, new float[] { 0, 0, 0, 1 });
            Condition = Math.Clamp(Finite(Condition, 1), 0, 1);
            DailyDecay = Math.Max(0, Finite(DailyDecay, 0));
            BlizzardHourlyDecay = Math.Max(0, Finite(BlizzardHourlyDecay, 0));
            HoursRuined = Math.Max(0, Finite(HoursRuined, 0));
            UpdatedAt = Finite(UpdatedAt, 0);
        }

        private static float Finite(float Value, float Fallback)
        {
            return float.IsFinite(Value) ? Value : Fallback;
        }

        private static float[] Finite(float[] Values, float[] Fallback)
        {
            return Values != null && Values.Length == Fallback.Length && Values.All(float.IsFinite) ? Values : Fallback;
        }

        public void Write(NetDataWriter Writer)
        {
            Writer.Put(GUID ?? "");
            Writer.Put(new Vector3(Position[0], Position[1], Position[2]));
            Writer.Put(new Quaternion(Rotation[0], Rotation[1], Rotation[2], Rotation[3]));
            Writer.Put(Condition);
            Writer.Put(DailyDecay);
            Writer.Put(BlizzardHourlyDecay);
            m_LastSentCondition = Condition;
        }

        public static SnowShelterState Read(NetDataReader Reader)
        {
            SnowShelterState State = new SnowShelterState();
            State.GUID = Reader.GetString();
            Vector3 Position = Reader.GetVector3();
            Quaternion Rotation = Reader.GetQuaternion();
            State.Position = new float[] { Position.X, Position.Y, Position.Z };
            State.Rotation = new float[] { Rotation.X, Rotation.Y, Rotation.Z, Rotation.W };
            State.Condition = Reader.GetFloat();
            State.DailyDecay = Reader.GetFloat();
            State.BlizzardHourlyDecay = Reader.GetFloat();
            State.Sanitize();
            return State;
        }
    }

    // Who is inside is kept as PlayerData.m_CarSeat, like a seat in a car.
    public static class SnowShelterSync
    {
        private static float Now(Server ServerInstance)
        {
            return ServerInstance.m_Timeline != null ? ServerInstance.m_Timeline.m_ElapsedInGameHours : 0;
        }

        // Client -> server, a player has built a shelter
        public static void HandleBuilt(NetPeer Client, NetDataReader Reader, Server ServerInstance)
        {
            SnowShelterState State = SnowShelterState.Read(Reader);
            string SceneName = ServerInstance.GetPlayerDataByNetPeer(Client)?.m_Scene;
            DataStr.SceneData Scene = SceneName != null ? ServerInstance.m_ScenesData.GetSceneData(SceneName) : null;
            if (Scene == null || State.GUID == "") { return; }

            State.UpdatedAt = Now(ServerInstance);
            Scene.m_SnowShelters[State.GUID] = State;
            Logger.Log($"[SnowShelterSync] {State.GUID} built on {SceneName}");

            foreach (NetPeer Peer in GetPeersOnScene(ServerInstance, SceneName, Client))
            {
                Send(Peer, SceneName, State);
            }
        }

        // Client -> server, a player has repaired a shelter
        public static void HandleRepaired(NetPeer Client, NetDataReader Reader, Server ServerInstance)
        {
            string GUID = Reader.GetString();
            string SceneName = ServerInstance.GetPlayerDataByNetPeer(Client)?.m_Scene;
            DataStr.SceneData Scene = SceneName != null ? ServerInstance.m_ScenesData.GetSceneData(SceneName) : null;
            if (Scene == null || !Scene.m_SnowShelters.TryGetValue(GUID, out SnowShelterState State)) { return; }

            // It may have collapsed in the last moment of the repair
            if (!State.IsRuined())
            {
                State.Condition = 1;
                State.UpdatedAt = Now(ServerInstance);
            }

            foreach (NetPeer Peer in GetPeersOnScene(ServerInstance, SceneName, null))
            {
                Send(Peer, SceneName, State);
            }
        }

        // Client -> server, a player has dismantled a shelter
        public static void HandleRemoved(NetPeer Client, NetDataReader Reader, Server ServerInstance)
        {
            string GUID = Reader.GetString();
            string SceneName = ServerInstance.GetPlayerDataByNetPeer(Client)?.m_Scene;
            DataStr.SceneData Scene = SceneName != null ? ServerInstance.m_ScenesData.GetSceneData(SceneName) : null;
            if (Scene == null || !Scene.m_SnowShelters.Remove(GUID)) { return; }

            Logger.Log($"[SnowShelterSync] {GUID} dismantled on {SceneName}");

            foreach (NetPeer Peer in GetPeersOnScene(ServerInstance, SceneName, Client))
            {
                NetDataWriter Writer = new NetDataWriter();
                Writer.Put((int)Packet.Type.ClientSnowShelterRemoved);
                Writer.Put(GUID);
                Peer.Send(Writer, DeliveryMethod.ReliableOrdered);
            }
        }

        // A player has arrived on the scene
        public static void SendAll(Server ServerInstance, string SceneName, NetPeer Client)
        {
            DataStr.SceneData Scene = ServerInstance.m_ScenesData.GetSceneData(SceneName);
            if (Scene == null) { return; }

            bool SomebodySeesThem = GetPeersOnScene(ServerInstance, SceneName, Client).Count > 0;
            foreach (SnowShelterState State in Scene.m_SnowShelters.Values.ToList())
            {
                State.Age(Now(ServerInstance), false);
                // The game forgets long collapsed shelters when an area is loaded, never in front of a player.
                if (!SomebodySeesThem && State.IsRuined() && State.HoursRuined > SnowShelterState.c_HoursRuinedBeforeRemoval)
                {
                    Scene.m_SnowShelters.Remove(State.GUID);
                    continue;
                }
                Send(Client, SceneName, State);
            }
        }

        public static void UpdateEverySecond(Server ServerInstance)
        {
            bool IsBlizzard = ServerInstance.m_Rules.m_Weather
                && ServerInstance.m_Weather != null && ServerInstance.m_Weather.m_Config != null
                && ServerInstance.m_Weather.m_CurrentWeatherSetType == WeatherManager.WeatherType.Blizzard;

            foreach (KeyValuePair<string, DataStr.SceneData> Scene in ServerInstance.m_ScenesData.m_LoadedScenes.ToList())
            {
                foreach (SnowShelterState State in Scene.Value.m_SnowShelters.Values)
                {
                    State.Age(Now(ServerInstance), IsBlizzard);
                    if (!State.ShouldSend()) { continue; }

                    foreach (NetPeer Peer in GetPeersOnScene(ServerInstance, Scene.Key, null))
                    {
                        Send(Peer, Scene.Key, State);
                    }
                }
            }
        }

        // The scene is sent along, because a player may have started to load another one while this was on its way.
        private static void Send(NetPeer Client, string SceneName, SnowShelterState State)
        {
            NetDataWriter Writer = new NetDataWriter();
            Writer.Put((int)Packet.Type.ClientSnowShelterState);
            Writer.Put(SceneName);
            State.Write(Writer);
            Client.Send(Writer, DeliveryMethod.ReliableOrdered);
        }

        private static List<NetPeer> GetPeersOnScene(Server ServerInstance, string SceneName, NetPeer Except)
        {
            List<NetPeer> Peers = new List<NetPeer>();
            ServerInstance.m_Instance.GetConnectedPeers(Peers);
            return Peers.Where(Peer => Peer != null && Peer.Id != Except?.Id && ServerInstance.GetPlayerDataByNetPeer(Peer)?.m_Scene == SceneName).ToList();
        }
    }
}
