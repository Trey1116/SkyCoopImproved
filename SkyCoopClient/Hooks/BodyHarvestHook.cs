using Il2Cpp;
using SkyCoop;
using SkyCoopServer;
using UnityEngine;

namespace SkyCoopClient
{
    // Cutting up a carcass skips time in the original game. The server owns the clock here, so do it the same way
    // as breaking down and crafting: a fifth of the in-game time, in real time, faster once everyone is busy.
    public static class BodyHarvestHook
    {
        private const float c_DurationScale = 0.2f;
        private const float c_NormalTimeScale = 12f; // In-game seconds per real second
        private static float s_LastDurationMinutes = 0;

        private static float GetRealSeconds()
        {
            return s_LastDurationMinutes * 60f / c_NormalTimeScale;
        }

        // Called by both harvesting and quartering. Skill progress uses the original duration, it is stored before this.
        [HarmonyLib.HarmonyPatch(typeof(Panel_BodyHarvest), "AccelerateTimeOfDay")]
        private static class Panel_BodyHarvest_AccelerateTimeOfDay
        {
            private static void Prefix(Panel_BodyHarvest __instance, ref int minutes)
            {
                if (!ModMain.IsMultiplayer()) { return; }

                minutes = Mathf.Max(1, Mathf.RoundToInt(minutes * c_DurationScale));
                s_LastDurationMinutes = minutes;
                __instance.m_TotalHarvestTimeSeconds = GetRealSeconds() * 1.003f;
            }
        }

        // Picks the in-game time when the tool breaks, based on the original duration
        [HarmonyLib.HarmonyPatch(typeof(Panel_BodyHarvest), "DetermineTimeForToolBreak")]
        private static class Panel_BodyHarvest_DetermineTimeForToolBreak
        {
            private static void Postfix(Panel_BodyHarvest __instance)
            {
                if (!ModMain.IsMultiplayer() || float.IsInfinity(__instance.m_TimeForToolToBreak)) { return; }

                float Now = GameManager.GetUniStorm().m_ElapsedHours + GameManager.GetUniStorm().m_ElapsedHoursAccumulator;
                __instance.m_TimeForToolToBreak = Now + (__instance.m_TimeForToolToBreak - Now) * c_DurationScale;
            }
        }

        // Show how long it is really going to take. The limit is scaled as well, only for picking the color of the text.
        [HarmonyLib.HarmonyPatch(typeof(Panel_BodyHarvest), "RefreshEstimatedTimeLabel")]
        private static class Panel_BodyHarvest_RefreshEstimatedTimeLabel
        {
            private static void Prefix(Panel_BodyHarvest __instance, ref (float, float) __state)
            {
                __state = (__instance.m_HarvestTimeMinutes, __instance.m_MaxTimeHours);
                if (!ModMain.IsMultiplayer()) { return; }

                __instance.m_HarvestTimeMinutes *= c_DurationScale;
                __instance.m_MaxTimeHours *= c_DurationScale;
            }

            private static void Postfix(Panel_BodyHarvest __instance, (float, float) __state)
            {
                __instance.m_HarvestTimeMinutes = __state.Item1;
                __instance.m_MaxTimeHours = __state.Item2;
            }
        }

        private static void SetDuration(Panel_BodyHarvest Panel, float RealSeconds)
        {
            float Progress = Mathf.Clamp01(Panel.m_HarvestTimeSeconds / Panel.m_TotalHarvestTimeSeconds);

            Panel.m_TotalHarvestTimeSeconds = RealSeconds;
            Panel.m_HarvestTimeSeconds = RealSeconds * Progress;
        }

        public static void SpeedUp()
        {
            Panel_BodyHarvest Panel = InterfaceManager.GetPanel<Panel_BodyHarvest>();
            if (Panel && Panel.IsAcceleratingTime())
            {
                float RealSeconds = GetRealSeconds() / DataStr.c_SpeedUpTimeScale;

                if (Panel.m_TotalHarvestTimeSeconds != RealSeconds)
                {
                    SetDuration(Panel, RealSeconds);
                    GameManager.GetTimeOfDayComponent().Accelerate(DataStr.c_SpeedUpRealSecondsDuration, DataStr.c_SpeedUpHours, false);
                    SkyCoop.Logger.Log("Carcass harvesting speedup");
                }
            }
        }

        public static void SlowDown()
        {
            Panel_BodyHarvest Panel = InterfaceManager.GetPanel<Panel_BodyHarvest>();
            if (Panel && Panel.IsAcceleratingTime())
            {
                float RealSeconds = GetRealSeconds() * 1.003f;

                if (Panel.m_TotalHarvestTimeSeconds != RealSeconds)
                {
                    SetDuration(Panel, RealSeconds);
                    GameManager.GetTimeOfDayComponent().Accelerate(RealSeconds, s_LastDurationMinutes / 60f, false);
                    SkyCoop.Logger.Log("Carcass harvesting slowdown");
                }
            }
        }
    }
}
