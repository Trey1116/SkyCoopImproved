using Il2Cpp;
using Il2CppTLD.PDID;
using SkyCoop;
using SkyCoopServer;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.AI;
using static Il2Cpp.PlayerVoice;
using static Il2Cpp.Utils;
using static SkyCoop.Comps;

namespace SkyCoopClient
{
    public static class AnimalsManager
    {        
        private static string s_PickUpRequestGUID = ""; // Stunned animal we asked the server about
        private static bool s_PickingUp = false;
        private static string s_HeldGUID = ""; // Set when we pick it up, cleared when it is released
        private static HashSet<string> s_Taken = new HashSet<string>(); // Killed in our hands, the server may not know it yet

        public static bool IsTaken(string GUID)
        {
            return s_Taken.Contains(GUID);
        }

        public static void OnSceneUnload()
        {
            s_PickUpRequestGUID = "";
            s_HeldGUID = "";
            s_Taken.Clear();
        }

        private static string GetHeldGUID(WildlifeItem Item)
        {
            if (!ModMain.IsMultiplayer())
            {
                return "";
            }
            Comps.BaseAiHook Hook = Item.GetComponent<Comps.BaseAiHook>();
            // The game may call the same methods for an animal that was shot, that one has to leave a carcass
            return Hook && !Hook.m_IsActor && Hook.m_GUID == s_HeldGUID ? Hook.m_GUID : "";
        }

        public static void OnReleased(string GUID)
        {
            if (s_HeldGUID == GUID)
            {
                s_HeldGUID = "";
            }
        }

        private static void OnReleased(WildlifeItem Item)
        {
            Comps.BaseAiHook Hook = Item.GetComponent<Comps.BaseAiHook>();
            if (Hook)
            {
                OnReleased(Hook.m_GUID);
            }
        }

        private static void ReportTaken(string GUID)
        {
            if (!string.IsNullOrEmpty(GUID) && s_Taken.Add(GUID))
            {
                SkyCoop.Logger.Log(ConsoleColor.Cyan, $"{GUID} killed in hands");
                ClientSend.SendCarcassRemove(GUID, false);
            }
        }

        // True if the answer was about a stunned animal
        public static bool HandleTryInteract(bool Result)
        {
            if (string.IsNullOrEmpty(s_PickUpRequestGUID))
            {
                return false;
            }
            string GUID = s_PickUpRequestGUID;
            s_PickUpRequestGUID = "";

            if (!Result)
            {
                HUDMessage.AddMessage("Couldn't grab it!", true, true);
                return true;
            }

            GameObject Obj = PdidTable.GetGameObject(GUID);
            BaseAiHook Hook = Obj ? Obj.GetComponent<BaseAiHook>() : null;
            // Could wake up while we were waiting for the answer
            if (Hook && !Hook.m_IsActor && Hook.m_Item && Hook.m_Ai && Hook.m_Ai.m_CurrentMode == AiMode.Stunned)
            {
                s_PickingUp = true;
                try
                {
                    s_HeldGUID = GUID;
                    Hook.m_Item.PickupWildlifeItem();
                }
                finally
                {
                    s_PickingUp = false;
                }
            }
            return true;
        }

        public static GameObject SpawnAnimal(string PrefabName, string GUID, string SpawnerGUID, Vector3 Position, Quaternion Rotation, int AiState, int PreviousState, bool IsActor)
        {
            GameObject Prefab = AssetManager.GetAssetFromGame<GameObject>(PrefabName);
            if (Prefab)
            {
                GameObject Obj = UnityEngine.Object.Instantiate(Prefab, Position, Rotation);
                if (Obj)
                {
                    ObjectGuid ObjGUID = Obj.GetComponent<ObjectGuid>();
                    if (ObjGUID == null)
                    {
                        ObjGUID = Obj.AddComponent<ObjectGuid>();
                    }
                    Comps.BaseAiHook Hook = Obj.AddComponent<Comps.BaseAiHook>();
                    Hook.m_GUID = GUID;
                    BaseAi Ai = Obj.GetComponent<BaseAi>();
                    WildlifeItem Item = Obj.GetComponent<WildlifeItem>();
                    if (Ai)
                    {
                        Hook.m_Ai = Ai;
                        if (AiState == -1)
                        {
                            Ai.m_CurrentMode = Ai.m_StartMode;
                            Ai.m_PreviousMode = AiMode.None;
                        }
                        else
                        {
                            Ai.m_CurrentMode = (AiMode)AiState;
                            Ai.m_PreviousMode = (AiMode)PreviousState;
                        }

                        GameObject SpawnRegionObj = PdidTable.GetGameObject(SpawnerGUID);
                        if (SpawnRegionObj)
                        {
                            SpawnRegion SpawnRegion = SpawnRegionObj.GetComponent<SpawnRegion>();
                            if (SpawnRegion)
                            {
                                Ai.SetSpawnRegionParent(SpawnRegion);
                                Hook.UpdateSpawner();
                            }
                        }
                        Hook.SetIsActor(IsActor);
                    }
                    if (Item)
                    {
                        Hook.m_Item = Item;
                    }

                    if (ObjGUID)
                    {
                        PdidTable.RuntimeRegister(ObjGUID, GUID);
                    }
                    Obj.name = PrefabName;
                    SkyCoop.Logger.Log(ConsoleColor.Cyan, $"{PrefabName} {GUID} spawned");
                    ClientSend.SendAnimalArrowRequest(GUID);
                    return Obj;
                }
            }
            return null;
        }

