using LiteNetLib;
using LiteNetLib.Utils;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyCoopServer
{
    // State of one ice fishing hole. The server only stores it and passes it on, the game's own values are used as is.
    // A hole nobody has touched, or one that is frozen shut without a tip-up on it, has no entry.
    public class IceHoleState
    {
        public string GUID { get; set; } = "";
        public float Frozen { get; set; } = 1; // 0 is open, 1 is frozen shut
        public float MinutesSinceClearing { get; set; }
        public float UpdatedAt { get; set; } // In-game hours of the server

        // The rest is only used while a tip-up is standing in the hole
        public bool HasTipup { get; set; }
        public string TipupAsset { get; set; } = "";
        public string TipupData { get; set; } = "";
        public string BaitAsset { get; set; } = "";
        public string BaitData { get; set; } = "";
        public string LureAsset { get; set; } = "";
        public string LureData { get; set; } = "";

        // Next catch, rolled once by the player who placed the tip-up
        public float MinutesToCatch { get; set; }
        public float MaxTimeModifier { get; set; } = 1;
        public bool SnapLine { get; set; }
        public string FishAsset { get; set; } = "";
        public float FishMinWeight { get; set; } = 1;
        public float FishWeightScale { get; set; } = 1;
        public float FishHealthRoll { get; set; }
        public float FishWeightRoll { get; set; }

        public bool IsUntouched()
        {
            return !HasTipup && Frozen >= 1;
        }

        // The original RebornV1 can't load a scene file with Infinity or NaN in it.
        public void Sanitize()
        {
            Frozen = Math.Clamp(Finite(Frozen, 1), 0, 1);
            MinutesSinceClearing = Math.Max(0, Finite(MinutesSinceClearing, 0));
            UpdatedAt = Finite(UpdatedAt, 0);
            MinutesToCatch = Finite(MinutesToCatch, 0);
            MaxTimeModifier = Finite(MaxTimeModifier, 1);
            FishMinWeight = Finite(FishMinWeight, 1);
            FishWeightScale = Finite(FishWeightScale, 1);
            FishHealthRoll = Finite(FishHealthRoll, 1);
            FishWeightRoll = Finite(FishWeightRoll, 0);
        }

        private static float Finite(float Value, float Fallback)
        {
            return float.IsFinite(Value) ? Value : Fallback;
        }

        public void Write(NetDataWriter Writer)
        {
            Writer.Put(GUID ?? "");
            Writer.Put(Frozen);
            Writer.Put(MinutesSinceClearing);
            Writer.Put(HasTipup);
            if (!HasTipup) { return; }

            Writer.Put(TipupAsset ?? "");
            Writer.Put(TipupData ?? "");
            Writer.Put(BaitAsset ?? "");
            Writer.Put(BaitData ?? "");
            Writer.Put(LureAsset ?? "");
            Writer.Put(LureData ?? "");
            Writer.Put(MinutesToCatch);
            Writer.Put(MaxTimeModifier);
            Writer.Put(SnapLine);
            Writer.Put(FishAsset ?? "");
            Writer.Put(FishMinWeight);
            Writer.Put(FishWeightScale);
            Writer.Put(FishHealthRoll);
            Writer.Put(FishWeightRoll);
        }

        public static IceHoleState Read(NetDataReader Reader)
        {
            IceHoleState State = new IceHoleState();
            State.GUID = Reader.GetString();
            State.Frozen = Reader.GetFloat();
            State.MinutesSinceClearing = Reader.GetFloat();
            State.HasTipup = Reader.GetBool();
            if (State.HasTipup)
            {
                State.TipupAsset = Reader.GetString();
                State.TipupData = Reader.GetString();
                State.BaitAsset = Reader.GetString();
                State.BaitData = Reader.GetString();
                State.LureAsset = Reader.GetString();
                State.LureData = Reader.GetString();
                State.MinutesToCatch = Reader.GetFloat();
                State.MaxTimeModifier = Reader.GetFloat();
                State.SnapLine = Reader.GetBool();
                State.FishAsset = Reader.GetString();
                State.FishMinWeight = Reader.GetFloat();
                State.FishWeightScale = Reader.GetFloat();
                State.FishHealthRoll = Reader.GetFloat();
                State.FishWeightRoll = Reader.GetFloat();
            }
            State.Sanitize();
            return State;
        }
    }

    public static class IceFishingSync
    {
        // How the hole looks after some time without anyone near it. Same rules as IceFishingHole.UpdateFrozenState,
        // the game's own catch up after loading counts the time twice.
        public static void Freeze(ref float Frozen, ref float MinutesSinceClearing, float ElapsedMinutes, float MinutesBeforeFreezing, float PercentPerHour)
        {
            int Percent = (int)(Frozen * 100f);
            if (ElapsedMinutes <= 0 || Percent >= 100) { return; }

            float FreezingMinutes = ElapsedMinutes;
            if (Percent == 0)
            {
                float WaitLeft = Math.Max(0, MinutesBeforeFreezing - MinutesSinceClearing);
                MinutesSinceClearing += ElapsedMinutes;
                FreezingMinutes = Math.Max(0, ElapsedMinutes - WaitLeft);
            }
            Frozen = Math.Clamp(Frozen + FreezingMinutes / 60f * PercentPerHour / 100f, 0, 1);
        }

        public static void Store(Dictionary<string, IceHoleState> Holes, IceHoleState State, float Now)
        {
            State.UpdatedAt = Now;
            if (State.IsUntouched())
            {
                Holes.Remove(State.GUID);
            }
            else
            {
                Holes[State.GUID] = State;
            }
        }

        public static float GetElapsedHours(IceHoleState State, float Now)
        {
            return Math.Max(0, Now - State.UpdatedAt);
        }

        // Client -> server, a player is done with a hole
        public static void HandleState(NetPeer Client, NetDataReader Reader, Server ServerInstance)
        {
            DataStr.PlayerData Player = ServerInstance.GetPlayerDataByNetPeer(Client);
            if (Player == null) { return; }

            IceHoleState State = IceHoleState.Read(Reader);
            DataStr.SceneData Scene = ServerInstance.m_ScenesData.GetSceneData(Player.m_Scene);
            if (Scene == null || string.IsNullOrEmpty(State.GUID)) { return; }

            List<NetPeer> Others = GetOthersOnScene(ServerInstance, Client, Player.m_Scene);
            foreach (NetPeer Peer in Others)
            {
                if (ServerInstance.GetPlayerDataByNetPeer(Peer).m_InteractionGUID == State.GUID)
                {
                    Logger.Log($"[IceFishingSync] Ignored {State.GUID} from {Client.Id}, client {Peer.Id} is using it");
                    return;
                }
            }

            Store(Scene.m_IceHoles, State, ServerInstance.m_Timeline.m_ElapsedInGameHours);
            foreach (NetPeer Peer in Others)
            {
                Send(Peer, State, 0);
            }
        }

        public static void SendAll(Server ServerInstance, string SceneName, NetPeer Client)
        {
            DataStr.SceneData Scene = ServerInstance.m_ScenesData.GetSceneData(SceneName);
            if (Scene == null) { return; }

            foreach (IceHoleState State in Scene.m_IceHoles.Values.ToList())
            {
                Send(Client, State, GetElapsedHours(State, ServerInstance.m_Timeline.m_ElapsedInGameHours));
            }
        }

        private static void Send(NetPeer Client, IceHoleState State, float ElapsedHours)
        {
            NetDataWriter Writer = new NetDataWriter();
            Writer.Put((int)Packet.Type.ClientIceHoleState);
            State.Write(Writer);
            Writer.Put(ElapsedHours);
            Client.Send(Writer, DeliveryMethod.ReliableOrdered);
        }

        private static List<NetPeer> GetOthersOnScene(Server ServerInstance, NetPeer Client, string SceneName)
        {
            List<NetPeer> Peers = new List<NetPeer>();
            ServerInstance.m_Instance.GetConnectedPeers(Peers);
            return Peers.Where(Peer => Peer != null && Peer.Id != Client.Id && ServerInstance.GetPlayerDataByNetPeer(Peer)?.m_Scene == SceneName).ToList();
        }
    }
}
