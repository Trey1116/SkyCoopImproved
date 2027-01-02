using Il2Cpp;
using SkyCoop;
using SkyCoopServer;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SkyCoopClient
{
    // Every player has the game's own snow shelters. The server keeps the list for each scene and is the only one that
    // wears them down, so they look the same for everyone. Whoever uses a shelter has it locked on the server.
    public static class SnowShelterHook
    {
        private const float c_IdleSecondsBeforeRelease = 0.25f;
        private const float c_AnswerTimeoutSeconds = 1f;
        private const float c_LoadedInsideDistance = 10f; // Same as SnowShelterManager.MaxDistance

        private static readonly Dictionary<string, SnowShelter> s_Shelters = new Dictionary<string, SnowShelter>();

        private static bool s_ByPass = false;
        private static float s_WaitingForAnswerUntil = 0;

        // Shelter the local player is using, locked on the server
        private static SnowShelter s_Used = null;
        private static bool s_HasUsed = false;
        private static float s_IdleSince = 0;
        private static string s_SentSeat = "";

        // The save was made inside a shelter. The game puts the player back before the server has sent the shelters.
        private static bool s_LoadedInside = false;
        private static bool s_LoadedInsideReady = false;
        private static bool s_LoadedInsideAsked = false;
        private static Vector3 s_LoadedInsidePosition = Vector3.zero;

        private static string GetGUID(SnowShelter Shelter)
        {
            if (Shelter)
            {
                foreach (KeyValuePair<string, SnowShelter> Known in s_Shelters)
                {
                    if (Known.Value == Shelter) { return Known.Key; }
                }
            }
            return "";
        }

        public static SnowShelter GetOccupied()
        {
            SnowShelterManager Manager = GameManager.GetSnowShelterManager();
            return Manager && Manager.PlayerInShelter() ? Manager.GetPlayerOccupiedSnowShelter() : null;
        }

        public static bool IsInside()
        {
            return GetOccupied();
        }

        private static SnowShelter GetOccupiedOrEntering()
        {
            SnowShelterManager Manager = GameManager.GetSnowShelterManager();
            if (!Manager) { return null; }

            return Manager.m_PlayerEnteringShelter ? Manager.m_PendingPlayerOccupiedSnowShelter : GetOccupied();
        }

        private static bool IsInUse(SnowShelter Shelter)
        {
            if (GetOccupiedOrEntering() == Shelter) { return true; }

            Panel_SnowShelterInteract Panel = InterfaceManager.GetPanel<Panel_SnowShelterInteract>();
            return Panel && Panel.IsEnabled() && Panel.m_SnowShelter == Shelter;
        }

        public static void OnSceneUnload()
        {
            s_Shelters.Clear();
            s_Used = null;
            s_HasUsed = false;
            s_SentSeat = ""; // The server forgets it when the scene changes
            s_WaitingForAnswerUntil = 0;
            s_LoadedInside = false;
            s_LoadedInsideReady = false;
            s_LoadedInsideAsked = false;
        }

        public static void LateUpdate()
        {
            if (!ModMain.IsMultiplayer() || Minimalizer.s_LoadingFlag) { return; }

            UpdateSeat();
            UpdateUsed();
            UpdateLoadedInside();
        }

        // While inside, the shelter is kept like a seat in a car: sleeping or eating in there doesn't give it up.
        private static void UpdateSeat()
        {
            string Seat = GetGUID(GetOccupiedOrEntering());
            if (Seat == s_SentSeat) { return; }

            s_SentSeat = Seat;
            ClientSend.SendVehicleSeat(Seat);
        }

        private static void UpdateUsed()
        {
            if (!s_HasUsed) { return; }

            if (s_Used && IsInUse(s_Used))
            {
                s_IdleSince = Time.realtimeSinceStartup;
                return;
            }

            if (s_Used && Time.realtimeSinceStartup - s_IdleSince < c_IdleSecondsBeforeRelease) { return; }

            s_HasUsed = false;
            s_Used = null;
            ClientSend.SendFinishInteract();
        }

        private static void UpdateLoadedInside()
        {
            if (!s_LoadedInside || !s_LoadedInsideReady || s_LoadedInsideAsked || GameManager.s_IsGameplaySuspended) { return; }

            SnowShelter Nearest = null;
            float NearestDistance = c_LoadedInsideDistance;
            foreach (SnowShelter Shelter in s_Shelters.Values)
            {
                if (!Shelter || Shelter.m_CurrentHP <= 0) { continue; }

                float Distance = Vector3.Distance(Shelter.m_CameraDummy.transform.position, s_LoadedInsidePosition);
                if (Distance < NearestDistance)
                {
                    Nearest = Shelter;
                    NearestDistance = Distance;
                }
            }

            if (!Nearest)
            {
                LeaveLoadedInside();
                return;
            }

            s_LoadedInsideAsked = true;
            PlayersManager.s_LastTryInteractionComponent = Nearest;
            ClientSend.SendTryInteract(GetGUID(Nearest), true);
        }

        // The shelter is gone or somebody else is in it now, so don't leave the player standing in the snow wall.
        private static void LeaveLoadedInside()
        {
            s_LoadedInside = false;
            s_LoadedInsideAsked = false;

            PlayerManager Player = GameManager.GetPlayerManagerComponent();
            Transform Transform = GameManager.GetPlayerTransform();
            Player.TeleportPlayer(Transform.position + Vector3.up * 2f, Transform.rotation);
            Player.StickPlayerToGround();
        }

        // The server has put the player into the world, at a point of its own or where the save was made.
        public static void OnRespawn(bool HasPosition)
        {
            if (HasPosition)
            {
                s_LoadedInside = false;
            }
            s_LoadedInsideReady = true;
        }

        public static void OnInteractAllowed(SnowShelter Shelter)
        {
            s_WaitingForAnswerUntil = 0;

            if (!Shelter)
            {
                ClientSend.SendFinishInteract();
                return;
            }

            s_Used = Shelter;
            s_HasUsed = true;
            s_IdleSince = Time.realtimeSinceStartup;

            s_ByPass = true;
            try
            {
                if (s_LoadedInsideAsked)
                {
                    s_LoadedInside = false;
                    s_LoadedInsideAsked = false;
                    GameManager.GetSnowShelterManager().ForceIntoSnowShelterSilent(Shelter.m_CameraDummy.transform.position);
                }
                else
                {
                    Shelter.PerformInteraction();
                }
            }
            finally
            {
                s_ByPass = false;
            }
        }

        public static void OnInteractDenied()
        {
            s_WaitingForAnswerUntil = 0;
            if (s_LoadedInsideAsked)
            {
                LeaveLoadedInside();
            }
        }

        // Out at once, without the fade: death, respawn, or the shelter is no longer there.
        public static void ExitForced()
        {
            SnowShelter Shelter = GetOccupied();
            if (!Shelter) { return; }

            // ExitShelter and its fade do these two, ExitShelterDueToStruggle doesn't
            Shelter.OnExited();
            if (GameAudioManager.Instance)
            {
                GameAudioManager.Instance.ExitOcclusionTrigger(AudioOcclusionLevel.MediumOcclusion);
            }
            GameManager.GetSnowShelterManager().ExitShelterDueToStruggle();
        }

        private static void Register(string GUID, SnowShelter Shelter)
        {
            // The server does this from now on
            Shelter.m_DailyDecayHP = 0;
            Shelter.m_BlizzardHourlyDecayHP = 0;
            s_Shelters[GUID] = Shelter;
        }

        private static void OnBuilt(SnowShelter Shelter)
        {
            SnowShelterState State = new SnowShelterState();
            State.GUID = Guid.NewGuid().ToString();
            Vector3 Position = Shelter.transform.position;
            Quaternion Rotation = Shelter.transform.rotation;
            State.Position = new float[] { Position.x, Position.y, Position.z };
            State.Rotation = new float[] { Rotation.x, Rotation.y, Rotation.z, Rotation.w };
            State.DailyDecay = Shelter.m_DailyDecayHP / Shelter.m_MaxHP;
            State.BlizzardHourlyDecay = Shelter.m_BlizzardHourlyDecayHP / Shelter.m_MaxHP;
            State.Sanitize();

            Register(State.GUID, Shelter);
            ClientSend.SendSnowShelterState(State);
        }

        public static void HandleState(string SceneName, SnowShelterState State)
        {
            if (SceneName != ModMain.GetCurrentSceneName()) { return; }

            if (!s_Shelters.TryGetValue(State.GUID, out SnowShelter Shelter) || !Shelter)
            {
                Shelter = GameManager.GetSnowShelterManager().InstantiateSnowShelter();
                if (!Shelter)
                {
                    SkyCoop.Logger.Log($"[SnowShelterHook] Failed to create {State.GUID}");
                    return;
                }
                Shelter.transform.position = new Vector3(State.Position[0], State.Position[1], State.Position[2]);
                Shelter.transform.rotation = new Quaternion(State.Rotation[0], State.Rotation[1], State.Rotation[2], State.Rotation[3]);
                Register(State.GUID, Shelter);
            }

            // At zero SnowShelter.Update collapses it, and wakes and throws out whoever is inside
            Shelter.m_CurrentHP = State.Condition * Shelter.m_MaxHP;
        }

        public static void HandleRemoved(string GUID)
        {
            if (!s_Shelters.Remove(GUID, out SnowShelter Shelter) || !Shelter) { return; }

            if (GetOccupied() == Shelter)
            {
                ExitForced();
            }
            UnityEngine.Object.Destroy(Shelter.gameObject);
        }

        [HarmonyLib.HarmonyPatch(typeof(SnowShelter), "PerformInteraction")]
        private static class SnowShelter_PerformInteraction
        {
            private static bool Prefix(SnowShelter __instance)
            {
                if (!ModMain.IsMultiplayer() || s_ByPass) { return true; }

                // From inside this is the way out
                if (GetOccupiedOrEntering()) { return true; }

                string GUID = GetGUID(__instance);
                if (GUID == "") { return true; }

                if (s_HasUsed || Time.realtimeSinceStartup < s_WaitingForAnswerUntil) { return false; }

                s_WaitingForAnswerUntil = Time.realtimeSinceStartup + c_AnswerTimeoutSeconds;
                PlayersManager.s_LastTryInteractionComponent = __instance;
                ClientSend.SendTryInteract(GUID, true);
                return false;
            }
        }

        // The methods called BuildFinished are inlined by the game's compiler, a hook on them never runs. So look at
        // what the panel did: it stops building and closes itself, and the finished shelter is still set.
        [HarmonyLib.HarmonyPatch(typeof(Panel_SnowShelterBuild), "Update")]
        private static class Panel_SnowShelterBuild_Update
        {
            public static bool s_WasBuilding = false;

            private static void Prefix(Panel_SnowShelterBuild __instance)
            {
                s_WasBuilding = __instance.m_IsBuilding;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_SnowShelterBuild), "Enable", new Type[] { typeof(bool) })]
        private static class Panel_SnowShelterBuild_Enable
        {
            private static void Prefix(Panel_SnowShelterBuild __instance, bool enable)
            {
                if (enable)
                {
                    Panel_SnowShelterBuild_Update.s_WasBuilding = false;
                    return;
                }
                if (!ModMain.IsMultiplayer() || !__instance.IsEnabled()) { return; }

                SnowShelter Shelter = __instance.m_SnowShelter;
                if (!Shelter) { return; } // Cancelled, the game has removed it

                bool IsFinished = Panel_SnowShelterBuild_Update.s_WasBuilding && !__instance.m_IsBuilding;
                Panel_SnowShelterBuild_Update.s_WasBuilding = false;

                if (IsFinished)
                {
                    __instance.m_SnowShelter = null;
                    OnBuilt(Shelter);
                    return;
                }

                // Something else closed the panel, like a wolf or being knocked down. The game leaves a shelter behind
                // then that nobody paid for and that the other players wouldn't see.
                __instance.m_IsBuilding = false;
                __instance.m_SnowShelter = null;
                TerrainGrassModifier Grass = GameManager.GetTerrainGrassModifier();
                if (Grass)
                {
                    Grass.UndoLastOperation();
                }
                UnityEngine.Object.Destroy(Shelter.gameObject);
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_SnowShelterInteract), "InteractionFinished")]
        private static class Panel_SnowShelterInteract_InteractionFinished
        {
            // The panel has let go of the shelter when this is over
            private static void Prefix(Panel_SnowShelterInteract __instance, out SnowShelter __state)
            {
                __state = ModMain.IsMultiplayer() && __instance.m_IsRepairing ? __instance.m_SnowShelter : null;
            }

            private static void Postfix(SnowShelter __state)
            {
                string GUID = GetGUID(__state);
                if (GUID != "" && !__state.IsRuined())
                {
                    ClientSend.SendSnowShelterRepaired(GUID);
                }
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(SnowShelter), "DismantleFinished")]
        private static class SnowShelter_DismantleFinished
        {
            private static void Postfix(SnowShelter __instance)
            {
                string GUID = GetGUID(__instance);
                if (ModMain.IsMultiplayer() && GUID != "")
                {
                    s_Shelters.Remove(GUID);
                    ClientSend.SendSnowShelterRemoved(GUID);
                }
            }
        }

        // The server tells which shelters there are, the ones in the player's own save may be long gone
        [HarmonyLib.HarmonyPatch(typeof(SnowShelterManager), "DeserializeAll")]
        private static class SnowShelterManager_DeserializeAll
        {
            private static bool Prefix()
            {
                return !ModMain.IsMultiplayer();
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(SnowShelterManager), "ForceIntoSnowShelterSilent")]
        private static class SnowShelterManager_ForceIntoSnowShelterSilent
        {
            private static bool Prefix(Vector3 __0)
            {
                if (!ModMain.IsMultiplayer() || s_ByPass) { return true; }

                s_LoadedInside = true;
                s_LoadedInsideAsked = false;
                s_LoadedInsidePosition = __0;
                return false;
            }
        }
    }
}
