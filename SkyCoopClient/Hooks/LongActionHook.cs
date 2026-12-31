using Il2Cpp;
using SkyCoop;
using SkyCoopServer;
using UnityEngine;

namespace SkyCoopClient
{
    // Milling, mapping with charcoal, ropes, snow shelters and progress bars that skip time (clearing ice, fishing,
    // rock caches, taking a campfire apart) speed up the local clock on their own. The server owns the clock here, so
    // they work the same way as breaking down and crafting: a fifth of the in-game time, in real time, faster once
    // everyone is busy.
    public static class LongActionHook
    {
        private const float c_DurationScale = 0.2f;
        private const float c_NormalTimeScale = 12f; // In-game seconds per real second
        private const float c_ClockMargin = 1.003f; // Same as the other actions, the game only sees sped up time when it isn't exactly 1

        // The server skips 20 in-game minutes at once when everyone is busy, too much for just a short progress bar.
        private const float c_MinRealSecondsToShare = 10f;

        private const float c_NewActionSeconds = 1f;

        // One action that calls TimeOfDay.Accelerate itself, then counts real seconds up to a duration.
        private abstract class LongAction
        {
            public abstract string Name { get; }
            // Points at the object doing the action. False when nothing is in progress.
            public abstract bool FindActive();
            // The object is gone after a scene change, or was used up by the action.
            public abstract bool Exists { get; }
            public abstract float Duration { get; set; }
            public abstract float Elapsed { get; set; }
            // Set when starting the action doesn't write a new duration, so ours has to be undone afterwards.
            public virtual bool RestoreDuration => true;
            public virtual bool IsPaused => false;
            public virtual void OnClockChanged() { }
        }

        private class ProgressBarAction : LongAction
        {
            private Panel_GenericProgressBar m_Panel = null;

            public override string Name => "Progress bar";
            public override bool FindActive()
            {
                m_Panel = InterfaceManager.GetPanel<Panel_GenericProgressBar>();
                return m_Panel && m_Panel.m_TimeAccelerated;
            }
            public override bool Exists => m_Panel;
            public override float Duration { get => m_Panel.m_ProgressBarDurationSeconds; set => m_Panel.m_ProgressBarDurationSeconds = value; }
            public override float Elapsed { get => m_Panel.m_ProgressBarElapsedSeconds; set => m_Panel.m_ProgressBarElapsedSeconds = value; }
            public override bool RestoreDuration => false;
            public override bool IsPaused => m_Panel.IsPaused();
            // Applied again when the bar is resumed
            public override void OnClockChanged()
            {
                m_Panel.m_DayLengthScaleAccelerated = GameManager.GetTimeOfDayComponent().GetDayLengthScale();
            }
        }

        private class MillingAction : LongAction
        {
            private Panel_Milling m_Panel = null;

            public override string Name => "Milling";
            public override bool FindActive()
            {
                m_Panel = InterfaceManager.GetPanel<Panel_Milling>();
                return m_Panel && m_Panel.IsAcceleratingTime();
            }
            public override bool Exists => m_Panel;
            public override float Duration { get => m_Panel.m_RepairRealTimeSeconds; set => m_Panel.m_RepairRealTimeSeconds = value; }
            public override float Elapsed { get => m_Panel.m_RealTimeCraftingElapsed; set => m_Panel.m_RealTimeCraftingElapsed = value; }
        }

        private class ShelterBuildAction : LongAction
        {
            private Panel_SnowShelterBuild m_Panel = null;

            public override string Name => "Snow shelter building";
            public override bool FindActive()
            {
                m_Panel = InterfaceManager.GetPanel<Panel_SnowShelterBuild>();
                return m_Panel && m_Panel.IsAcceleratingTime();
            }
            public override bool Exists => m_Panel;
            public override float Duration { get => m_Panel.m_RealtimeSecondsToBuild; set => m_Panel.m_RealtimeSecondsToBuild = value; }
            public override float Elapsed { get => m_Panel.m_RealtimeSecondsSpentBuilding; set => m_Panel.m_RealtimeSecondsSpentBuilding = value; }
        }

        private class ShelterInteractAction : LongAction
        {
            private Panel_SnowShelterInteract m_Panel = null;

            public override string Name => "Snow shelter repair";
            public override bool FindActive()
            {
                m_Panel = InterfaceManager.GetPanel<Panel_SnowShelterInteract>();
                return m_Panel && m_Panel.IsAcceleratingTime();
            }
            public override bool Exists => m_Panel;
            public override float Duration { get => m_Panel.m_RealtimeSecondsToRepairOrDismantle; set => m_Panel.m_RealtimeSecondsToRepairOrDismantle = value; }
            public override float Elapsed { get => m_Panel.m_RealtimeSecondsElapsed; set => m_Panel.m_RealtimeSecondsElapsed = value; }
        }

        private class CharcoalAction : LongAction
        {
            private CharcoalItem m_Charcoal = null;

            public override string Name => "Charcoal mapping";
            public override bool FindActive()
            {
                CharcoalItem InUse = CharcoalItem.m_CharcoalItemInUseForSurvey;
                if (!InUse || !InUse.m_IsActive)
                {
                    return false;
                }
                m_Charcoal = InUse;
                return true;
            }
            public override bool Exists => m_Charcoal;
            public override float Duration { get => m_Charcoal.m_SurveyRealSeconds; set => m_Charcoal.m_SurveyRealSeconds = value; }
            public override float Elapsed { get => m_Charcoal.m_TimeSpentSurveying; set => m_Charcoal.m_TimeSpentSurveying = value; }
        }

