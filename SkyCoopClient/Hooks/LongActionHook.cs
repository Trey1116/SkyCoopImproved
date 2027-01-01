using Il2Cpp;
using SkyCoop;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SkyCoopClient
{
    // Long actions (crafting, reading, repairs, carcasses, breaking down, every progress bar that skips time) call
    // TimeOfDay.Accelerate. The server owns the clock, so here the clock doesn't move for them. Each player finishes
    // the action alone, in the few real seconds the game gives it, and only pays the hunger, thirst, fatigue and cold
    // of the hours it stands for. Sleeping and passing time still move the shared clock, see SleepHook.
    public static class LongActionHook
    {
        // An action costs a fifth of its original time, unless something already shortened it or needs the whole time.
        public const float c_DurationScale = 0.2f;

        // At exactly 1 the game thinks no time is being skipped, and hides the progress bar and the Cancel button.
        private const float c_ActionTimeScale = 1.003f;

        // Real seconds after the end of an action before a time scale that it left behind is put back.
        private const float c_LeftBehindSeconds = 2f;

        private static float s_Hours = 0; // What the game wanted to skip
        private static float s_ChargedHours = 0;
        private static float s_RealSeconds = 0;
        private static float s_ElapsedSeconds = 0;
        private static bool s_Running = false; // False while paused
        private static int s_KeepHoursFrame = -1;
        private static bool s_ByPass = false;

        // The next action that starts in this frame costs exactly the hours it asks for.
        public static void KeepHours()
        {
            s_KeepHoursFrame = Time.frameCount;
        }

        public static bool IsWorking()
        {
            return s_Running && s_ElapsedSeconds < s_RealSeconds;
        }

        // For sleeping and passing time, which do move the clock.
        public static void AccelerateSharedTime(Rest Rest, int Minutes, float RealSeconds)
        {
            s_ByPass = true;
            try
            {
                Rest.AccelerateTimeOfDay(Minutes, RealSeconds, false);
            }
            finally
            {
                s_ByPass = false;
            }
        }

        // How many in-game minutes of the action fit into one minute on the clock.
        public static float GetCompression()
        {
            if (s_RealSeconds <= 0) { return 1f; }

            return Mathf.Max(1f, GetClockScale() * s_Hours / s_RealSeconds);
        }

        // Real seconds of one in-game hour
        private static float GetClockScale()
        {
            return GameManager.GetUniStorm().m_DayLength / 24f;
        }

        [HarmonyLib.HarmonyPatch(typeof(TimeOfDay), "Accelerate", new System.Type[] { typeof(float), typeof(float), typeof(bool) })]
        private static class TimeOfDay_Accelerate
        {
            private static bool Prefix(TimeOfDay __instance, float realTimeSeconds, float gameTimeHours)
            {
                if (!ModMain.IsMultiplayer() || s_ByPass) { return true; }

                bool Keep = s_KeepHoursFrame == Time.frameCount;
                s_KeepHoursFrame = -1;

                s_Hours = Mathf.Max(0, gameTimeHours);
                s_ChargedHours = s_Hours * (Keep ? 1f : c_DurationScale) * Settings.m_Options.m_LongActionCost / 100f;
                s_RealSeconds = realTimeSeconds;
                s_ElapsedSeconds = 0;

                __instance.SetDayLengthScale(c_ActionTimeScale); // Starts it, see below
                SkyCoop.Logger.Log($"Long action: {s_Hours * 60f:0} minutes in {s_RealSeconds:0.0} seconds, costs {s_ChargedHours * 60f:0} minutes");
                return false;
            }
        }

        // The game puts the scale back when an action ends or is paused, and sets ours again when it resumes.
        [HarmonyLib.HarmonyPatch(typeof(TimeOfDay), "SetDayLengthScale")]
        private static class TimeOfDay_SetDayLengthScale
        {
            private static void Postfix(float scale)
            {
                s_Running = ModMain.IsMultiplayer() && Mathf.Approximately(scale, c_ActionTimeScale) && s_RealSeconds > 0;
            }
        }

        // The needs all read the time scale themselves. Only they see the skipped time, so that fires, food, weather and
        // animals stay on the shared clock.
        [HarmonyLib.HarmonyPatch]
        private static class Needs_Update
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return HarmonyLib.AccessTools.Method(typeof(Hunger), "Update");
                yield return HarmonyLib.AccessTools.Method(typeof(Thirst), "Update");
                yield return HarmonyLib.AccessTools.Method(typeof(Fatigue), "Update");
                yield return HarmonyLib.AccessTools.Method(typeof(Freezing), "Update");
                yield return HarmonyLib.AccessTools.Method(typeof(Condition), "Update");
            }

            private static void Prefix(out float __state)
            {
                __state = 0;
                if (!IsWorking() || s_ChargedHours <= 0) { return; }

                UniStormWeatherSystem Uni = GameManager.GetUniStorm();
                float Scale = s_RealSeconds / (s_ChargedHours * GetClockScale());
                if (Scale < Uni.m_DayLengthScale)
                {
                    __state = Uni.m_DayLengthScale;
                    Uni.m_DayLengthScale = Scale;
                }
            }

            private static void Postfix(float __state)
            {
                if (__state > 0)
                {
                    GameManager.GetUniStorm().m_DayLengthScale = __state;
                }
            }
        }

        // Crafting already uses shortened blueprints
        [HarmonyLib.HarmonyPatch(typeof(Panel_Crafting), "CraftingStart")]
        private static class Panel_Crafting_CraftingStart
        {
            private static void Prefix()
            {
                KeepHours();
            }
        }

        // More hours of fishing catch more fish, so they have to cost more as well
        [HarmonyLib.HarmonyPatch(typeof(IceFishingHole), "StartActiveFishing")]
        private static class IceFishingHole_StartActiveFishing
        {
            private static void Prefix()
            {
                KeepHours();
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_Milling), "RefreshSelected")]
        private static class Panel_Milling_RefreshSelected
        {
            // Show how long it is really going to take
            private static void Postfix(Panel_Milling __instance)
            {
                if (!ModMain.IsMultiplayer() || __instance.m_Millables == null || __instance.m_SelectedIndex >= __instance.m_Millables.Count) { return; }

                GearItem Gear = __instance.GetSelected();
                if (!Gear || !Gear.m_Millable || !__instance.m_TimeRequiredLabel) { return; }

                Millable Millable = Gear.m_Millable;
                float Minutes = Gear.m_WornOut ? Millable.m_RecoveryDurationMinutes * (1f - Millable.m_RestorationProgress) : Millable.m_RepairDurationMinutes;

                __instance.m_TimeRequiredLabel.text = Utils.FormatDisplayTimeMinutes(Mathf.Max(1, Mathf.RoundToInt(Minutes * c_DurationScale)), true);
            }
        }

        public static void LateUpdate()
        {
            if (!s_Running) { return; }

            if (!ModMain.IsMultiplayer() || !GameManager.m_TimeOfDay)
            {
                Stop();
                return;
            }

            s_ElapsedSeconds += Time.deltaTime;

            // The object doing the action can be gone, for example after a scene change. The HUD would keep showing its
            // time popup, with a Cancel button that no longer belongs to anything.
            if (s_ElapsedSeconds > s_RealSeconds + c_LeftBehindSeconds)
            {
                SkyCoop.Logger.Log("Long action never ended, time scale restored");
                Stop();
            }
        }

        // For an action that is gone without putting the scale back.
        public static void Stop()
        {
            if (!s_Running) { return; }

            s_Running = false;
            if (GameManager.m_TimeOfDay)
            {
                GameManager.m_TimeOfDay.SetDayLengthScale(1f);
            }
        }
    }
}
