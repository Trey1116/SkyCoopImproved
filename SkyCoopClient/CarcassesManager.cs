using Il2Cpp;
using Il2CppTLD.PDID;
using MelonLoader;
using SkyCoop;
using SkyCoopServer;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SkyCoopClient
{
    // Dead animals and carcasses that are placed on the map.
    // Harvesting itself is done by the game, we only share what is left and let one player at a time do it.
    // How the game's objects have to be restored and which methods to hook is based on the MIT licensed
    // work of slurpeestraw: https://github.com/slurpeestraw/SkyCoop, branch feature/corpse-lifecycle
    public static class CarcassesManager
    {
        // Dying animal can slide a bit, wait till it lies still before telling everyone where it is
        public const float c_SettleSeconds = 1.5f;
        // How long we can hold the carcass without opened panel
        public const float c_LockGraceSeconds = 1.5f;

        private static HashSet<string> s_Tracked = new HashSet<string>(); // Dead animals the server told us about

        private static string s_RequestGUID = "";
        private static BodyHarvest s_RequestBody = null;
        private static Action s_RequestAction = null;

        private static BodyHarvest s_LockedBody = null;
        private static string s_LockedGUID = "";
        private static bool s_LockedIsWorld = false;
        private static float s_LockedAt = 0;
        private static bool s_PanelWasOpen = false;

        private static bool s_Replaying = false;
        private static bool s_Spawning = false;
        private static bool s_ApplyingRemote = false;
        private static bool s_Quartering = false;

        private static bool CanSend()
        {
            return ModMain.IsMultiplayer()
                && ModMain.Client != null
                && ModMain.Client.m_IsReady
                && !Minimalizer.s_LoadingFlag
                && Minimalizer.s_FramesDelayBeforeSendNewScene == 0
                && ModMain.IsGameplayScene();
        }

        private static void LogError(string Action, Exception e)
        {
            SkyCoop.Logger.Log(ConsoleColor.Red, $"[Carcasses] {Action} failed: {e}");
        }

        private static bool IsGear(BodyHarvest Body)
        {
            return Body.GetComponent<GearItem>() || Body.name.StartsWith("GEAR_");
        }

        // Placed on the map, never was a living animal in this session
        private static bool IsWorldCarcass(BodyHarvest Body)
        {
            return !IsGear(Body) && !Body.GetComponentInParent<BaseAi>();
        }

        public static bool ShouldDisable(BodyHarvest Body)
        {
            if (s_Spawning || !Body)
            {
                return false;
            }
            return !IsGear(Body) && !IsWorldCarcass(Body);
        }

        private static string GetGUID(BodyHarvest Body)
        {
            if (!Body)
            {
                return "";
            }
            if (!IsWorldCarcass(Body))
            {
                ObjectGuid AnimalGUID = Body.GetComponentInParent<ObjectGuid>();
                return AnimalGUID ? AnimalGUID.GetPDID() ?? "" : "";
            }

            ObjectGuid ObjGUID = Body.GetComponent<ObjectGuid>();
            if (!ObjGUID)
            {
                ObjGUID = Body.gameObject.AddComponent<ObjectGuid>();
            }
            string GUID = ObjGUID.GetPDID();
            if (string.IsNullOrEmpty(GUID))
            {
                // Same place on every machine, so same GUID
                Vector3 Position = Body.transform.position;
                GUID = $"carcass_{Mathf.RoundToInt(Position.x)}_{Mathf.RoundToInt(Position.y)}_{Mathf.RoundToInt(Position.z)}";
                PdidTable.RuntimeRegister(ObjGUID, GUID);
            }
            return GUID;
        }

        // Empty if this carcass is none of our business
        private static string GetSharedGUID(BodyHarvest Body)
        {
            if (!Body || IsGear(Body))
            {
                return "";
            }
            string GUID = GetGUID(Body);
            return IsWorldCarcass(Body) || s_Tracked.Contains(GUID) ? GUID : "";
        }

        private static void SetHarvestable(GameObject Obj, bool Harvestable)
        {
            foreach (BodyHarvest Body in Obj.GetComponentsInChildren<BodyHarvest>(true))
            {
                Body.enabled = Harvestable;
            }
            foreach (BodyHarvestInteraction Interaction in Obj.GetComponentsInChildren<BodyHarvestInteraction>(true))
            {
                Interaction.enabled = Harvestable;
            }
        }

        private static GameObject Find(string GUID)
        {
            GameObject Obj = PdidTable.GetGameObject(GUID);
            if (!Obj)
            {
                return null;
            }

            Comps.BaseAiHook Hook = Obj.GetComponent<Comps.BaseAiHook>();
            if (Hook)
            {
                if (!Hook.IsLocalCorpse())
                {
                    return null; // Still a living copy, has to be replaced
                }
                UnityEngine.Object.Destroy(Hook);
            }
            return Obj;
        }

        private static GameObject Spawn(CarcassMessage Message)
        {
            AnimalsManager.HandleRemove(Message.GUID, "(death)");

            GameObject Prefab = AssetManager.GetAssetFromGame<GameObject>(Message.Prefab);
            if (!Prefab)
            {
                return null;
            }

            s_Spawning = true;
            GameObject Obj;
            try
            {
                Obj = UnityEngine.Object.Instantiate(Prefab, Message.Position.ConvertToUnity(), Message.Rotation.ConvertToUnity());
            }
            finally
            {
                s_Spawning = false;
            }
            Obj.name = Message.Prefab;

            ObjectGuid ObjGUID = Obj.GetComponent<ObjectGuid>();
            if (!ObjGUID)
            {
                ObjGUID = Obj.AddComponent<ObjectGuid>();
            }
            PdidTable.RuntimeRegister(ObjGUID, Message.GUID);

            BaseAi Ai = Obj.GetComponent<BaseAi>();
            if (Ai)
            {
                Ai.m_CurrentHP = 0;
                Ai.SetAiMode(AiMode.Dead);
                Ai.enabled = false;
                Ai.m_ForceToCorpse = true;
                Ai.ReparentBaseAi(null, true);

                MoveAgent Agent = Ai.GetMoveAgent();
                if (Agent && Agent.m_Agent)
                {
                    Agent.m_Agent.enabled = false;
                    Agent.m_Enabled = false;
                }
            }
            SkyCoop.Logger.Log(ConsoleColor.Cyan, $"[Carcasses] {Message.Prefab} {Message.GUID} spawned");
            return Obj;
        }

        public static void HandleState(CarcassMessage Message)
        {
            if (Minimalizer.s_LoadingFlag || !ModMain.IsGameplayScene())
            {
                return; // Server sends everything again once we are loaded
            }
            if (AnimalsManager.IsTaken(Message.GUID))
            {
                return; // Already in our inventory
            }

            try
            {
                if (!Message.IsWorld)
                {
                    s_Tracked.Add(Message.GUID);
                }

                GameObject Obj = Find(Message.GUID);
                if (!Obj && !Message.IsWorld)
                {
                    Obj = Spawn(Message);
                }
                if (!Obj)
                {
                    SkyCoop.Logger.Log(ConsoleColor.Yellow, $"[Carcasses] No object for {Message.Prefab} {Message.GUID}");
                    return;
                }

                if (!string.IsNullOrEmpty(Message.State))
                {
                    BodyHarvest Body = Obj.GetComponentInChildren<BodyHarvest>(true);
                    if (Body)
                    {
                        float HoursPlayed = GameManager.GetTimeOfDayComponent().GetHoursPlayedNotPaused() - Message.ElapsedHours;
                        string State = CarcassRules.SetHoursPlayed(DataStr.DecompressString(Message.State), HoursPlayed);
                        s_ApplyingRemote = true;
                        try
                        {
                            Body.Deserialize(State, false);
                        }
                        finally
                        {
                            s_ApplyingRemote = false;
                        }
                        Obj.transform.position = Message.Position.ConvertToUnity();
                        Obj.transform.rotation = Message.Rotation.ConvertToUnity();
                    }
                    SetHarvestable(Obj, true);
                }
                else if (Message.IsUploader)
                {
                    SetHarvestable(Obj, true);
                    MelonCoroutines.Start(SendWhenSettled(Message.GUID));
                }
                else
                {
                    SetHarvestable(Obj, false); // Contents are not known yet
                }
            }
            catch (Exception e)
            {
                LogError($"State of {Message.GUID}", e);
            }
        }

        private static IEnumerator SendWhenSettled(string GUID)
        {
            yield return new WaitForSeconds(c_SettleSeconds);

            GameObject Obj = PdidTable.GetGameObject(GUID);
            if (Obj && s_Tracked.Contains(GUID))
            {
                SendState(GUID, Obj.GetComponentInChildren<BodyHarvest>(true));
            }
        }

        public static void HandleRemoved(string GUID)
        {
            s_Tracked.Remove(GUID);
            if (Minimalizer.s_LoadingFlag)
            {
                return;
            }

            try
            {
                GameObject Obj = PdidTable.GetGameObject(GUID);
                if (!Obj)
                {
                    return;
                }
                if (s_LockedGUID == GUID)
                {
                    ForgetLock();
                    DisablePanel();
                }

                s_ApplyingRemote = true;
                try
                {
                    if (Obj.GetComponent<BaseAi>())
                    {
                        AnimalsManager.HandleRemove(Obj, "(carcass removed)");
                    }
                    else
                    {
                        BodyHarvest Body = Obj.GetComponent<BodyHarvest>();
                        if (Body)
                        {
                            BodyHarvestManager.Destroy(Body);
                        }
                        if (Obj)
                        {
                            UnityEngine.Object.Destroy(Obj);
                        }
                    }
                }
                finally
                {
                    s_ApplyingRemote = false;
                }
            }
            catch (Exception e)
            {
                LogError($"Remove of {GUID}", e);
            }
        }

        private static void SendState(string GUID, BodyHarvest Body)
        {
            if (!Body || string.IsNullOrEmpty(GUID) || !CanSend())
            {
                return;
            }

            string State = Body.Serialize();
            if (string.IsNullOrEmpty(State))
            {
                return;
            }

            GameObject Obj = PdidTable.GetGameObject(GUID);
            Transform Root = Obj ? Obj.transform : Body.transform;

            CarcassMessage Message = new CarcassMessage();
            Message.GUID = GUID;
            Message.Prefab = Root.name;
            Message.State = DataStr.CompressString(State);
            Message.Position = Root.position.ConvertToSystem();
            Message.Rotation = Root.rotation.ConvertToSystem();
            Message.IsWorld = IsWorldCarcass(Body);
            Message.Final = Body.NoMoreResources() || Body.ConditionReachedZero();
            ClientSend.SendCarcassState(Message);
        }

        private static void SendRemove(string GUID, bool IsWorld)
        {
            if (CanSend())
            {
                ClientSend.SendCarcassRemove(GUID, IsWorld);
            }
            s_Tracked.Remove(GUID);
            if (s_LockedGUID == GUID)
            {
                ForgetLock(); // Server releases it together with the carcass
            }
        }

        // True if we have to wait for the server
        public static bool TryInteract(GameObject Obj)
        {
            if (!Obj)
            {
                return false;
            }

            return RequestLock(Obj.GetComponentInChildren<BodyHarvest>(true), () =>
            {
                PlayerManager PM = GameManager.GetPlayerManagerComponent();
                // Could look away while waiting for the answer
                if (PM.ActiveInteraction != null && PM.ActiveInteraction.GetInteractiveObject() == Obj)
                {
                    PM.InteractiveObjectsProcessInteraction();
                }
            });
        }

        private static bool RequestLock(BodyHarvest Body, Action OnGranted)
        {
            if (s_Replaying || !Body || !Body.enabled)
            {
                return false;
            }
            string GUID = GetSharedGUID(Body);
            if (string.IsNullOrEmpty(GUID))
            {
                return false;
            }

            s_RequestGUID = GUID;
            s_RequestBody = Body;
            s_RequestAction = OnGranted;
            ClientSend.SendTryInteract(GUID, true);
            return true;
        }

        // True if the answer was about a carcass
        public static bool HandleTryInteract(bool Result)
        {
            if (string.IsNullOrEmpty(s_RequestGUID))
            {
                return false;
            }

            string GUID = s_RequestGUID;
            BodyHarvest Body = s_RequestBody;
            Action OnGranted = s_RequestAction;
            ForgetRequest();

            if (!Result)
            {
                HUDMessage.AddMessage("Failed, interaction blocked by other player!", true, true);
                return true;
            }

            s_LockedGUID = GUID;
            s_LockedBody = Body;
            s_LockedIsWorld = Body && IsWorldCarcass(Body);
            s_LockedAt = Time.realtimeSinceStartup;
            s_PanelWasOpen = false;

            if (Body)
            {
                s_Replaying = true;
                try
                {
                    OnGranted();
                }
                catch (Exception e)
                {
                    LogError($"Interaction with {GUID}", e);
                }
                finally
                {
                    s_Replaying = false;
                }
            }
            return true;
        }

        private static void ForgetRequest()
        {
            s_RequestGUID = "";
            s_RequestBody = null;
            s_RequestAction = null;
        }

        private static void ForgetLock()
        {
            s_LockedGUID = "";
            s_LockedBody = null;
            s_PanelWasOpen = false;
        }

        private static void Release()
        {
            string GUID = s_LockedGUID;
            BodyHarvest Body = s_LockedBody;
            bool Changed = s_PanelWasOpen;
            ForgetLock();

            if (string.IsNullOrEmpty(GUID) || !CanSend())
            {
                return;
            }
            try
            {
                if (Changed)
                {
                    SendState(GUID, Body);
                }
            }
            catch (Exception e)
            {
                LogError($"Release of {GUID}", e);
            }
            ClientSend.SendFinishInteract();
        }

        private static bool IsPanelOpen()
        {
            Panel_BodyHarvest Panel = InterfaceManager.GetPanel<Panel_BodyHarvest>();
            return Panel && Panel.IsEnabled();
        }

        private static void DisablePanel()
        {
            Panel_BodyHarvest Panel = InterfaceManager.GetPanel<Panel_BodyHarvest>();
            if (Panel && Panel.IsEnabled())
            {
                if (Panel.IsHarvestingOrQuartering())
                {
                    Panel.OnCancel();
                }
                Panel.Enable(false);
            }
        }

        // Player got knocked or died
        public static void ClosePanel()
        {
            if (!ModMain.IsMultiplayer() || string.IsNullOrEmpty(s_LockedGUID))
            {
                return;
            }
            try
            {
                DisablePanel();
            }
            catch (Exception e)
            {
                LogError("Closing the panel", e);
            }
            Release();
        }

        public static void OnSceneUnload()
        {
            ForgetLock(); // Server forgets it by itself when we change the scene
            ForgetRequest();
            s_Tracked.Clear();
            s_Quartering = false;
            AnimalsManager.OnSceneUnload();
        }

        public static void Update()
        {
            if (string.IsNullOrEmpty(s_LockedGUID) || s_Quartering)
            {
                return;
            }
            if (IsPanelOpen())
            {
                s_PanelWasOpen = true;
                return;
            }
            // Panel may never open, for example because the carcass is frozen
            if (s_PanelWasOpen || Time.realtimeSinceStartup - s_LockedAt > c_LockGraceSeconds)
            {
                Release();
            }
        }

        // The game rolls if the carcass exists and how much meat it has, that should be same for everyone.
        private static bool BeginSeed(BodyHarvest Body, out UnityEngine.Random.State Previous)
        {
            Previous = UnityEngine.Random.state;
            if (!ModMain.IsMultiplayer() || s_Spawning || !Body || !IsWorldCarcass(Body))
            {
                return false;
            }
            Vector3 Position = Body.transform.position;
            string Key = $"{Mathf.RoundToInt(Position.x)}_{Mathf.RoundToInt(Position.y)}_{Mathf.RoundToInt(Position.z)}";
            UnityEngine.Random.InitState(GameManager.GetRandomSeed(ModMain.GetDeterministicSeed(Key)));
            return true;
        }

        private static void EndSeed(bool Seeded, UnityEngine.Random.State Previous)
        {
            if (Seeded)
            {
                UnityEngine.Random.state = Previous;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(BodyHarvest), "InitializeResourcesAndConditions")]
        private static class BodyHarvest_InitializeResourcesAndConditions
        {
            private static void Prefix(BodyHarvest __instance, out (bool, UnityEngine.Random.State) __state)
            {
                bool Seeded = BeginSeed(__instance, out UnityEngine.Random.State Previous);
                __state = (Seeded, Previous);
            }
            private static void Postfix((bool, UnityEngine.Random.State) __state)
            {
                EndSeed(__state.Item1, __state.Item2);
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(BodyHarvest), "Update")]
        private static class BodyHarvest_Update
        {
            private static void Prefix(BodyHarvest __instance, out (bool, UnityEngine.Random.State) __state)
            {
                __state = default;
                if (ModMain.IsMultiplayer() && !__instance.m_RolledSpawnChance)
                {
                    bool Seeded = BeginSeed(__instance, out UnityEngine.Random.State Previous);
                    __state = (Seeded, Previous);
                }
            }
            private static void Postfix((bool, UnityEngine.Random.State) __state)
            {
                EndSeed(__state.Item1, __state.Item2);
            }
        }

        // Server tells what is on the scene, own save would bring back what others already took
        [HarmonyLib.HarmonyPatch(typeof(BodyHarvestManager), "Deserialize")]
        private static class BodyHarvestManager_Deserialize
        {
            private static bool Prefix()
            {
                return !ModMain.IsMultiplayer();
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(BodyHarvest), "MaybeDestroyAfterDeserialize")]
        private static class BodyHarvest_MaybeDestroyAfterDeserialize
        {
            private static bool Prefix()
            {
                return !s_ApplyingRemote;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(BodyHarvest), "InteractWithBodyHarvest")]
        private static class BodyHarvest_InteractWithBodyHarvest
        {
            private static bool Prefix(BodyHarvest __instance, bool playBookEndAnimation)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                string GUID = GetSharedGUID(__instance);
                if (string.IsNullOrEmpty(GUID) || GUID == s_LockedGUID) { return true; }

                // Got here some other way, still have to ask the server first
                return !RequestLock(__instance, () => { __instance.InteractWithBodyHarvest(playBookEndAnimation); });
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_BodyHarvest), "HarvestSuccessful")]
        private static class Panel_BodyHarvest_HarvestSuccessful
        {
            private static void Postfix()
            {
                if (!ModMain.IsMultiplayer() || string.IsNullOrEmpty(s_LockedGUID)) { return; }

                try
                {
                    SendState(s_LockedGUID, s_LockedBody);
                }
                catch (Exception e)
                {
                    LogError("Sending the harvest", e);
                }
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(BodyHarvest), "BodyHarvestDestroy")]
        private static class BodyHarvest_BodyHarvestDestroy
        {
            private static void Prefix(BodyHarvest __instance)
            {
                if (!ModMain.IsMultiplayer() || s_ApplyingRemote || s_Quartering) { return; }

                try
                {
                    string GUID = GetSharedGUID(__instance);
                    if (!string.IsNullOrEmpty(GUID) && (__instance.NoMoreResources() || __instance.ConditionReachedZero()))
                    {
                        SendState(GUID, __instance);
                        s_Tracked.Remove(GUID);
                    }
                }
                catch (Exception e)
                {
                    LogError("Reporting empty carcass", e);
                }
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(BaseAi), "SpawnCarcassPickup")]
        private static class BaseAi_SpawnCarcassPickup
        {
            private static void Postfix(BaseAi __instance)
            {
                if (!ModMain.IsMultiplayer() || s_ApplyingRemote || s_Quartering) { return; }

                BodyHarvest Body = __instance.GetComponentInChildren<BodyHarvest>(true);
                string GUID = GetSharedGUID(Body);
                if (!string.IsNullOrEmpty(GUID))
                {
                    SendRemove(GUID, false);
                }
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_BodyHarvest), "QuarterSuccessful")]
        private static class Panel_BodyHarvest_QuarterSuccessful
        {
            private static HashSet<int> s_GearsBefore = new HashSet<int>();

            private static void Prefix()
            {
                if (!ModMain.IsMultiplayer() || string.IsNullOrEmpty(s_LockedGUID)) { return; }

                s_Quartering = true;
                s_GearsBefore.Clear();
                for (int i = 0; i < GearManager.m_Gear.Count; i++)
                {
                    if (GearManager.m_Gear[i])
                    {
                        s_GearsBefore.Add(GearManager.m_Gear[i].GetInstanceID());
                    }
                }
            }

            private static void Postfix()
            {
                if (!s_Quartering) { return; }

                try
                {
                    // Bags, hide and guts lie on the ground now, share them as any dropped item
                    List<GearItem> Dropped = new List<GearItem>();
                    for (int i = 0; i < GearManager.m_Gear.Count; i++)
                    {
                        GearItem Gear = GearManager.m_Gear[i];
                        if (Gear && !Gear.m_InPlayerInventory && !s_GearsBefore.Contains(Gear.GetInstanceID()))
                        {
                            Dropped.Add(Gear);
                        }
                    }
                    foreach (GearItem Gear in Dropped)
                    {
                        GearsSync.SendDropItem(Gear);
                    }
                }
                catch (Exception e)
                {
                    LogError("Sharing quarters", e);
                }
                finally
                {
                    s_Quartering = false;
                    SendRemove(s_LockedGUID, s_LockedIsWorld);
                }
            }
        }
    }
}
