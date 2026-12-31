using Il2Cpp;
using SkyCoop;
using UnityEngine;

namespace SkyCoopClient
{
    // Snares on the ground are plain synced gears, the same as torches and flares, so their state lives in Style and FinishProcessTime.
    // The result is rolled once, by the player who sets the snare. Every client then shows it as soon as the server time reaches
    // FinishProcessTime, so the server needs no snare logic and unloaded scenes, sleeping and saves all work.
    public static class SnareSync
    {
        public const int c_StyleDefault = 0;
        public const int c_StyleSet = 1; // Set, but will never trigger.
        public const int c_StyleBroken = 2;
        public const int c_StyleWithRabbit = 3;
        public const int c_StyleSetWillBreak = 4; // Set, becomes broken at FinishProcessTime.
        public const int c_StyleSetWillCatch = 5; // Set, becomes WithRabbit at FinishProcessTime.

        private const int c_MaxRolls = 1000;
        private const float c_FallbackHoursBeforeRoll = 12f;

        private struct Record
        {
            public int m_InstanceID;
            public int m_Style;
            public float m_FinishAt;
        }

        // What the next SendDropItem of this snare should send.
        private static Record s_Pending;
        // State the last picked up snare had on the ground, to restore it if the player puts it back.
        private static Record s_Picked;

        private static string s_LastPickUpGUID = string.Empty;
        private static float s_LastPickUpFinishAt = 0;

        public static SnareState GetState(int Style, float FinishAt)
        {
            bool Finished = ModMain.Client != null && ModMain.Client.m_LastServerTime >= FinishAt;

            switch (Style)
            {
                case c_StyleSet:
                    return SnareState.Set;
                case c_StyleBroken:
                    return SnareState.Broken;
                case c_StyleWithRabbit:
                    return SnareState.WithRabbit;
                case c_StyleSetWillBreak:
                    return Finished ? SnareState.Broken : SnareState.Set;
                case c_StyleSetWillCatch:
                    return Finished ? SnareState.WithRabbit : SnareState.Set;
                default:
                    return SnareState.Default;
            }
        }

        // Player confirmed placing of the gear.
        public static void OnPlaced(GearItem Gear)
        {
            if (Gear == null || Gear.m_SnareItem == null) { return; }

            int ID = Gear.GetInstanceID();
            bool WasBroken = Gear.m_SnareItem.m_State == SnareState.Broken || (s_Picked.m_InstanceID == ID && s_Picked.m_Style == c_StyleBroken);

            s_Pending = WasBroken ? new Record { m_InstanceID = ID, m_Style = c_StyleBroken } : RollResult(Gear);
        }

        // Player picked the gear up from the ground, but then canceled inspecting or placing.
        public static void OnPutBack(GearItem Gear)
        {
            if (Gear == null || Gear.m_SnareItem == null) { return; }

            if (s_Picked.m_InstanceID == Gear.GetInstanceID())
            {
                s_Pending = s_Picked;
            }
        }

        public static void OnTakenToInventory()
        {
            s_Picked = new Record();
        }

        public static void BeforeSend(GearItem Gear, ref int Style, ref float FinishAt)
        {
            if (Gear.m_SnareItem == null) { return; }

            if (s_Pending.m_InstanceID == Gear.GetInstanceID())
            {
                Style = s_Pending.m_Style;
                FinishAt = s_Pending.m_FinishAt;
            }
            else
            {
                Style = Gear.m_SnareItem.m_State == SnareState.Broken ? c_StyleBroken : c_StyleDefault;
            }
            s_Pending = new Record();

            // Never save the snare as set: when such a snare is deserialized, the game does its own rolls and spawns its own rabbit.
            Gear.m_SnareItem.m_State = Style == c_StyleBroken ? SnareState.Broken : SnareState.Default;
        }

        public static void OnTryPickUp(Comps.DroppedGearVisual Visual)
        {
            s_LastPickUpGUID = Visual.m_GUID;
            s_LastPickUpFinishAt = Visual.m_FinishProcessAt;
        }

        public static void OnPickedUp(GearItem Gear, int Style, string GUID)
        {
            s_Picked = new Record();

            if (Gear == null || Gear.m_SnareItem == null) { return; }

            float FinishAt = GUID == s_LastPickUpGUID ? s_LastPickUpFinishAt : float.MaxValue;
            SnareState State = GetState(Style, FinishAt);

            Gear.m_SnareItem.SetState(State == SnareState.Broken ? SnareState.Broken : SnareState.Default);

            switch (State)
            {
                case SnareState.WithRabbit:
                    GiveRabbit();
                    break;
                case SnareState.Broken:
                    s_Picked = new Record { m_InstanceID = Gear.GetInstanceID(), m_Style = c_StyleBroken };
                    break;
                case SnareState.Set:
                    s_Picked = new Record { m_InstanceID = Gear.GetInstanceID(), m_Style = Style, m_FinishAt = FinishAt };
                    break;
            }
        }

