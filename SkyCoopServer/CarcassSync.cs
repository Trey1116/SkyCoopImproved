using LiteNetLib;
using LiteNetLib.Utils;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace SkyCoopServer
{
    // Shared animal carcasses. The host keeps the list, the game's own BodyHarvest data is stored as text.
    // The approach (host-owned state, one uploader, one harvester at a time) follows the MIT licensed
    // work of slurpeestraw: https://github.com/slurpeestraw/SkyCoop, branch feature/corpse-lifecycle
    public class CarcassData
    {
        public string m_GUID = "";
        public string m_Prefab = "";
        public string m_State = ""; // Empty until the uploader reports what the carcass has on it
        public Vector3 m_Position = Vector3.Zero;
        public Quaternion m_Rotation = Quaternion.Identity;
        public float m_UpdatedAt = 0; // In-game hours of the server
        public bool m_IsWorld = false; // Part of the map, not an animal that died
        public bool m_Removed = false; // Only for map carcasses, so they don't come back with the scene

        // Not saved
        public int m_Uploader = -1;
        public DateTime m_PendingSince = DateTime.UtcNow;

        public bool IsPending()
        {
            return !m_Removed && string.IsNullOrEmpty(m_State);
        }

        public class SaveData
        {
            public string GUID { get; set; }
            public string Prefab { get; set; }
            public string State { get; set; }
            public DataStr.Vector3JSON Position { get; set; }
            public DataStr.QuaternionJSON Rotation { get; set; }
            public float UpdatedAt { get; set; }
            public bool IsWorld { get; set; }
            public bool Removed { get; set; }
        }

        public CarcassData() { }
        public CarcassData(SaveData Data)
        {
            m_GUID = Data.GUID ?? "";
            m_Prefab = Data.Prefab ?? "";
            m_State = Data.State ?? "";
            m_Position = Data.Position != null ? Data.Position.ToVector() : Vector3.Zero;
            m_Rotation = Data.Rotation != null ? Data.Rotation.ToQuaternion() : Quaternion.Identity;
            m_UpdatedAt = Data.UpdatedAt;
            m_IsWorld = Data.IsWorld;
            m_Removed = Data.Removed;
        }

        public SaveData Save()
        {
            SaveData Data = new SaveData();
            Data.GUID = m_GUID;
            Data.Prefab = m_Prefab;
            Data.State = m_State;
            Data.Position = new DataStr.Vector3JSON(m_Position.X, m_Position.Y, m_Position.Z);
            Data.Rotation = new DataStr.QuaternionJSON(m_Rotation.X, m_Rotation.Y, m_Rotation.Z, m_Rotation.W);
            Data.UpdatedAt = m_UpdatedAt;
            Data.IsWorld = m_IsWorld;
            Data.Removed = m_Removed;
            return Data;
        }
    }

    public struct CarcassMessage
    {
        public string GUID;
        public string Prefab;
        public string State;
        public Vector3 Position;
        public Quaternion Rotation;
        public bool IsWorld;
        public bool Final; // Client -> server: nothing left on it
        public bool IsUploader; // Server -> client: you have to report the state
        public float ElapsedHours; // Server -> client: how old the state is

        public void Write(NetDataWriter Writer)
        {
            Writer.Put(GUID ?? "");
            Writer.Put(Prefab ?? "");
            Writer.Put(State ?? "");
            Writer.Put(Position);
            Writer.Put(Rotation);
            Writer.Put(IsWorld);
            Writer.Put(Final);
            Writer.Put(IsUploader);
            Writer.Put(ElapsedHours);
        }

        public static CarcassMessage Read(NetDataReader Reader)
        {
            CarcassMessage Message = new CarcassMessage();
            Message.GUID = Reader.GetString();
            Message.Prefab = Reader.GetString();
            Message.State = Reader.GetString();
            Message.Position = Reader.GetVector3();
            Message.Rotation = Reader.GetQuaternion();
            Message.IsWorld = Reader.GetBool();
            Message.Final = Reader.GetBool();
            Message.IsUploader = Reader.GetBool();
            Message.ElapsedHours = Reader.GetFloat();
            return Message;
        }
    }

    public static class CarcassRules
    {
        public const double c_UploadTimeoutSeconds = 10;

        // Holder is the player who has the carcass open right now, or -1
        public static bool CanWrite(CarcassData Existing, int Sender, int Holder, bool IsWorld, bool Final)
        {
            if (Existing != null && Existing.m_Removed)
            {
                return false;
            }
            if (Holder == Sender)
            {
                return Existing != null || IsWorld;
            }
            if (Holder != -1)
            {
                return false;
            }
            if (Existing != null && Existing.IsPending() && Existing.m_Uploader == Sender)
            {
                return true;
            }
            // Rotted away on its own, nobody was harvesting it
            return Final && (Existing != null || IsWorld);
        }

        // Returns who should report the state, or -1 if there is nobody or nothing has to change
        public static int PickUploader(CarcassData Carcass, List<int> PlayersOnScene, DateTime Now)
        {
            if (!Carcass.IsPending() || PlayersOnScene.Count == 0)
            {
                return -1;
            }

            bool UploaderHere = PlayersOnScene.Contains(Carcass.m_Uploader);
            if (UploaderHere && (Now - Carcass.m_PendingSince).TotalSeconds < c_UploadTimeoutSeconds)
            {
                return -1;
            }

            List<int> Others = PlayersOnScene.Where(ID => ID != Carcass.m_Uploader).ToList();
            return Others.Count > 0 ? Others.Min() : Carcass.m_Uploader;
        }

        // The game ages a carcass by comparing its own clock with the one in the saved text.
        // Every player has own clock, so replace it with what it would be on this machine.
        public static string SetHoursPlayed(string StateJSON, float HoursPlayed)
        {
            string Value = Math.Max(0, HoursPlayed).ToString("R", CultureInfo.InvariantCulture);
            return Regex.Replace(StateJSON, "(\"m_HoursPlayed\"\\s*:\\s*)-?[0-9.eE+-]+", Match => Match.Groups[1].Value + Value);
        }
    }

    public static class CarcassSync
    {
        private static float Now(Server ServerInstance)
        {
            return ServerInstance.m_Timeline != null ? ServerInstance.m_Timeline.m_ElapsedInGameHours : 0;
        }

        private static int GetHolder(Server ServerInstance, string SceneName, string GUID)
        {
            foreach (DataStr.PlayerData Player in ServerInstance.m_PlayersData.GetPlayersOnScene(SceneName))
            {
                if (Player.m_InteractionGUID == GUID)
                {
                    return Player.m_PlayerID;
                }
            }
            return -1;
        }

        private static CarcassMessage ToMessage(Server ServerInstance, CarcassData Carcass, int Receiver)
        {
            CarcassMessage Message = new CarcassMessage();
            Message.GUID = Carcass.m_GUID;
            Message.Prefab = Carcass.m_Prefab;
            Message.State = Carcass.m_State;
            Message.Position = Carcass.m_Position;
            Message.Rotation = Carcass.m_Rotation;
            Message.IsWorld = Carcass.m_IsWorld;
            Message.IsUploader = Carcass.IsPending() && Carcass.m_Uploader == Receiver;
            Message.ElapsedHours = Math.Max(0, Now(ServerInstance) - Carcass.m_UpdatedAt);
            return Message;
        }

        private static void Send(Server ServerInstance, CarcassData Carcass, int Receiver)
        {
            NetPeer Peer = ServerInstance.GetClient(Receiver);
            if (Peer != null)
            {
                ServerSend.SendCarcassState(Peer, ToMessage(ServerInstance, Carcass, Receiver));
            }
        }

        private static void Broadcast(Server ServerInstance, string SceneName, CarcassData Carcass, int Except = -1)
        {
            foreach (DataStr.PlayerData Player in ServerInstance.m_PlayersData.GetPlayersOnScene(SceneName))
            {
                if (Player.m_PlayerID != Except)
                {
                    Send(ServerInstance, Carcass, Player.m_PlayerID);
                }
            }
        }

        private static void Remove(Server ServerInstance, DataStr.SceneData Scene, string GUID, bool IsWorld, int Except)
        {
            Scene.m_Carcasses.Remove(GUID);
            if (IsWorld)
            {
                CarcassData Tombstone = new CarcassData();
                Tombstone.m_GUID = GUID;
                Tombstone.m_IsWorld = true;
                Tombstone.m_Removed = true;
                Scene.m_Carcasses[GUID] = Tombstone;
            }

            foreach (DataStr.PlayerData Player in ServerInstance.m_PlayersData.GetPlayersOnScene(Scene.m_SceneName))
            {
                NetPeer Peer = ServerInstance.GetClient(Player.m_PlayerID);
                if (Peer != null && Player.m_PlayerID != Except)
                {
                    ServerSend.SendCarcassRemoved(Peer, GUID);
                }
            }
        }

        public static void OnAnimalDied(Server ServerInstance, DataStr.SceneData Scene, string GUID, string Prefab, Vector3 Position, Quaternion Rotation, int Owner)
        {
            CarcassData Carcass = new CarcassData();
            Carcass.m_GUID = GUID;
            Carcass.m_Prefab = Prefab;
            Carcass.m_Position = Position;
            Carcass.m_Rotation = Rotation;
            Carcass.m_UpdatedAt = Now(ServerInstance);
            Carcass.m_Uploader = Owner;
            Scene.m_Carcasses[GUID] = Carcass;

            Broadcast(ServerInstance, Scene.m_SceneName, Carcass);
        }

        public static void SendAll(Server ServerInstance, string SceneName, NetPeer Client)
        {
            DataStr.SceneData Scene = ServerInstance.m_ScenesData.GetSceneData(SceneName);
            if (Scene == null)
            {
                return;
            }

            foreach (CarcassData Carcass in Scene.m_Carcasses.Values.ToList())
            {
                if (Carcass.m_Removed)
                {
                    ServerSend.SendCarcassRemoved(Client, Carcass.m_GUID);
                    continue;
                }

                AssignUploader(ServerInstance, SceneName, Carcass);
                ServerSend.SendCarcassState(Client, ToMessage(ServerInstance, Carcass, Client.Id));
            }
        }

        private static bool AssignUploader(Server ServerInstance, string SceneName, CarcassData Carcass)
        {
            if (!Carcass.IsPending())
            {
                return false;
            }
            List<int> Players = ServerInstance.m_PlayersData.GetPlayersOnScene(SceneName).Select(Player => Player.m_PlayerID).ToList();
            int Uploader = CarcassRules.PickUploader(Carcass, Players, DateTime.UtcNow);
            if (Uploader == -1)
            {
                return false;
            }
            Carcass.m_Uploader = Uploader;
            Carcass.m_PendingSince = DateTime.UtcNow;
            return true;
        }

        public static void UpdateEverySecond(Server ServerInstance, DataStr.SceneData Scene)
        {
            foreach (CarcassData Carcass in Scene.m_Carcasses.Values.ToList())
            {
                if (AssignUploader(ServerInstance, Scene.m_SceneName, Carcass))
                {
                    Send(ServerInstance, Carcass, Carcass.m_Uploader);
                }
            }
        }

        public static void ClientCarcassState(NetPeer Client, NetDataReader Reader, Server ServerInstance)
        {
            CarcassMessage Message = CarcassMessage.Read(Reader);
            DataStr.PlayerData Player = ServerInstance.GetPlayerDataByNetPeer(Client);
            DataStr.SceneData Scene = Player != null ? ServerInstance.m_ScenesData.GetSceneData(Player.m_Scene) : null;
            if (Scene == null || string.IsNullOrEmpty(Message.GUID) || string.IsNullOrEmpty(Message.State))
            {
                return;
            }

            CarcassData Carcass = null;
            Scene.m_Carcasses.TryGetValue(Message.GUID, out Carcass);
            int Holder = GetHolder(ServerInstance, Scene.m_SceneName, Message.GUID);

            if (!CarcassRules.CanWrite(Carcass, Client.Id, Holder, Message.IsWorld, Message.Final))
            {
                Logger.Log(ConsoleColor.Yellow, $"[CarcassSync] Rejected state of {Message.GUID} from Client {Client.Id}, used by {Holder}");
                // Put them back in line with everyone else
                if (Carcass != null && !Carcass.m_Removed)
                {
                    if (!Carcass.IsPending())
                    {
                        ServerSend.SendCarcassState(Client, ToMessage(ServerInstance, Carcass, Client.Id));
                    }
                }
                else if (Carcass != null || !Message.IsWorld)
                {
                    ServerSend.SendCarcassRemoved(Client, Message.GUID);
                }
                return;
            }

            bool IsWorld = Carcass != null ? Carcass.m_IsWorld : true;

            if (Message.Final)
            {
                Logger.Log($"[CarcassSync] {Message.GUID} has nothing left");
                Remove(ServerInstance, Scene, Message.GUID, IsWorld, Client.Id);
                return;
            }

            if (Carcass == null)
            {
                Carcass = new CarcassData();
                Carcass.m_GUID = Message.GUID;
                Carcass.m_IsWorld = true;
                Scene.m_Carcasses[Message.GUID] = Carcass;
            }
            if (!string.IsNullOrEmpty(Message.Prefab) && string.IsNullOrEmpty(Carcass.m_Prefab))
            {
                Carcass.m_Prefab = Message.Prefab;
            }
            Carcass.m_State = Message.State;
            Carcass.m_Position = Message.Position;
            Carcass.m_Rotation = Message.Rotation;
            Carcass.m_UpdatedAt = Now(ServerInstance);

            Broadcast(ServerInstance, Scene.m_SceneName, Carcass, Client.Id);
        }

        // Picked up whole, or quartered
        public static void ClientCarcassRemove(NetPeer Client, NetDataReader Reader, Server ServerInstance)
        {
            string GUID = Reader.GetString();
            bool IsWorld = Reader.GetBool();
            DataStr.PlayerData Player = ServerInstance.GetPlayerDataByNetPeer(Client);
            DataStr.SceneData Scene = Player != null ? ServerInstance.m_ScenesData.GetSceneData(Player.m_Scene) : null;
            if (Scene == null || string.IsNullOrEmpty(GUID))
            {
                return;
            }

            // Killed in hands, there never was a carcass on the ground
            if (Scene.m_Animals.TryGetValue(GUID, out DataStr.AnimalEntity Animal))
            {
                if (Animal.m_Owner == Client.Id)
                {
                    Animal.m_Health = 0;
                    Animal.Death(ServerInstance, Scene, false);
                }
                else
                {
                    Logger.Log(ConsoleColor.Yellow, $"[CarcassSync] Rejected kill of {GUID} from Client {Client.Id}, owned by {Animal.m_Owner}");
                }
                return;
            }

            CarcassData Carcass = null;
            Scene.m_Carcasses.TryGetValue(GUID, out Carcass);
            bool Known = Carcass != null ? !Carcass.m_Removed : IsWorld;
            int Holder = GetHolder(ServerInstance, Scene.m_SceneName, GUID);
            // Death was reported before they told us it happened in their hands
            bool KilledInHands = Holder == -1 && Carcass != null && Carcass.IsPending() && Carcass.m_Uploader == Client.Id;

            if (!Known || (Holder != Client.Id && !KilledInHands))
            {
                Logger.Log(ConsoleColor.Yellow, $"[CarcassSync] Rejected remove of {GUID} from Client {Client.Id}");
                return;
            }

            ServerInstance.m_PlayersData.SetPlayerInteractionGUID(Player, "");
            Logger.Log($"[CarcassSync] {GUID} taken by Client {Client.Id}");
            Remove(ServerInstance, Scene, GUID, Carcass != null ? Carcass.m_IsWorld : true, Client.Id);
        }
    }
}