        // Must run every time we start to control the animal. Our copy has full health, as only the previous owner was counting the damage.
        public static void ApplyVitals(BaseAi Ai, int AiState, bool IsBleeding, float Health, float BleedingMinutes, float BleedingMinutesMax, Vector3 SpawnPos)
        {
            if (!Ai)
            {
                return;
            }

            Ai.m_SpawnPos = SpawnPos;

            if (AiState == -1) // Животное ещё не было никогда загруженно, а хост макс хп не знает по этому игнорим его запрос и задём макс
            {
                Ai.m_CurrentHP = Ai.m_MaxHP;
            }
            else
            {
                Ai.m_CurrentHP = Health;
            }

            // Without the time limit animal dies as soon as it bleeds
            Ai.m_BleedingOut = IsBleeding && BleedingMinutesMax > 0;
            if (Ai.m_BleedingOut)
            {
                Ai.m_ElapsedBleedingOutMinutes = BleedingMinutes;
                Ai.m_DeathAfterBleeingOutMinutes = BleedingMinutesMax;
            }
        }

        public static GameObject SpawnAnimal(string PrefabName, string GUID, string SpawnerGUID, Vector3 Position, Quaternion Rotation, int AiState, bool IsBleeding, float Health, float BleedingMinutes, int PreviousState, Vector3 SpawnPos, float BleedingMinutesMax)
        {
            GameObject Obj = SpawnAnimal(PrefabName, GUID, SpawnerGUID, Position, Rotation, AiState, PreviousState, false);
            if (Obj)
            {
                ApplyVitals(Obj.GetComponent<BaseAi>(), AiState, IsBleeding, Health, BleedingMinutes, BleedingMinutesMax, SpawnPos);
            }
            return null;
        }

        public static void HandleControlRequest(string PrefabName, string GUID, string SpawnerGUID, Vector3 Position, Quaternion Rotation, int AiState, bool IsBleeding, float Health, float BleedingMinutes, int PreviousState, Vector3 SpawnPose, float BleedingMinutesMax)
        {
            if (IsTaken(GUID)) // Sent before the server knew
            {
                return;
            }

            GameObject Obj = PdidTable.GetGameObject(GUID);
            if (Obj)
            {
                if(Obj.name != PrefabName)
                {
                    HandleRemove(Obj, "(Prefab Change)");
                    Obj = null;
                }
                else
                {
                    BaseAiHook Hook = Obj.GetComponent<BaseAiHook>();
                    if (Hook)
                    {
                        if (Hook.m_IsActor)
                        {
                            SkyCoop.Logger.Log(ConsoleColor.Cyan, $"{Obj.name} {GUID} controlled now (retarget)");
                            Hook.SetIsActor(false);
                            ApplyVitals(Hook.m_Ai, AiState, IsBleeding, Health, BleedingMinutes, BleedingMinutesMax, SpawnPose);
                        }
                    }
                }
            }

            if (Obj == null)
            {
                SpawnAnimal(PrefabName, GUID, SpawnerGUID, Position, Rotation, AiState, IsBleeding, Health, BleedingMinutes, PreviousState, SpawnPose, BleedingMinutesMax);
            }
            else
            {
                BaseAiHook Hook = Obj.GetComponent<BaseAiHook>();
                if (Hook)
                {
                    Hook.ResetNoResponceTimer();
                }
                Obj.SetActive(true);
            }
        }