        private static Record RollResult(GearItem Gear)
        {
            SnareItem Snare = Gear.m_SnareItem;
            Record Result = new Record { m_InstanceID = Gear.GetInstanceID(), m_Style = c_StyleSet };

            bool HasRabbits = GameManager.GetSpawnRegionManager() != null
                && GameManager.GetSpawnRegionManager().PointInsideSpawnRegion(Gear.transform.position, Snare.m_RabbitAssetReference) != null;

            float Hours = Snare.m_HoursBeforeRoll > 0 ? Snare.m_HoursBeforeRoll : c_FallbackHoursBeforeRoll;
            float CatchChance = HasRabbits ? ToPercent(Snare.m_ChanceSpawnCarcassOnRoll) : 0;
            float BreakChance = ToPercent(Snare.m_ChanceBreakOnRoll);

            for (int Roll = 1; Roll <= c_MaxRolls; Roll++)
            {
                if (UnityEngine.Random.Range(0f, 100f) < CatchChance)
                {
                    Result.m_Style = c_StyleSetWillCatch;
                }
                else if (UnityEngine.Random.Range(0f, 100f) < BreakChance)
                {
                    Result.m_Style = c_StyleSetWillBreak;
                }
                else
                {
                    continue;
                }
                Result.m_FinishAt = ModMain.Client.m_LastServerTime + Roll * Hours;
                break;
            }

            SkyCoop.Logger.Log($"[SnareSync] Snare set. HasRabbits {HasRabbits} Hours {Hours} CatchChance {CatchChance}% BreakChance {BreakChance}%");
            return Result;
        }

        // The game does not document if these chances are 0-1 or 0-100, so accept both.
        private static float ToPercent(float Chance)
        {
            return Chance <= 1f ? Chance * 100f : Chance;
        }

        // Carcasses can't be harvested in multiplayer, so give what harvesting would give.
        private static void GiveRabbit()
        {
            string Meat = "GEAR_RawMeatRabbit";
            string Hide = "GEAR_RabbitPelt";
            string Gut = "GEAR_Gut";
            int HideUnits = 1;
            int GutUnits = 1;

            GearItem Carcass = AssetManager.GetGearPrefab("GEAR_RabbitCarcass");
            BodyHarvest Harvest = Carcass ? Carcass.GetComponent<BodyHarvest>() : null;
            if (Harvest)
            {
                if (Harvest.m_MeatPrefab) { Meat = Harvest.m_MeatPrefab.name; }
                if (Harvest.m_HidePrefab) { Hide = Harvest.m_HidePrefab.name; }
                if (Harvest.m_GutPrefab) { Gut = Harvest.m_GutPrefab.name; }
                HideUnits = Harvest.m_HideAvailableUnits;
                GutUnits = Harvest.m_GutAvailableUnits;
            }

            GiveItem(Meat, 1);
            GiveItem(Hide, HideUnits);
            GiveItem(Gut, GutUnits);
        }

        private static void GiveItem(string GearName, int Units)
        {
            if (Units <= 0) { return; }

            GearItem Given = PlayersManager.GiveItemToPlayer(GearName, Units);
            if (Given)
            {
                HUDMessage.AddMessage($"{Given.DisplayName} x{Units}", false, false);
            }
        }

        public static void ApplyVisual(SnareItem Snare, SnareState State)
        {
            Snare.m_State = State;
            GameObject Active = GetMesh(Snare, State);

            foreach (SnareState Other in new SnareState[] { SnareState.Default, SnareState.Set, SnareState.Broken, SnareState.WithRabbit })
            {
                GameObject Mesh = GetMesh(Snare, Other);
                if (Mesh && Mesh != Active)
                {
                    Mesh.SetActive(false);
                }
            }
            if (Active)
            {
                Active.SetActive(true);
            }
        }

        private static GameObject GetMesh(SnareItem Snare, SnareState State)
        {
            switch (State)
            {
                case SnareState.Set:
                    return Snare.m_TrapSetMesh;
                case SnareState.Broken:
                    return Snare.m_TrapBrokenMesh;
                case SnareState.WithRabbit:
                    return Snare.m_TrapWithRabbitMesh;
                default:
                    return Snare.m_TrapDefaultMesh;
            }
        }

        private static void UpdateDropped(SnareItem Snare, Comps.DroppedGearVisual Dropped)
        {
            SnareState State = GetState(Dropped.m_Style, Dropped.m_FinishProcessAt);
            if (Snare.m_State != State)
            {
                ApplyVisual(Snare, State);
            }

            string Name = Dropped.m_LocalizedName.Split('\n')[0];
            switch (State)
            {
                case SnareState.Set:
                    Name += "\nSet";
                    break;
                case SnareState.Broken:
                    Name += "\nBroken";
                    break;
                case SnareState.WithRabbit:
                    Name += "\nRabbit caught";
                    break;
            }
            if (Dropped.m_LocalizedName != Name)
            {
                Dropped.m_LocalizedName = Name;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(SnareItem), "Start")]
        private static class SnareItem_Start
        {
            internal static bool Prefix(SnareItem __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                return __instance.gameObject.GetComponent<Comps.DroppedGearVisual>() == null;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(SnareItem), "Update")]
        private static class SnareItem_Update
        {
            internal static bool Prefix(SnareItem __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                Comps.DroppedGearVisual Dropped = __instance.gameObject.GetComponent<Comps.DroppedGearVisual>();
                if (Dropped)
                {
                    UpdateDropped(__instance, Dropped);
                }
                // The game's own rolls would spawn a rabbit that exists only for this player.
                return false;
            }
        }
    }
}
