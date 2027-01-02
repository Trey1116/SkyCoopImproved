using LiteNetLib;
using LiteNetLib.Utils;
using System;
using System.Collections.Generic;

namespace SkyCoopServer
{
    // A player waited for food on a fire. Only that fire burns down and only the food on it cooks, the clock stays.
    public class CookingSkipData
    {
        public const int c_MaxGears = 16;

        public class Gear
        {
            public string GUID = "";
            public string CookingResult = "";
            // Cook up to here and no further, so two players waiting for the same food can't burn it.
            public float CookedAtHours = 0;
        }

        public string FireGUID = "";
        public float Hours = 0;
        public List<Gear> Gears = new List<Gear>();

        public void Write(NetDataWriter Writer)
        {
            int Count = Math.Min(Gears.Count, c_MaxGears);
            Writer.Put(FireGUID);
            Writer.Put(Hours);
            Writer.Put(Count);
            for (int i = 0; i < Count; i++)
            {
                Writer.Put(Gears[i].GUID);
                Writer.Put(Gears[i].CookingResult);
                Writer.Put(Gears[i].CookedAtHours);
            }
        }

        public static CookingSkipData Read(NetDataReader Reader)
        {
            CookingSkipData Skip = new CookingSkipData();
            Skip.FireGUID = Reader.GetString();
            Skip.Hours = Reader.GetFloat();
            int Count = Math.Min(Reader.GetInt(), c_MaxGears);
            for (int i = 0; i < Count; i++)
            {
                Gear Gear = new Gear();
                Gear.GUID = Reader.GetString();
                Gear.CookingResult = Reader.GetString();
                Gear.CookedAtHours = Reader.GetFloat();
                Skip.Gears.Add(Gear);
            }
            return Skip;
        }
    }

    public static class CookingSkipSync
    {
        public static void HandleSkip(NetPeer Client, NetDataReader Reader, Server ServerInstance)
        {
            DataStr.PlayerData Player = ServerInstance.GetPlayerDataByNetPeer(Client);
            if (Player == null) { return; }

            CookingSkipData Skip = CookingSkipData.Read(Reader);
            DataStr.SceneData Scene = ServerInstance.m_ScenesData.GetSceneData(Player.m_Scene);
            if (Scene != null)
            {
                Apply(Scene, Skip, ServerInstance);
            }
        }

        // Returns the hours that the fire really burned.
        public static float Apply(DataStr.SceneData Scene, CookingSkipData Skip, Server ServerInstance)
        {
            if (!float.IsFinite(Skip.Hours) || Skip.Hours <= 0 || !Scene.m_Fires.TryGetValue(Skip.FireGUID, out DataStr.FireSyncData Fire) || Fire.m_FireState != 6)
            {
                return 0;
            }

            float Hours = Math.Min(Skip.Hours, Fire.RemaningTime() / 3600f);
            float Burned = 0;
            foreach (CookingSkipData.Gear Gear in Skip.Gears)
            {
                if (!float.IsFinite(Gear.CookedAtHours)
                    || !Fire.m_CookingSlots.Exists(Slot => Slot.m_GearGUID == Gear.GUID)
                    || !Scene.m_Gears.TryGetValue(Gear.GUID, out DataStr.GearDataContainer Data)
                    // Melted or swapped in the meantime
                    || Data.m_Visual.m_CookingResult != Gear.CookingResult)
                {
                    continue;
                }

                float GearHours = Math.Min(Hours, Gear.CookedAtHours - Data.m_Visual.m_BeingCookedTime);
                if (GearHours > 0)
                {
                    ServerInstance.m_ScenesData.CookGear(Scene, Gear.GUID, GearHours);
                    Burned = Math.Max(Burned, GearHours);
                }
            }
            Fire.m_ElapsedOnTODSeconds += Burned * 3600f;
            return Burned;
        }
    }
}
