using Il2Cpp;
using SkyCoop;
using UnityEngine;

namespace SkyCoopClient
{
    // Cutting up a carcass costs a fifth of its original time, like the other long actions. See LongActionHook.
    public static class BodyHarvestHook
    {
        // Part of the progress bar after which the tool breaks
        private static float s_ToolBreaksAt = float.PositiveInfinity;

        // Called by both harvesting and quartering. Skill progress uses the original duration, it is stored before this.
        [HarmonyLib.HarmonyPatch(typeof(Panel_BodyHarvest), "AccelerateTimeOfDay")]
        private static class Panel_BodyHarvest_AccelerateTimeOfDay
        {
            private static void Prefix(ref int minutes)
            {
                if (!ModMain.IsMultiplayer()) { return; }

                minutes = Mathf.Max(1, Mathf.RoundToInt(minutes * LongActionHook.c_DurationScale));
                LongActionHook.KeepHours();
            }
        }

        // The game picks a time on the clock when the tool breaks, but the clock doesn't move for this action.
        [HarmonyLib.HarmonyPatch(typeof(Panel_BodyHarvest), "DetermineTimeForToolBreak")]
        private static class Panel_BodyHarvest_DetermineTimeForToolBreak
        {
            private static void Postfix(Panel_BodyHarvest __instance, int duration)
            {
                s_ToolBreaksAt = float.PositiveInfinity;
                if (!ModMain.IsMultiplayer() || float.IsInfinity(__instance.m_TimeForToolToBreak)) { return; }

                float Now = GameManager.GetUniStorm().m_ElapsedHours + GameManager.GetUniStorm().m_ElapsedHoursAccumulator;
                s_ToolBreaksAt = Mathf.Clamp01((__instance.m_TimeForToolToBreak - Now) * 60f / Mathf.Max(1, duration));
                __instance.m_TimeForToolToBreak = float.PositiveInfinity;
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

                __instance.m_HarvestTimeMinutes *= LongActionHook.c_DurationScale;
                __instance.m_MaxTimeHours *= LongActionHook.c_DurationScale;
            }

            private static void Postfix(Panel_BodyHarvest __instance, (float, float) __state)
            {
                __instance.m_HarvestTimeMinutes = __state.Item1;
                __instance.m_MaxTimeHours = __state.Item2;
            }
        }

        public static void LateUpdate()
        {
            if (float.IsInfinity(s_ToolBreaksAt)) { return; }

            Panel_BodyHarvest Panel = InterfaceManager.GetPanel<Panel_BodyHarvest>();
            if (!Panel || !Panel.IsAcceleratingTime())
            {
                s_ToolBreaksAt = float.PositiveInfinity;
                return;
            }

            if (Panel.m_HarvestTimeSeconds >= s_ToolBreaksAt * Panel.m_TotalHarvestTimeSeconds)
            {
                s_ToolBreaksAt = float.PositiveInfinity;
                Panel.m_TimeForToolToBreak = 0; // Long ago, so the game breaks it in the next frame
            }
        }
    }
}