        private class RopeAction : LongAction
        {
            private RopeAnchorPoint m_Anchor = null;

            public override string Name => "Rope";
            public override bool FindActive()
            {
                Panel_HUD HUD = InterfaceManager.GetPanel<Panel_HUD>();
                RopeAnchorPoint InUse = HUD && HUD.m_AccelTimePopup ? HUD.m_AccelTimePopup.m_ActiveRopeAnchorPoint : null;
                if (!InUse || !InUse.m_TimeAccelerated)
                {
                    return false;
                }
                m_Anchor = InUse;
                return true;
            }
            public override bool Exists => m_Anchor;
            public override float Duration { get => m_Anchor.m_ProgressBarDurationSeconds; set => m_Anchor.m_ProgressBarDurationSeconds = value; }
            public override float Elapsed { get => m_Anchor.m_ActionTimerSeconds; set => m_Anchor.m_ActionTimerSeconds = value; }
        }

        private static readonly LongAction[] s_Actions = new LongAction[]
        {
            new ProgressBarAction(),
            new MillingAction(),
            new ShelterBuildAction(),
            new ShelterInteractAction(),
            new CharcoalAction(),
            new RopeAction(),
        };

        private static LongAction s_Current = null;
        private static float s_OriginalDuration = 0;
        private static float s_RealSeconds = 0; // At normal speed
        private static float s_RequestedTotalHours = 0; // What the game wanted to skip
        private static bool s_Fast = false;

        // In-game hours of the last TimeOfDay.Accelerate since the previous frame, 0 if there was none.
        private static float s_RequestedHours = 0;

        [HarmonyLib.HarmonyPatch(typeof(TimeOfDay), "Accelerate", new System.Type[] { typeof(float), typeof(float), typeof(bool) })]
        private static class TimeOfDay_Accelerate
        {
            private static void Prefix(float gameTimeHours)
            {
                s_RequestedHours = gameTimeHours;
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

        // How many in-game minutes of a progress bar are squeezed into one minute on the clock.
        public static float GetProgressBarCompression()
        {
            if (!(s_Current is ProgressBarAction) || s_RealSeconds <= 0) { return 1f; }

            return Mathf.Max(1f, s_RequestedTotalHours * 3600f / (s_RealSeconds * c_NormalTimeScale));
        }

        public static bool IsWorking()
        {
            return s_Current != null && s_Current.Exists && s_RealSeconds >= c_MinRealSecondsToShare && !s_Current.IsPaused;
        }

        public static void LateUpdate()
        {
            float RequestedHours = s_RequestedHours;
            s_RequestedHours = 0;

            if (!ModMain.IsMultiplayer())
            {
                Finish();
                return;
            }

            if (s_Current != null && (!s_Current.Exists || !s_Current.FindActive()))
            {
                Finish();
            }

            // The game has just started an action in this frame
            if (RequestedHours > 0)
            {
                foreach (LongAction Action in s_Actions)
                {
                    // Something else may speed up time during an action, a new one always begins at 0
                    if (Action.FindActive() && Action.Elapsed <= c_NewActionSeconds)
                    {
                        Finish();
                        Start(Action, RequestedHours);
                        break;
                    }
                }
            }

            if (s_Current == null || s_Current.IsPaused)
            {
                return;
            }

            bool Fast = SleepHook.s_LastEveryoneIsSleeping && PlayersManager.m_LocalPlayerData.m_LastSentWorking && IsWorking();
            if (Fast != s_Fast)
            {
                SetSpeed(Fast);
            }
        }

        private static void Start(LongAction Action, float Hours)
        {
            s_Current = Action;
            s_OriginalDuration = Action.Duration;
            s_RequestedTotalHours = Hours;
            // Never shorter than the original, that would slow the clock down
            s_RealSeconds = Mathf.Max(Hours * 3600f * c_DurationScale / c_NormalTimeScale, s_OriginalDuration);
            SetSpeed(false);
        }

        private static void Finish()
        {
            if (s_Current != null && s_Current.RestoreDuration && s_Current.Exists)
            {
                s_Current.Duration = s_OriginalDuration;
            }
            s_Current = null;
            s_Fast = false;
        }

        private static void SetSpeed(bool Fast)
        {
            s_Fast = Fast;

            float Progress = s_Current.Duration > 0 ? Mathf.Clamp01(s_Current.Elapsed / s_Current.Duration) : 0;
            float RealSeconds = Fast ? s_RealSeconds / DataStr.c_SpeedUpTimeScale : s_RealSeconds * c_ClockMargin;

            s_Current.Duration = RealSeconds;
            s_Current.Elapsed = RealSeconds * Progress;

            if (Fast)
            {
                GameManager.GetTimeOfDayComponent().Accelerate(DataStr.c_SpeedUpRealSecondsDuration, DataStr.c_SpeedUpHours, false);
            }
            else
            {
                GameManager.GetTimeOfDayComponent().Accelerate(RealSeconds, s_RealSeconds * c_NormalTimeScale / 3600f, false);
            }
            s_RequestedHours = 0;
            s_Current.OnClockChanged();
            SkyCoop.Logger.Log($"{s_Current.Name} {(Fast ? "speedup" : "at normal speed")}, {s_RealSeconds:0} real seconds in total");
        }
    }
}