        public static void HandleSync(string PrefabName, string GUID, string SpawnerGUID, Vector3 Position, Quaternion Rotation, DataStr.AnimatorData AnimatorData, bool IsBleeding, int AiState, int PreviousState, Vector3 Velocity, bool IsBeingHeld)
        {
            GameObject Obj = PdidTable.GetGameObject(GUID);
            if (Obj)
            {
                if(Obj.name != PrefabName)
                {
                    HandleRemove(Obj, "(Prefab Change)");
                    Obj = null;
                }
                else
                {
                    BaseAiHook Hook = Obj.GetComponent<BaseAiHook>();
                    if (Hook)
                    {
                        if (!Hook.m_IsActor)
                        {
                            SkyCoop.Logger.Log(ConsoleColor.Cyan, $"{Obj.name} {GUID} become actor (retarget)");
                            Hook.SetIsActor(true);
                        }
                    }
                }
            }

            if (Obj == null)
            {
                Obj = SpawnAnimal(PrefabName, GUID, SpawnerGUID, Position, Rotation, AiState, PreviousState, true);
            }
            if (Obj)
            {
                Obj.SetActive(true);
                BaseAiHook Hook = Obj.GetComponent<BaseAiHook>();
                if (Hook)
                {
                    Hook.ResetNoResponceTimer();
                    Hook.m_Position = Position;
                    Hook.m_Rotation = Rotation;
                    Hook.m_Velocity = Velocity;

                    Hook.SetAnimationData(AnimatorData);
                    Hook.SetBleeding(IsBleeding);
                    Hook.SetState(AiState);
                    Hook.SetHolding(IsBeingHeld);
                }
            }
        }

        public static void HandleRemove(GameObject Obj, string Reason = "")
        {
            if (Obj)
            {
                GameAudioManager.StopAllSoundsFromGameObject(Obj);
                ObjectGuid ObjGUID = Obj.GetComponent<ObjectGuid>();
                string GUID = "";
                if (ObjGUID)
                {
                    GUID = ObjGUID.GetPDID();
                    PdidTable.RuntimeUnregister(ObjGUID);
                }

                BaseAi Ai = Obj.GetComponent<BaseAi>();

                Obj.transform.SetParent(null);
                if (Ai.m_NavMeshAgent)
                {
                    UnityEngine.Object.Destroy(Ai.m_NavMeshAgent.gameObject);
                }
                if (Ai.m_PathTargetTransform)
                {
                    UnityEngine.Object.Destroy(Ai.m_PathTargetTransform);
                }
                SkyCoop.Logger.Log(ConsoleColor.Cyan, $"{Obj.name} {GUID} removed {Reason}");
                BaseAiManager.Destroy(Ai);
            }
        }

        public static void HandleRemove(string GUID, string Reason = "")
        {
            GameObject Obj = PdidTable.GetGameObject(GUID);
            if (Obj)
            {
                HandleRemove(Obj, Reason);
            }
        }

