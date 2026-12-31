using Il2Cpp;
using SkyCoop;
using SkyCoopServer;
using System.Globalization;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace SkyCoopClient
{
    // Every player runs the game's own fishing holes. A hole is locked on the server while somebody uses it, and that
    // player sends how it looks once done. In between freezing and tip-ups run on the shared clock by themselves.
    public static class IceFishingHook
    {
        private const float c_IdleSecondsBeforeRelease = 0.25f;
        private const float c_AnswerTimeoutSeconds = 1f;

        private static bool s_ByPass = false;

        // Hole the local player is using, locked on the server
        private static IceFishingHole s_Used = null;
        private static bool s_HasUsed = false;
        private static float s_IdleSince = 0;

        private static float s_WaitingForAnswerUntil = 0;

        // Holes are part of the scene, so their position is the same for everyone. Not all of them have to have a GUID.
        public static string GetGUID(IceFishingHole Hole)
        {
            Vector3 Position = Hole.transform.position;
            return string.Format(CultureInfo.InvariantCulture, "IceHole_{0:F2}_{1:F2}_{2:F2}", Position.x, Position.y, Position.z);
        }

        private static IceFishingHole Find(string GUID)
        {
            foreach (IceFishingHole Hole in IceFishingHole.s_IceFishingHoles)
            {
                if (Hole && GetGUID(Hole) == GUID)
                {
                    return Hole;
                }
            }
            return null;
        }

        private static bool IsInUse(IceFishingHole Hole)
        {
            if (Hole.m_State == FishingState.ActiveFishing) { return true; }

            Panel_IceFishing Fishing = InterfaceManager.GetPanel<Panel_IceFishing>();
            if (Fishing && Fishing.m_IceFishingHole == Hole) { return true; }

            // Without a tool this panel closes at once and keeps the hole
            Panel_IceFishingHoleClear Clear = InterfaceManager.GetPanel<Panel_IceFishingHoleClear>();
            return Clear && Clear.m_IceFishingHole == Hole && (Clear.IsEnabled() || Clear.IsClearingIce());
        }

        public static void LateUpdate()
        {
            if (!s_HasUsed) { return; }

            if (!ModMain.IsMultiplayer())
            {
                s_HasUsed = false;
                s_Used = null;
                return;
            }

            if (!s_Used) // The scene is gone
            {
                s_HasUsed = false;
                s_Used = null;
                ClientSend.SendFinishInteract();
                return;
            }

            if (IsInUse(s_Used))
            {
                s_IdleSince = Time.realtimeSinceStartup;
                return;
            }

            if (Time.realtimeSinceStartup - s_IdleSince < c_IdleSecondsBeforeRelease) { return; }

            IceFishingHole Hole = s_Used;
            s_HasUsed = false;
            s_Used = null;

            Hole.PauseFreezing = false;
            ClientSend.SendIceHoleState(GetState(Hole));
            ClientSend.SendFinishInteract();
        }

        public static void OnInteractAllowed(IceFishingHole Hole)
        {
            s_WaitingForAnswerUntil = 0;

            if (s_HasUsed) { return; }

            if (!Hole)
            {
                ClientSend.SendFinishInteract();
                return;
            }

            s_Used = Hole;
            s_HasUsed = true;
            s_IdleSince = Time.realtimeSinceStartup;

            s_ByPass = true;
            try
            {
                Hole.PerformInteraction();
            }
            finally
            {
                s_ByPass = false;
            }
        }

        private static IceHoleState GetState(IceFishingHole Hole)
        {
            IceHoleState State = new IceHoleState();
            State.GUID = GetGUID(Hole);
            State.Frozen = Hole.NormalizedFrozen;
            State.MinutesSinceClearing = Hole.m_MinutesSinceLastClearing;

            if (Hole.m_State == FishingState.PassiveFishing && Hole.m_ActiveTipup)
            {
                State.HasTipup = true;
                WriteGear(Hole.m_ActiveTipup, null, out string TipupAsset, out string TipupData);
                WriteGear(Hole.m_SelectedBait, Hole.m_SerializedBait, out string BaitAsset, out string BaitData);
                WriteGear(Hole.m_SelectedLure, Hole.m_SerializedLure, out string LureAsset, out string LureData);
                State.TipupAsset = TipupAsset;
                State.TipupData = TipupData;
                State.BaitAsset = BaitAsset;
                State.BaitData = BaitData;
                State.LureAsset = LureAsset;
                State.LureData = LureData;

                CatchParameters Catch = Hole.m_NextCatch;
                State.MinutesToCatch = Hole.HasCaughtFish ? 0 : Catch.m_MinutesToNextCatch;
                State.MaxTimeModifier = Hole.m_CatchMaxTimeModifier;
                State.SnapLine = Catch.m_SnapLine;
                State.FishAsset = Catch.m_FishReference != null ? Catch.m_FishReference.AssetGUID : "";
                State.FishMinWeight = Catch.m_FishMinWeightModifier;
                State.FishWeightScale = Catch.m_FishWeightScale;
                State.FishHealthRoll = Catch.m_FishHealthRoll;
                State.FishWeightRoll = Catch.m_FishWeightRoll;
            }
            State.Sanitize();
            return State;
        }

        public static void HandleState(IceHoleState State, float ElapsedHours)
        {
            IceFishingHole Hole = Find(State.GUID);
            if (!Hole)
            {
                SkyCoop.Logger.Log($"[IceFishingHook] {State.GUID} not found");
                return;
            }
            // Ours is sent when we are done with it
            if ((s_HasUsed && s_Used == Hole) || IsInUse(Hole)) { return; }

            float ElapsedMinutes = ElapsedHours * 60f;
            float Frozen = State.Frozen;
            float MinutesSinceClearing = State.MinutesSinceClearing;
            IceFishingSync.Freeze(ref Frozen, ref MinutesSinceClearing, ElapsedMinutes, Hole.m_MinutesBeforeFreezingStartsAfterClearing, Hole.m_FreezePercentPerGameHour);

            RemoveTackle(Hole);

            Hole.m_State = FishingState.Idle;
            Hole.HasCaughtFish = false;
            Hole.m_NextCatch.ResetParameters();
            Hole.m_MinutesSinceLastClearing = MinutesSinceClearing;

            if (State.HasTipup)
            {
                PlaceTipup(Hole, State, ElapsedMinutes);
            }
            // After the tip-up, its animation shows how frozen the hole is
            Hole.SetNormalizedFrozen(Frozen);
        }

        private static void PlaceTipup(IceFishingHole Hole, IceHoleState State, float ElapsedMinutes)
        {
            SerializedTackle Tipup = ReadGear(State.TipupAsset, State.TipupData);
            GearItem Gear = Tipup != null ? GearItem.InstantiateAndDeserializeGearItem(Tipup.m_AssetReference, Tipup.m_GearItemData, Hole.transform, false, false) : null;
            if (!Gear)
            {
                SkyCoop.Logger.Log($"[IceFishingHook] Failed to create the tip-up of {State.GUID}");
                return;
            }

            Hole.SetActiveTipup(Gear);
            Gear.gameObject.SetActive(false);
            Hole.SetTipupAnimationTrigger(false);

            Hole.m_SerializedBait = ReadGear(State.BaitAsset, State.BaitData);
            Hole.m_SerializedLure = ReadGear(State.LureAsset, State.LureData);
            Hole.m_CatchMaxTimeModifier = State.MaxTimeModifier;

            CatchParameters Catch = Hole.m_NextCatch;
            Catch.m_MinutesToNextCatch = State.MinutesToCatch;
            Catch.m_SnapLine = State.SnapLine;
            Catch.m_FishReference = !string.IsNullOrEmpty(State.FishAsset) ? new AssetReference(State.FishAsset) : null;
            Catch.m_FishMinWeightModifier = State.FishMinWeight;
            Catch.m_FishWeightScale = State.FishWeightScale;
            Catch.m_FishHealthRoll = State.FishHealthRoll;
            Catch.m_FishWeightRoll = State.FishWeightRoll;

            Hole.m_State = FishingState.PassiveFishing;
            Hole.UpdateFishing(ElapsedMinutes);
        }

        private static void RemoveTackle(IceFishingHole Hole)
        {
            GearItem Bait = Hole.m_SelectedBait;
            GearItem Lure = Hole.m_SelectedLure;
            GearItem Tipup = Hole.m_ActiveTipup;

            Hole.SetSelectedBait(null);
            Hole.SetSelectedLure(null);
            Hole.SetActiveTipup(null);
            Hole.m_SerializedBait = null;
            Hole.m_SerializedLure = null;

            DestroyIfInHole(Hole, Bait);
            DestroyIfInHole(Hole, Lure);
            DestroyIfInHole(Hole, Tipup);
        }

        // After normal fishing the hole still points at the bait and lure in the player's inventory
        private static void DestroyIfInHole(IceFishingHole Hole, GearItem Gear)
        {
            if (Gear && Gear.transform.parent == Hole.transform)
            {
                GearManager.DestroyGearObject(Gear.gameObject);
            }
        }

        private static void WriteGear(GearItem Gear, SerializedTackle Serialized, out string Asset, out string Data)
        {
            Asset = "";
            Data = "";
            if (Gear)
            {
                Asset = Gear.GearItemData.PrefabReference.AssetGUID;
                Data = Utils.SerializeObject(Gear.Serialize());
            }
            else if (Serialized != null && Serialized.m_AssetReference != null)
            {
                Asset = Serialized.m_AssetReference.AssetGUID;
                Data = Utils.SerializeObject(Serialized.m_GearItemData);
            }
        }

        private static SerializedTackle ReadGear(string Asset, string Data)
        {
            if (string.IsNullOrEmpty(Asset) || string.IsNullOrEmpty(Data)) { return null; }

            SerializedTackle Tackle = new SerializedTackle();
            Tackle.m_AssetReference = new AssetReference(Asset);
            Tackle.m_GearItemData = Utils.DeserializeObject<GearItemSaveDataProxy>(Data);
            return Tackle;
        }

        [HarmonyLib.HarmonyPatch(typeof(IceFishingHole), "PerformInteraction")]
        private static class IceFishingHole_PerformInteraction
        {
            private static bool Prefix(IceFishingHole __instance)
            {
                if (!ModMain.IsMultiplayer() || s_ByPass) { return true; }

                if (s_HasUsed || Time.realtimeSinceStartup < s_WaitingForAnswerUntil) { return false; }

                s_WaitingForAnswerUntil = Time.realtimeSinceStartup + c_AnswerTimeoutSeconds;
                PlayersManager.s_LastTryInteractionComponent = __instance;
                ClientSend.SendTryInteract(GetGUID(__instance), true);
                return false;
            }
        }

        // Fishing for an hour takes less than an hour here, but should catch as much
        [HarmonyLib.HarmonyPatch(typeof(IceFishingHole), "UpdateFishing")]
        private static class IceFishingHole_UpdateFishing
        {
            private static void Prefix(IceFishingHole __instance, ref float timePassedInMinutes)
            {
                if (!ModMain.IsMultiplayer() || __instance.m_State != FishingState.ActiveFishing) { return; }

                timePassedInMinutes *= LongActionHook.GetProgressBarCompression();
            }
        }

        // The server tells how the holes look, everything else is frozen shut
        [HarmonyLib.HarmonyPatch(typeof(IceFishingHole), "DeserializeAll")]
        private static class IceFishingHole_DeserializeAll
        {
            private static bool Prefix()
            {
                return !ModMain.IsMultiplayer();
            }
        }
    }
}
