using LiteNetLib;
using LiteNetLib.Utils;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyCoopServer
{
    // Cougars. In the game every player has a CougarManager of their own that decides when a cougar moves into a region
    // and how much of the region it claims. Here the server decides once for everybody, by the same rules and numbers.
    // The cougars themselves are ordinary synced animals, this only opens and closes their spawn regions.
    public class CougarSync
    {
        public const int c_MaxThreatLevel = 3;

        // The game's COUGARSETTINGS assets
        public class Settings
        {
            public float ArrivalMinimumDays;
            public float ArrivalGuaranteedDays;
            public float ArrivalChancePerDay;
            public float ThreatCooldownDays;
            public float RespawnCooldownDays;

            public Settings(float arrivalMinimumDays, float arrivalGuaranteedDays, float arrivalChancePerDay, float threatCooldownDays, float respawnCooldownDays)
            {
                ArrivalMinimumDays = arrivalMinimumDays;
                ArrivalGuaranteedDays = arrivalGuaranteedDays;
                ArrivalChancePerDay = arrivalChancePerDay;
                ThreatCooldownDays = threatCooldownDays;
                RespawnCooldownDays = respawnCooldownDays;
            }
        }

        private static readonly Settings s_Voyageur = new Settings(30, 33, 50, 5, 20);
        private static readonly Settings s_Stalker = new Settings(20, 23, 50, 5, 15);
        private static readonly Settings s_Interloper = new Settings(10, 12, 50, 5, 10);
        private static readonly Settings s_Misery = new Settings(5, 7, 50, 5, 10);

        // Null if the game has no cougars on this difficulty
        public static Settings GetSettings(string ExperienceMode)
        {
            switch (ExperienceMode)
            {
                case "Pilgrim":
                    return null;
                case "Voyageur":
                    return s_Voyageur;
                case "Interloper":
                    return s_Interloper;
                case "Misery":
                    return s_Misery;
                default:
                    return s_Stalker;
            }
        }

        // Spawn regions of the cougars, in the order of CougarTerritoryZoneTrigger.m_ThreatLevel (1, 2, 3).
        // A zone is open from its level up, so at level 3 a region has three of them.
        private static readonly Dictionary<string, string[]> s_Zones = new Dictionary<string, string[]>()
        {
            { "AirfieldRegion", new string[] { "28422da8-9ca5-4032-a2b7-4415bfcf2501", "9d7d2b37-e9e1-48fe-b3fc-79ff80520637", "9f1e449b-4625-4db9-9acd-8bbe31d6a9fc" } },
            { "AshCanyonRegion", new string[] { "62762933-8eb6-4864-af4f-9c0974aa4da1", "29bb53a1-87bd-494a-80a6-ba5f54fd308d", "b5b25a42-c597-4473-86fc-7f1b84f7a76a" } },
            { "BlackrockRegion", new string[] { "8ae66d20-56c1-439b-a0f9-a1b2e79fe03c", "e8c88b6b-63a1-4d52-bddd-3f33dda5e0bc", "6d4653e0-64d7-4485-8228-87c15b98445a" } },
            { "CanneryRegion", new string[] { "35ab906f-f069-43aa-9841-f4465b2e6be8", "e61c2cff-95ea-4d7d-85c9-2f6b4afda218", "62c09733-b5c6-4585-8365-b0725dfea28c" } },
            { "CrashMountainRegion", new string[] { "4768e113-73eb-4cac-8b04-cc9572c84ca1", "e16c80f4-fe30-4113-8ac3-c4a649cac708", "d965398b-fb35-4fa0-91c6-4eb4df529cd1" } },
            { "LakeRegion", new string[] { "7e3026f8-5c0b-453e-b4d1-9d63d116201b", "c1ae0334-4da6-4cfd-b79c-d5ef919b4a9a", "b825c344-ee0e-4dfe-9362-d0fb26ffa26b" } },
            { "MountainPassRegion", new string[] { "3cf99ad9-bb30-4826-852c-e1f416e4c592", "89ff78e2-8c27-493c-a493-66b40d839235", "5a51594c-3eef-43b4-a949-f3a6d54f2f79" } },
            { "MountainTownRegion", new string[] { "cc5d6de5-6a76-487b-84fb-0bae16bf2674", "88c45f98-78d1-4bd7-9f1e-e532b6a0cf97", "96fc1836-b626-4e8a-86a4-2e4a62cb0fb1" } },
            { "RiverValleyRegion", new string[] { "181a3b67-e7ca-41fc-bef0-58acd4115c66", "f413f5ba-978e-403a-9e4a-04dbe5b0f800", "864903bc-b525-4fd7-b73d-c29cb74d5776" } },
            { "RuralRegion", new string[] { "df9aca71-9cf8-4505-afcf-92ac1cbaae35", "9a3cf8ae-e2aa-4f62-8b14-991b940b00da", "a46a612a-c2a2-4065-86bb-fc638e2a7adc" } },
        };

        private static readonly Dictionary<string, (string Region, int Level)> s_ZoneByGUID = s_Zones
            .SelectMany(Region => Region.Value.Select((GUID, Index) => (GUID, Region.Key, Level: Index + 1)))
            .ToDictionary(Zone => Zone.GUID, Zone => (Zone.Key, Zone.Level));

        public enum TerritoryState
        {
            Waiting, // Too early, or the daily roll hasn't worked out yet
            Arriving, // Moves in as soon as nobody is around to see it appear
            Arrived,
        }

        public class Territory
        {
            public int State { get; set; }
            public int ThreatLevel { get; set; }
            public float NextCheckDay { get; set; }
            public float ThreatCooldownDay { get; set; }
        }

        public class SaveData
        {
            public float StartHours { get; set; } // Days are counted from here
            public float NextThreatIncreaseHours { get; set; }
            public Dictionary<string, Territory> Territories { get; set; }
        }

        private readonly Server m_ServerInstance;
        private readonly Random m_RNG = new Random(Guid.NewGuid().GetHashCode());
        private SaveData m_Data;
        private string m_LastSentLevels = "";

        // Data is null for a new world and for a world saved by a build without cougars. In an old world
        // the days are counted from now, so that nobody gets a cougar the moment they update. The game does the same.
        public CougarSync(Server ServerInstance, SaveData Data = null)
        {
            m_ServerInstance = ServerInstance;
            m_Data = Data ?? new SaveData() { StartHours = Now() };
            if (m_Data.Territories == null)
            {
                m_Data.Territories = new Dictionary<string, Territory>();
            }
        }

        public SaveData Save()
        {
            return m_Data;
        }

        private float Now()
        {
            return m_ServerInstance.m_Timeline != null ? m_ServerInstance.m_Timeline.m_ElapsedInGameHours : 0;
        }

        private float GetDay()
        {
            return (Now() - m_Data.StartHours) / 24f;
        }

        // Scene names can have a suffix, regions don't. Null if cougars never come here.
        public static string GetRegion(string SceneName)
        {
            string Region = SceneName == null ? "" : SceneName.Split('_')[0];
            return s_Zones.ContainsKey(Region) ? Region : null;
        }

        public static bool IsKnownZone(string SpawnerGUID)
        {
            return SpawnerGUID != null && s_ZoneByGUID.ContainsKey(SpawnerGUID);
        }

        private Settings GetActiveSettings()
        {
            if (!m_ServerInstance.m_Config.m_Cougars)
            {
                return null;
            }
            return GetSettings(m_ServerInstance.m_Config.m_ExperienceMode);
        }

        // Cougars belong to the Tales from the Far Territory DLC. A player without it can't see them,
        // so they stay out of the region that player is in, also while the player is inside a building there.
        private bool IsBlocked(string Region)
        {
            return m_ServerInstance.m_PlayersData.m_Players.Any(Player => Player != null && Player.m_CantLoadCougars && Player.m_LastRegion == Region);
        }

        // Buildings and caves don't tell which region they are in, so remember the last place outside
        public static void OnSceneChanged(DataStr.PlayerData Player)
        {
            string Name = Player.m_Scene == null ? "" : Player.m_Scene.Split('_')[0];
            if (Name.EndsWith("Region") || Name.Contains("TransitionZone"))
            {
                Player.m_LastRegion = Name;
            }
        }

        // 0 means no cougar
        public int GetThreatLevel(string Region)
        {
            if (Region == null || GetActiveSettings() == null || IsBlocked(Region) || !m_Data.Territories.TryGetValue(Region, out Territory Territory))
            {
                return 0;
            }
            return Territory.State == (int)TerritoryState.Arrived ? Territory.ThreatLevel : 0;
        }

        public bool IsZoneOpen(string SpawnerGUID)
        {
            return IsKnownZone(SpawnerGUID) && s_ZoneByGUID[SpawnerGUID].Level <= GetThreatLevel(s_ZoneByGUID[SpawnerGUID].Region);
        }

        public void UpdateEverySecond()
        {
            Settings Settings = GetActiveSettings();
            if (Settings != null)
            {
                foreach (string Region in s_Zones.Keys)
                {
                    if (!IsBlocked(Region))
                    {
                        UpdateTerritory(Region, Settings);
                    }
                }
            }
            foreach (DataStr.SceneData Scene in m_ServerInstance.m_ScenesData.m_LoadedScenes.Values)
            {
                UpdateZones(Scene);
            }

            string Levels = string.Join(",", s_Zones.Keys.Select(GetThreatLevel));
            if (Levels != m_LastSentLevels)
            {
                m_LastSentLevels = Levels;
                List<NetPeer> Peers = new List<NetPeer>();
                m_ServerInstance.m_Instance.GetConnectedPeers(Peers);
                foreach (NetPeer Peer in Peers)
                {
                    SendLevels(Peer);
                }
            }
        }

        // Same rules as CougarManager.UpdateWaitingForArrival and UpdateHasArrived
        private void UpdateTerritory(string Region, Settings Settings)
        {
            if (!m_Data.Territories.TryGetValue(Region, out Territory Territory))
            {
                Territory = new Territory();
                m_Data.Territories.Add(Region, Territory);
            }

            float Day = GetDay();
            switch ((TerritoryState)Territory.State)
            {
                case TerritoryState.Waiting:
                    if (Day < Settings.ArrivalMinimumDays || Day < Territory.NextCheckDay || GetPositions(Region).Count == 0)
                    {
                        return;
                    }
                    if (Day >= Settings.ArrivalGuaranteedDays || m_RNG.NextDouble() * 100 < Settings.ArrivalChancePerDay)
                    {
                        Territory.State = (int)TerritoryState.Arriving;
                        Logger.Log(ConsoleColor.Yellow, $"[CougarSync] Day {Day:0.0}, a cougar is on its way to {Region}");
                    }
                    else
                    {
                        Territory.NextCheckDay = Day + 1;
                    }
                    break;

                case TerritoryState.Arriving:
                    // The game waits for the player to go through a door or to sleep. With several players somebody may
                    // always be outside, so it is enough if nobody is close to where it will live.
                    if (!IsSomebodyNear(Region, s_Zones[Region][0]))
                    {
                        Territory.State = (int)TerritoryState.Arrived;
                        SetThreatLevel(Region, Territory, 1, Settings);
                    }
                    break;

                case TerritoryState.Arrived:
                    if (Territory.ThreatLevel > 1 && Day > Territory.ThreatCooldownDay)
                    {
                        SetThreatLevel(Region, Territory, Territory.ThreatLevel - 1, Settings);
                    }
                    break;
            }
        }

        private void SetThreatLevel(string Region, Territory Territory, int Level, Settings Settings)
        {
            Territory.ThreatLevel = Math.Clamp(Level, 1, c_MaxThreatLevel);
            Territory.ThreatCooldownDay = GetDay() + Settings.ThreatCooldownDays;
            Logger.Log(ConsoleColor.Yellow, $"[CougarSync] Day {GetDay():0.0}, threat level of {Region} is {Territory.ThreatLevel}");
        }

        private void UpdateZones(DataStr.SceneData Scene)
        {
            string Region = GetRegion(Scene.m_SceneName);
            if (Region == null)
            {
                return;
            }

            foreach (string GUID in s_Zones[Region])
            {
                if (!Scene.m_AnimalSpawners.TryGetValue(GUID, out DataStr.SpawnRegionInstance Spawner))
                {
                    continue;
                }

                if (IsZoneOpen(GUID))
                {
                    if (!Spawner.m_Active && !Spawner.IsPlayerNear(GetPositions(Scene.m_SceneName))) // Never appears next to somebody
                    {
                        Spawner.m_Active = true;
                    }
                    continue;
                }

                Spawner.m_Active = false;
                foreach (DataStr.AnimalEntity Animal in Scene.m_Animals.Values.ToArray())
                {
                    // One that is next to a player leaves later, once they lose sight of each other
                    if (Animal.m_SpawnerGUID == GUID && !Animal.m_Summoned && !Animal.m_Active)
                    {
                        Scene.m_Animals.Remove(Animal.m_GUID);
                        Spawner.m_Spawned--;
                        Logger.Log(ConsoleColor.Yellow, $"[CougarSync] {Animal.m_GUID} left {Region}");
                    }
                }
            }
        }

        private List<System.Numerics.Vector3> GetPositions(string SceneName)
        {
            return m_ServerInstance.m_PlayersData.m_Players
                .Where(Player => Player != null && Player.m_GamePlayState == DataStr.PlayerData.GamePlayState.Alive
                    && (Player.m_Scene == SceneName || GetRegion(Player.m_Scene) == SceneName))
                .Select(Player => Player.m_Position).ToList();
        }

        private bool IsSomebodyNear(string Region, string SpawnerGUID)
        {
            List<System.Numerics.Vector3> Positions = GetPositions(Region);
            return Positions.Count > 0
                && m_ServerInstance.m_Rules.m_SpawnRegionBySceneByGUID.TryGetValue(Region, out Dictionary<string, DataStr.SpawnRegionData> Spawners)
                && Spawners.TryGetValue(SpawnerGUID, out DataStr.SpawnRegionData Spawner)
                && new DataStr.SpawnRegionInstance() { m_Data = Spawner }.IsPlayerNear(Positions);
        }

        public void SendLevels(NetPeer Client)
        {
            NetDataWriter Writer = new NetDataWriter();
            Writer.Put((int)Packet.Type.ServerCougarThreat);
            Writer.Put(s_Zones.Count);
            foreach (string Region in s_Zones.Keys)
            {
                Writer.Put(Region);
                Writer.Put(GetThreatLevel(Region));
            }
            Client.Send(Writer, DeliveryMethod.ReliableOrdered);
        }

        // Client -> server, answer to the first levels a player gets
        public static void HandleSupport(NetPeer Client, NetDataReader Reader, Server ServerInstance)
        {
            bool CanLoad = Reader.GetBool();
            DataStr.PlayerData Player = ServerInstance.GetPlayerDataByNetPeer(Client);
            if (Player == null) { return; }

            Player.m_CantLoadCougars = !CanLoad;
            if (!CanLoad)
            {
                Logger.Log(ConsoleColor.Yellow, $"[CougarSync] {Player.m_PlayerName} doesn't have the DLC with the cougar, no cougars in the region they are in");
            }
        }

        // Client -> server, a player fought a cougar or shot past it. Same as CougarManager.MaybeIncreaseThreatLevel.
        public static void HandleProvoked(NetPeer Client, NetDataReader Reader, Server ServerInstance)
        {
            float CooldownMinutes = Reader.GetFloat();
            ServerInstance.m_Cougars.OnProvoked(GetRegion(ServerInstance.GetPlayerDataByNetPeer(Client)?.m_Scene), CooldownMinutes);
        }

        public void OnProvoked(string Region, float CooldownMinutes)
        {
            int Level = GetThreatLevel(Region);
            if (Level == 0 || Now() < m_Data.NextThreatIncreaseHours)
            {
                return;
            }
            m_Data.NextThreatIncreaseHours = Now() + (float.IsFinite(CooldownMinutes) ? Math.Clamp(CooldownMinutes, 0, 24 * 60) / 60f : 0);
            if (Level < c_MaxThreatLevel)
            {
                SetThreatLevel(Region, m_Data.Territories[Region], Level + 1, GetActiveSettings());
            }
        }
    }
}