        public static void HandleDamage(string GUID, float Damage, float BleedingMinutes, int DamageSource, string Colider)
        {
            GameObject Obj = PdidTable.GetGameObject(GUID);
            if (Obj)
            {
                BaseAiHook Hook = Obj.GetComponent<BaseAiHook>();
                if (Hook && !Hook.m_IsActor)
                {
                    if (Hook.m_Ai)
                    {
                        Hook.m_Ai.ApplyDamage(Damage, BleedingMinutes, (DamageSource)DamageSource, Colider);
                    }
                }
            }
        }
        public static void HandleArrow(string GUID, DataStr.AnimalEntity.ArrowData Arrow)
        {
            GameObject Obj = PdidTable.GetGameObject(GUID);
            if (Obj)
            {
                SkyCoop.Logger.Log(ConsoleColor.Cyan, $"Sync Arrow {Obj.name} {GUID}");
                BaseAiHook Hook = Obj.GetComponent<BaseAiHook>();
                if (Hook)
                {
                    if (Hook.m_Ai)
                    {
                        Transform Bone = Obj.transform.FindChild(Arrow.m_Bone);
                        if (Bone)
                        {
                            GameObject BogusArrow = AssetManager.CreateBogusGear(Arrow.m_ArrowPrefab, Bone, true);
                            if (BogusArrow)
                            {
                                BogusArrow.transform.SetLocalPositionAndRotation(Arrow.m_Position.ConvertToUnity(), Arrow.m_Rotation.ConvertToUnity());
                            }
                        }
                    }
                }
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(SpawnRegion), "UpdateFromManager")]
        private static class SpawnRegion_UpdateFromManager
        {
            private static bool Prefix(SpawnRegion __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                __instance.gameObject.SetActive(true);

                return false;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(SpawnRegion), "MaybeReRollActive")]
        private static class SpawnRegion_MaybeReRollActive
        {
            private static bool Prefix(SpawnRegion __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                __instance.gameObject.SetActive(true);

                return false;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(SpawnRegion), "SpawningSupppressedByExperienceMode")]
        private static class SpawnRegion_SpawningSupppressedByExperienceMode
        {
            private static void Postfix(SpawnRegion __instance, bool __result)
            {
                if (!ModMain.IsMultiplayer()) { return; }

                __result = true;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(SpawnRegion), "Spawn")]
        private static class SpawnRegion_Spawn
        {
            private static bool Prefix(SpawnRegion __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                return false;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(BaseAi), "ApplyDamage", new System.Type[] { typeof(float), typeof(float), typeof(DamageSource), typeof(string) })]
        public static class BaseAi_ApplyDamage
        {
            public static bool s_Skip = false;
            public static bool s_Sync = true;
            private static bool Prefix(BaseAi __instance, float damage, float bleedOutMintues, DamageSource damageSource, string collider)
            {
                if (s_Skip)
                {
                    return false;
                }
                
                if (!ModMain.IsMultiplayer()) { return true; }

                Comps.BaseAiHook Hook = __instance.gameObject.GetComponent<Comps.BaseAiHook>();
                if(Hook)
                {
                    if (Hook.m_IsActor)
                    {
                        SkyCoop.Logger.Log($"{__instance.gameObject.name} {Hook.m_GUID} actor damaged {damage} bleedOutMintues {bleedOutMintues} damageSource {damageSource} collider {collider}");

                        if(damageSource != DamageSource.NoiseMaker) // Снаряд нанесёт урон у контроллера так что синхронить урон не надо.
                        {
                            if (s_Sync)
                            {
                                ClientSend.SendAnimalDamage(Hook.m_GUID, damage, bleedOutMintues, (int)damageSource, collider);
                            }
                        }

                        return false;
                    }
                    else
                    {
                        SkyCoop.Logger.Log($"{__instance.gameObject.name} {Hook.m_GUID} controlled damaged {damage} bleedOutMintues {bleedOutMintues} damageSource {damageSource} collider {collider}");
                    }
                }
                return true;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(BaseAi), "IgnoreAudioEvent")]
        private static class SpawnRegion_IgnoreAudioEvent
        {
            private static bool Prefix(BaseAi __instance, GameObject sender, Vector3 pos)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                Comps.BaseAiHook Hook = __instance.gameObject.GetComponent<Comps.BaseAiHook>();
                if(Hook && Hook.m_IsActor)
                {
                    return false;
                }

                return true;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(MoveAgent), "CanFindPath")]
        private static class SpawnRegion_CanFindPath
        {
            private static bool Prefix(MoveAgent __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                if (!__instance.IsOnNavMesh() || !__instance.enabled)
                {
                    return false;
                }

                return true;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(BaseAi), "Stun")]
        private static class SpawnRegion_Stun
        {
            private static bool Prefix(BaseAi __instance, Vector3 position)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                Comps.BaseAiHook Hook = __instance.gameObject.GetComponent<Comps.BaseAiHook>();
                return !(Hook && Hook.m_IsActor);
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(WildlifeItem), "PickupWildlifeItem")]
        private static class WildlifeItem_PickupWildlifeItem
        {
            private static bool Prefix(WildlifeItem __instance)
            {
                if (!ModMain.IsMultiplayer() || s_PickingUp) { return true; }

                Comps.BaseAiHook Hook = __instance.GetComponent<Comps.BaseAiHook>();
                if (!Hook)
                {
                    return true;
                }

                // Other player's game may run this animal, or they may be grabbing it as well. The server decides.
                s_PickUpRequestGUID = Hook.m_GUID;
                ClientSend.SendTryInteract(Hook.m_GUID);
                return false;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(WildlifeItem), "OnReleased")]
        private static class WildlifeItem_OnReleased
        {
            private static void Postfix(WildlifeItem __instance)
            {
                OnReleased(__instance);
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(WildlifeItem), "DoImmediateRelease")]
        private static class WildlifeItem_DoImmediateRelease
        {
            private static void Postfix(WildlifeItem __instance)
            {
                OnReleased(__instance);
            }
        }
        // Which one of these two runs first is up to the game, the second one is ignored
        [HarmonyLib.HarmonyPatch(typeof(WildlifeItem), "SpawnCarcass")]
        private static class WildlifeItem_SpawnCarcass
        {
            private static void Prefix(WildlifeItem __instance, out string __state)
            {
                __state = GetHeldGUID(__instance);
            }
            private static void Postfix(string __state)
            {
                ReportTaken(__state);
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(WildlifeItem), "OnKilled")]
        private static class WildlifeItem_OnKilled
        {
            private static void Prefix(WildlifeItem __instance, out string __state)
            {
                __state = GetHeldGUID(__instance);
            }
            private static void Postfix(string __state)
            {
                ReportTaken(__state);
            }
        }
    }
}
