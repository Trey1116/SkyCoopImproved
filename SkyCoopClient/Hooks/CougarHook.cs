using Il2Cpp;
using Il2CppTLD.AI;
using LiteNetLib.Utils;
using SkyCoop;
using SkyCoopServer;
using UnityEngine;

namespace SkyCoopClient
{
    // The server decides when a cougar moves into a region and how big its territory is, see CougarSync.
    // Here the game's own CougarManager only shows that: tracks and scratches, sounds, and the mark on the map.
    // The cougar itself is a synced animal like any other, see AnimalsManager.
    public static class CougarHook
    {
        private static readonly Dictionary<string, int> s_Levels = new Dictionary<string, int>();
        private static readonly HashSet<string> s_JustArrived = new HashSet<string>();
        private static Client? s_AnsweredFor = null; // Connection on which we told the server whether we have the cougar

        // What the zones of the loaded scene are set to now
        private static string s_AppliedRegion = "";
        private static int s_AppliedLevel = -1;
        private static int s_AppliedZones = 0;

        public static void OnSceneUnload()
        {
            s_AppliedLevel = -1;
        }

        public static void HandleThreat(NetDataReader Reader)
        {
            bool IsFirst = s_AnsweredFor != ModMain.Client;
            if (IsFirst)
            {
                s_Levels.Clear();
                s_JustArrived.Clear();
            }

            int Count = Reader.GetInt();
            for (int i = 0; i < Count; i++)
            {
                string Region = Reader.GetString();
                int Level = Reader.GetInt();

                s_Levels.TryGetValue(Region, out int OldLevel);
                s_Levels[Region] = Level;
                if (Level == 0)
                {
                    s_JustArrived.Remove(Region);
                }
                else if (OldLevel == 0 && !IsFirst)
                {
                    s_JustArrived.Add(Region);
                }
            }

            if (IsFirst)
            {
                s_AnsweredFor = ModMain.Client;
                ClientSend.SendCougarSupport(AssetManager.GetAssetFromGame<GameObject>("WILDLIFE_CougarA") != null);
            }
        }

        private static void UpdateZones(CougarManager Manager)
        {
            string Region = CougarSync.GetRegion(ModMain.GetCurrentSceneName());
            if (Region == null)
            {
                return;
            }
            s_Levels.TryGetValue(Region, out int Level);

            // The zones are in a scene of the DLC that is loaded on its own, so they can come later than the region
            int Zones = CougarManager.s_SceneTerritoryZones.Count;
            if (Zones == 0)
            {
                return;
            }
            if (Region != s_AppliedRegion || Level != s_AppliedLevel || Zones != s_AppliedZones)
            {
                s_AppliedRegion = Region;
                s_AppliedLevel = Level;
                s_AppliedZones = Zones;
                SkyCoop.Logger.Log($"[CougarHook] {Region} threat level {Level}, {Zones} zones");
                Manager.MaybeUpdateSceneTerritoryZoneVolumes(Level);
            }
            if (s_JustArrived.Remove(Region))
            {
                HUDMessage.AddMessage("A cougar has moved into this region", true, true);
            }
        }

        private static bool IsActor(AiCougar Cougar)
        {
            Comps.BaseAiHook Hook = Cougar.GetComponent<Comps.BaseAiHook>();
            return Hook && Hook.m_IsActor;
        }

        [HarmonyLib.HarmonyPatch(typeof(CougarManager), "Update")]
        private static class CougarManager_Update
        {
            private static bool Prefix(CougarManager __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                __instance.IsEnabled = true; // Off in worlds that the game thinks were made without cougars
                if (GameManager.m_IsPaused || Minimalizer.s_LoadingFlag || SaveGameSystem.IsRestoreInProgress())
                {
                    return false;
                }

                Weather Weather = GameManager.GetWeatherComponent();
                if (!Weather)
                {
                    return false;
                }
                if (Weather.IsIndoorEnvironment())
                {
                    return true; // Only plays the growl of a cougar that was close when the player went in
                }
                // The rest of Update is the game's own schedule, all we need from it is the name of the region
                __instance.MaybeGetCurrentTerritory(null);
                UpdateZones(__instance);
                return false;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(CougarTerritoryZoneTrigger), "Start")]
        private static class CougarTerritoryZoneTrigger_Start
        {
            private static void Prefix()
            {
                if (!ModMain.IsMultiplayer()) { return; }

                // Zones only sign up if cougars are on at this moment
                CougarManager Manager = GameManager.GetCougarManager();
                if (Manager)
                {
                    Manager.IsEnabled = true;
                }
            }
        }

        // A random carcass in the territory. Every player would roll their own.
        [HarmonyLib.HarmonyPatch(typeof(CougarTerritoryZoneTrigger), "MaybePlaceCarcass")]
        private static class CougarTerritoryZoneTrigger_MaybePlaceCarcass
        {
            private static bool Prefix()
            {
                return !ModMain.IsMultiplayer();
            }
        }

        // Switches the game's other spawn regions around the territory, in multiplayer the server runs those
        [HarmonyLib.HarmonyPatch(typeof(SpawnRegionManager), "MaybeEnableSpawnRegionsInRange")]
        private static class SpawnRegionManager_MaybeEnableSpawnRegionsInRange
        {
            private static bool Prefix()
            {
                return !ModMain.IsMultiplayer();
            }
        }

        // After a fight with a cougar, or a shot that just missed it
        [HarmonyLib.HarmonyPatch(typeof(CougarManager), "MaybeIncreaseThreatLevel")]
        private static class CougarManager_MaybeIncreaseThreatLevel
        {
            private static bool Prefix(CougarManager __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                ClientSend.SendCougarProvoked(__instance.m_ThreatIncreaseCooldownMinutes);
                return false;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(AiCougar), "SetWillDoPassingAttack")]
        private static class AiCougar_SetWillDoPassingAttack
        {
            private static bool Prefix(AiCougar __instance)
            {
                if (!ModMain.IsMultiplayer() || !IsActor(__instance)) { return true; }

                // Run by the other player's game, here it must not go for us
                CougarManager Manager = GameManager.GetCougarManager();
                if (Manager)
                {
                    ClientSend.SendCougarProvoked(Manager.m_ThreatIncreaseCooldownMinutes);
                }
                return false;
            }
        }

        // The attack is on the player whose game runs the cougar, everybody else only sees the swipe
        [HarmonyLib.HarmonyPatch(typeof(AiCougar), "EnterPassingAttack")]
        private static class AiCougar_EnterPassingAttack
        {
            private static bool Prefix(AiCougar __instance)
            {
                if (!ModMain.IsMultiplayer() || !IsActor(__instance)) { return true; }

                if (__instance.m_Animator)
                {
                    __instance.m_Animator.SetTrigger(__instance.m_AnimParameter_Trigger_PassingAttack);
                }
                return false;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(AiCougar), "OnAnimationEvent_OnPassingAttackChomp")]
        private static class AiCougar_OnAnimationEvent_OnPassingAttackChomp
        {
            private static bool Prefix(AiCougar __instance)
            {
                return !ModMain.IsMultiplayer() || !IsActor(__instance);
            }
        }
    }
}
