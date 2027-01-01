using Il2Cpp;
using Il2CppSteamworks;
using Il2CppTLD.Gear;
using Il2CppTLD.UI;
using MelonLoader;
using SkyCoopClient;
using SkyCoopServer;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace SkyCoop
{
    public static class CraftingHook
    {
        public static float s_LastInventoryActionDurationSeconds = 0;
        public static float s_LastCraftActionDurationSeconds = 0;

        // Real seconds that m_ElapsedProgressBarSeconds is currently counting towards while reading.
        private static float s_ReadDurationSeconds = 0;
        private static bool s_ReadingAccelerated = false;
        private static bool s_ReadStarted = false;
        // The read in progress, so that it can still be counted when the panel closes without telling the book.
        private static ResearchItem s_ReadBook = null;
        private static int s_ReadMinutes = 0;
        private static float s_ReadProgress = 0;
        // SpeedUp() or SlowDown() changed the time scale for a repair, harvest, cleaning or sharpening.
        private static bool s_ActionTimeChanged = false;

        private const int c_ReadStepMinutes = 10;
        private const float c_UnfinishedHours = 0.001f;
        // Normal speed during an action. At exactly 1 the game thinks no time is being skipped, and hides the progress
        // bar and the Cancel button.
        private const float c_ActionTimeScale = 1.003f;
        
        public struct BlueprintOverrideData
        {
            public int m_UnmodifiedDuration;
            public int m_ModifiedDuration;

            public BlueprintOverrideData(int unmodifiedDuration, int modifiedDuration)
            {
                m_UnmodifiedDuration = unmodifiedDuration;

                if(modifiedDuration <= 0)
                {
                    modifiedDuration = 1;
                }

                m_ModifiedDuration = modifiedDuration;
            }
        }

        public struct BlueprintOverrideDataMinMax
        {
            public Vector2Int m_UnmodifiedDuration;
            public Vector2Int m_ModifiedDuration;

            public BlueprintOverrideDataMinMax(Vector2Int unmodifiedDuration, Vector2Int modifiedDuration)
            {
                m_UnmodifiedDuration = unmodifiedDuration;

                if (modifiedDuration.x <= 0)
                {
                    modifiedDuration.x = 1;
                }
                if (modifiedDuration.y <= 0)
                {
                    modifiedDuration.y = 1;
                }

                m_ModifiedDuration = modifiedDuration;
            }
        }

        public static Dictionary<string, BlueprintOverrideData> s_BlueprintsOverrides = new Dictionary<string, BlueprintOverrideData>();
        public static Dictionary<string, BlueprintOverrideData> s_HarvestOverrides = new Dictionary<string, BlueprintOverrideData>();
        public static Dictionary<string, BlueprintOverrideData> s_RepariableOverrides = new Dictionary<string, BlueprintOverrideData>();
        public static Dictionary<string, BlueprintOverrideDataMinMax> s_SharpingOverrides = new Dictionary<string, BlueprintOverrideDataMinMax>();
        public static Dictionary<string, BlueprintOverrideDataMinMax> s_ClenableOverrides = new Dictionary<string, BlueprintOverrideDataMinMax>();
        public static Dictionary<string, BlueprintOverrideData> s_ResearchItemOverrides = new Dictionary<string, BlueprintOverrideData>();

        public static void MayOverrideBlueprint(BlueprintData Blueprint)
        {
            BlueprintOverrideData OverrideData;
            if (s_BlueprintsOverrides.TryGetValue(Blueprint.name, out OverrideData))
            {
                if (ModMain.IsMultiplayer())
                {
                    Blueprint.m_DurationMinutes = OverrideData.m_ModifiedDuration;
                }
                else
                {
                    Blueprint.m_DurationMinutes = OverrideData.m_UnmodifiedDuration;
                }
            }
            else
            {
                OverrideData = new BlueprintOverrideData(Blueprint.m_DurationMinutes, (int)Math.Round((float)Blueprint.m_DurationMinutes * 0.2f));
                s_BlueprintsOverrides.Add(Blueprint.name, OverrideData);

                MayOverrideBlueprint(Blueprint);
            }
        }

        public static void MayOverrideBlueprint(HarvestBase Blueprint)
        {
            BlueprintOverrideData OverrideData;
            if (s_HarvestOverrides.TryGetValue(Blueprint.name, out OverrideData))
            {
                if (ModMain.IsMultiplayer())
                {
                    Blueprint.m_DurationMinutes = OverrideData.m_ModifiedDuration;
                }
                else
                {
                    Blueprint.m_DurationMinutes = OverrideData.m_UnmodifiedDuration;
                }
            }
            else
            {
                OverrideData = new BlueprintOverrideData(Blueprint.m_DurationMinutes, (int)Math.Round((float)Blueprint.m_DurationMinutes * 0.2f));
                s_HarvestOverrides.Add(Blueprint.name, OverrideData);

                MayOverrideBlueprint(Blueprint);
            }
        }

        public static void MayOverrideBlueprint(Repairable Blueprint)
        {
            BlueprintOverrideData OverrideData;
            if (s_RepariableOverrides.TryGetValue(Blueprint.name, out OverrideData))
            {
                if (ModMain.IsMultiplayer())
                {
                    Blueprint.m_DurationMinutes = OverrideData.m_ModifiedDuration;
                }
                else
                {
                    Blueprint.m_DurationMinutes = OverrideData.m_UnmodifiedDuration;
                }
            }
            else
            {
                OverrideData = new BlueprintOverrideData(Blueprint.m_DurationMinutes, (int)Math.Round((float)Blueprint.m_DurationMinutes * 0.2f));
                s_RepariableOverrides.Add(Blueprint.name, OverrideData);

                MayOverrideBlueprint(Blueprint);
            }
        }

        public static void MayOverrideBlueprint(Sharpenable Blueprint)
        {
            BlueprintOverrideDataMinMax OverrideData;
            if (s_SharpingOverrides.TryGetValue(Blueprint.name, out OverrideData))
            {
                if (ModMain.IsMultiplayer())
                {
                    Blueprint.m_DurationMinutesMin = OverrideData.m_ModifiedDuration.x;
                    Blueprint.m_DurationMinutesMax = OverrideData.m_ModifiedDuration.y;
                }
                else
                {
                    Blueprint.m_DurationMinutesMin = OverrideData.m_UnmodifiedDuration.x;
                    Blueprint.m_DurationMinutesMax = OverrideData.m_UnmodifiedDuration.y;
                }
            }
            else
            {
                OverrideData = new BlueprintOverrideDataMinMax(new Vector2Int(Blueprint.m_DurationMinutesMin, Blueprint.m_DurationMinutesMax),
                    new Vector2Int((int)Math.Round((float)Blueprint.m_DurationMinutesMin * 0.2f), (int)Math.Round((float)Blueprint.m_DurationMinutesMax * 0.2f)));
                s_SharpingOverrides.Add(Blueprint.name, OverrideData);

                MayOverrideBlueprint(Blueprint);
            }
        }

        public static void MayOverrideBlueprint(Cleanable Blueprint)
        {
            BlueprintOverrideDataMinMax OverrideData;
            if (s_ClenableOverrides.TryGetValue(Blueprint.name, out OverrideData))
            {
                if (ModMain.IsMultiplayer())
                {
                    Blueprint.m_DurationMinutesMin = OverrideData.m_ModifiedDuration.x;
                    Blueprint.m_DurationMinutesMax = OverrideData.m_ModifiedDuration.y;
                }
                else
                {
                    Blueprint.m_DurationMinutesMin = OverrideData.m_UnmodifiedDuration.x;
                    Blueprint.m_DurationMinutesMax = OverrideData.m_UnmodifiedDuration.y;
                }
            }
            else
            {
                OverrideData = new BlueprintOverrideDataMinMax(new Vector2Int(Blueprint.m_DurationMinutesMin, Blueprint.m_DurationMinutesMax),
                    new Vector2Int((int)Math.Round((float)Blueprint.m_DurationMinutesMin * 0.2f), (int)Math.Round((float)Blueprint.m_DurationMinutesMax * 0.2f)));
                s_ClenableOverrides.Add(Blueprint.name, OverrideData);

                MayOverrideBlueprint(Blueprint);
            }
        }

        public static void MayOverrideBlueprint(ResearchItem Blueprint)
        {
            BlueprintOverrideData OverrideData;
            if (s_ResearchItemOverrides.TryGetValue(Blueprint.name, out OverrideData))
            {
                if (ModMain.IsMultiplayer())
                {
                    Blueprint.m_TimeRequirementHours = OverrideData.m_ModifiedDuration;
                }
                else
                {
                    Blueprint.m_TimeRequirementHours = OverrideData.m_UnmodifiedDuration;
                }
            }
            else
            {
                int ToResearch = Blueprint.m_TimeRequirementHours;
                int ModifiedToSearch = ToResearch;
                switch (ToResearch)
                {
                    case 4:
                        ModifiedToSearch = 2;
                        break;
                    case 5:
                        ModifiedToSearch = 3;
                        break;
                    case 10:
                        ModifiedToSearch = 5;
                        break;
                    case 15:
                        ModifiedToSearch = 7;
                        break;
                    case 25:
                        ModifiedToSearch = 8;
                        break;
                    default:
                        break;
                }
                OverrideData = new BlueprintOverrideData(ToResearch, ModifiedToSearch);
                s_ResearchItemOverrides.Add(Blueprint.name, OverrideData);

                MayOverrideBlueprint(Blueprint);
            }
        }


        [HarmonyLib.HarmonyPatch(typeof(Panel_Crafting), "ApplyFilter")]
        private static class Panel_Crafting_ApplyFilter
        {
            private static void Postfix(Panel_Crafting __instance)
            {
                foreach (BlueprintData Blueprint in __instance.m_Blueprints)
                {
                    MayOverrideBlueprint(Blueprint);
                }
            }
        }


        [HarmonyLib.HarmonyPatch(typeof(Panel_Crafting), "Enable", new System.Type[] { typeof(bool) })]
        private static class Panel_Crafting_Enable
        {
            private static bool Prefix(Panel_Crafting __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                return ModMain.Client != null && ModMain.Client.m_IsReady && ModMain.Client.m_Rules.m_CanCraft;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(Panel_Crafting), "Enable", new System.Type[] { typeof(bool), typeof(bool) })]
        private static class Panel_Crafting_Enable2
        {
            private static bool Prefix(Panel_Crafting __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                return ModMain.Client != null && ModMain.Client.m_IsReady && ModMain.Client.m_Rules.m_CanCraft;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_Crafting), "CraftingStart")]
        private static class Panel_Crafting_CraftingStart
        {
            private static void Prefix(Panel_Crafting __instance)
            {
                if (!ModMain.IsMultiplayer()) { return; }

                int InGameMinutes = __instance.GetFinalCraftingTimeWithAllModifiers();

                if (__instance.m_RequirementContainer.m_TimeSelect.gameObject.activeSelf)
                {
                    InGameMinutes = __instance.m_RequirementContainer.m_TimeSelect.m_DisplayedCraftingTime;
                }

                s_LastCraftActionDurationSeconds = InGameMinutes * 60;

                float RealTimeSeconds = (InGameMinutes * 60) / 12;

                __instance.m_CraftingDisplayTimeSeconds = RealTimeSeconds * 1.003f;
            }
        }

        public static void ManualPatchHarvest(GearItem gi)
        {
            if (gi.m_Harvest)
            {
                MayOverrideBlueprint(gi.m_Harvest);
            }
            if (gi.m_Repairable)
            {
                MayOverrideBlueprint(gi.m_Repairable);
            }
            if (gi.m_Sharpenable)
            {
                MayOverrideBlueprint(gi.m_Sharpenable);
            }
            if (gi.m_Cleanable)
            {
                MayOverrideBlueprint(gi.m_Cleanable);
            }
            if (gi.m_ResearchItem)
            {
                MayOverrideBlueprint(gi.m_ResearchItem);
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_Inventory_Examine), "AccelerateTimeOfDay")]
        private static class Panel_Inventory_Examine_AccelerateTimeOfDay
        {
            private static bool Prefix(Panel_Inventory_Examine __instance, int minutes, bool doFadeout)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                if (__instance.IsReading())
                {
                    BeginRead(__instance);
                    return false;
                }

                TimeOfDay timeOfDayComponent = GameManager.GetTimeOfDayComponent();
                __instance.m_DayLengthScaleBeforeRepair = timeOfDayComponent.GetDayLengthScale();

                s_LastInventoryActionDurationSeconds = minutes * 60;

                float RealTimeSeconds = (minutes * 60) / 12;

                __instance.m_ProgressBarTimeSeconds = RealTimeSeconds;

                timeOfDayComponent.Accelerate(RealTimeSeconds * 1.003f, (float)minutes / 60f, true);

                __instance.m_TimeAccelerated = true;
                Logger.Log(ConsoleColor.Red, "Panel_Inventory_Examine.AccelerateTimeOfDay");
                return false;
            }
        }

        public static void PatchPanel(Panel_Inventory_Examine Panel)
        {
            if(Panel && Panel.m_ReadPanel)
            {
                Transform GameObject = Panel.m_ReadPanel.transform.GetChild(1);

                if (GameObject)
                {
                    Transform TimeLables = GameObject.GetChild(6);

                    if (TimeLables)
                    {
                        Transform Header = TimeLables.GetChild(3);

                        if (Header)
                        {
                            UILocalize Loca = Header.gameObject.GetComponent<UILocalize>();

                            if (Loca)
                            {
                                if (ModMain.IsMultiplayer())
                                {
                                    Loca.key = "GAMEPLAY_minutes";
                                }
                                else
                                {
                                    Loca.key = "GAMEPLAY_hours";
                                }
                                Loca.OnLocalize();
                            }
                        }
                    }
                }
            }
            if (ModMain.IsMultiplayer())
            {
                Panel.m_HoursToRead = 10;
            }
            else
            {
                Panel.m_HoursToRead = 1;
            }
            Panel.RefreshReadPanel();
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_Inventory_Examine), "Enable", new System.Type[] { typeof(bool) })]
        private static class Panel_Inventory_Examine_Enable
        {
            private static void Postfix(Panel_Inventory_Examine __instance)
            {
                PatchPanel(__instance);
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_Inventory_Examine), "Enable", new System.Type[] { typeof(bool), typeof(ComingFromScreenCategory) })]
        private static class Panel_Inventory_Examine_Enable2
        {
            private static void Postfix(Panel_Inventory_Examine __instance)
            {
                PatchPanel(__instance);
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_Inventory_Examine), "OnReadHoursIncrease")]
        private static class Panel_Inventory_Examine_OnReadHoursIncrease
        {
            private static bool Prefix(Panel_Inventory_Examine __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                ResearchItem Book = GetBook(__instance);
                if (Book)
                {
                    int LeftMinutes = GetMinutesLeftToRead(Book);

                    if (__instance.m_HoursToRead >= LeftMinutes)
                    {
                        GameAudioManager.PlayGUIError();
                    }
                    else
                    {
                        __instance.m_HoursToRead += c_ReadStepMinutes;
                        GameAudioManager.PlayGUIScroll();
                    }
                    __instance.RefreshHoursToRead();
                }
                return false;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(Panel_Inventory_Examine), "OnReadHoursDecrease")]
        private static class Panel_Inventory_Examine_OnReadHoursDecrease
        {
            private static bool Prefix(Panel_Inventory_Examine __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                if (!GetBook(__instance)) { return false; }

                if (__instance.m_HoursToRead <= c_ReadStepMinutes)
                {
                    GameAudioManager.PlayGUIError();
                    return false;
                }
                // The longest time isn't always a whole step, go back to the step below it.
                __instance.m_HoursToRead = (__instance.m_HoursToRead - 1) / c_ReadStepMinutes * c_ReadStepMinutes;
                GameAudioManager.PlayGUIScroll();
                __instance.RefreshHoursToRead();
                return false;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(Panel_Inventory_Examine), "RefreshHoursToRead")]
        private static class Panel_Inventory_Examine_RefreshHoursToRead
        {
            private static bool Prefix(Panel_Inventory_Examine __instance)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                ResearchItem Book = GetBook(__instance);
                if (!Book) { return false; }

                LimitReadTime(__instance, Book);

                __instance.m_TimeToReadLabel.text = __instance.m_HoursToRead.ToString();
                __instance.m_ReadHoursDecrease.gameObject.SetActive(__instance.m_HoursToRead > c_ReadStepMinutes);
                __instance.m_ReadHoursIncrease.gameObject.SetActive(__instance.m_HoursToRead < GetMinutesLeftToRead(Book));

                return false;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(Panel_Inventory_Examine), "UpdateActionProgressBar")]
        private static class Panel_Inventory_Examine_UpdateActionProgressBar
        {
            private static void Postfix(Panel_Inventory_Examine __instance)
            {
                if (!ModMain.IsMultiplayer()) { return; }

                if (__instance.IsReading())
                {
                    ApplyReadDuration(__instance);
                }
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(Panel_Inventory_Examine), "ReadComplete")]
        private static class Panel_Inventory_Examine_ReadComplete
        {
            private static bool Prefix(Panel_Inventory_Examine __instance, float normalizedProgress)
            {
                if (!ModMain.IsMultiplayer()) { return true; }

                if (__instance.m_GearItem == null || __instance.m_GearItem.m_ResearchItem == null)
                {
                    return false;
                }
                // When accelerated, one frame can overshoot the short progress bar by a lot, never give more than was selected.
                normalizedProgress = Mathf.Clamp01(normalizedProgress);
                ResearchItem Book = __instance.m_GearItem.m_ResearchItem;
                float HoursRead = (normalizedProgress * __instance.m_HoursToRead) / 60f;
                if (normalizedProgress < 1f)
                {
                    // After a cancel the game opens the item again, which breaks if the book was finished and the panel has closed.
                    HoursRead = Mathf.Min(HoursRead, Mathf.Max(0f, Book.GetTimeRequirementHoursPrecise() - Book.m_ElapsedHours - c_UnfinishedHours));
                }
                else if (__instance.m_HoursToRead >= GetMinutesLeftToRead(Book))
                {
                    // Read() stops at the end of the book, this only makes sure that rounding can't leave a last few seconds.
                    HoursRead += c_UnfinishedHours;
                }
                float ElapsedBefore = Book.m_ElapsedHours;
                Book.Read(HoursRead);
                s_ReadStarted = false;
                LogRead("Reading ended", Book, ElapsedBefore, normalizedProgress, __instance.m_HoursToRead);
                __instance.SetReadInProgress(false);
                // OnBack() only closes the panel. Left on, this window made us look busy forever after finishing a book.
                __instance.m_ActionInProgressWindow.SetActive(false);
                if (__instance.m_GearItem.m_ResearchItem.IsResearchComplete())
                {
                    __instance.OnBack();
                    return false;
                }
                __instance.SelectWindow(__instance.m_MainWindow);
                __instance.RefreshReadPanel();

                return false;
            }
        }
        [HarmonyLib.HarmonyPatch(typeof(Panel_Inventory_Examine), "RefreshReadPanel")]
        private static class Panel_Inventory_Examine_RefreshReadPanel
        {
            private static void Postfix(Panel_Inventory_Examine __instance)
            {
                if (!ModMain.IsMultiplayer()) { return; }

                if(__instance.m_GearItem && __instance.m_GearItem.m_ResearchItem)
                {
                    float ElapsedMinutes = __instance.m_GearItem.m_ResearchItem.m_ElapsedHours * 60;
                    float TotalMinutes = __instance.m_GearItem.m_ResearchItem.GetTimeRequirementHoursPrecise() * 60;

                    string Research = Localization.Get("GAMEPLAY_ResearchAlreadyCompleted");
                    string Minutes = Localization.Get("GAMEPLAY_minutes");

                    string text = $"{ElapsedMinutes.ToString("F0")} / {TotalMinutes.ToString("F0")} {Minutes} {Research}";
                    __instance.m_TimeToReadRemainingLabel.text = text;
                }
            }
        }

        private static ResearchItem GetBook(Panel_Inventory_Examine Panel)
        {
            return Panel.m_GearItem ? Panel.m_GearItem.m_ResearchItem : null;
        }

        // Rounded up, so that the last minute can be read too. The game's own requirement includes the Book Smarts feat.
        private static int GetMinutesLeftToRead(ResearchItem Book)
        {
            float LeftHours = Book.GetTimeRequirementHoursPrecise() - Book.m_ElapsedHours;
            // Ignore float noise, 2 hours minus 50 minutes is 70 and not 71
            return Mathf.Max(1, Mathf.CeilToInt(LeftHours * 60f - 0.01f));
        }

        private static void LimitReadTime(Panel_Inventory_Examine Panel, ResearchItem Book)
        {
            Panel.m_HoursToRead = Mathf.Clamp(Panel.m_HoursToRead, 1, GetMinutesLeftToRead(Book));
        }

        // OnRead() doesn't call StartRead(), the compiler put its code inside. AccelerateTimeOfDay() is what it does call.
        private static void BeginRead(Panel_Inventory_Examine Panel)
        {
            ResearchItem Book = GetBook(Panel);
            if (Book)
            {
                LimitReadTime(Panel, Book);
            }

            // Always start at normal speed, SpeedUp() takes over once every player is ready.
            s_ReadingAccelerated = false;
            s_ReadDurationSeconds = GetReadDurationSeconds(Panel, false);
            Panel.m_ElapsedProgressBarSeconds = 0f;
            Panel.m_ProgressBarTimeSeconds = s_ReadDurationSeconds;

            s_ReadStarted = true;
            s_ReadBook = Book;
            s_ReadMinutes = Panel.m_HoursToRead;
            s_ReadProgress = 0;

            TimeOfDay TimeOfDay = GameManager.GetTimeOfDayComponent();
            Panel.m_DayLengthScaleBeforeRepair = 1f;
            TimeOfDay.Accelerate(s_ReadDurationSeconds * c_ActionTimeScale, Panel.m_HoursToRead / 60f, false);
            Panel.m_TimeAccelerated = true;
            SkyCoop.Logger.Log($"Reading started, {s_ReadMinutes} minutes selected");
        }

        private static void LogRead(string Event, ResearchItem Book, float ElapsedBefore, float Progress, int Minutes)
        {
            SkyCoop.Logger.Log($"{Event} at {Progress * 100f:0.0}% of {Minutes} minutes, book went from {ElapsedBefore * 60f:0.0} to {Book.m_ElapsedHours * 60f:0.0} of {Book.GetTimeRequirementHoursPrecise() * 60f:0} minutes");
        }

        // The panel went away in the middle of reading, without ReadComplete(). What was read until then still counts.
        private static void KeepUnfinishedRead()
        {
            if (s_ReadBook && ModMain.IsMultiplayer())
            {
                float ElapsedBefore = s_ReadBook.m_ElapsedHours;
                float HoursLeft = Mathf.Max(0f, s_ReadBook.GetTimeRequirementHoursPrecise() - ElapsedBefore - c_UnfinishedHours);
                s_ReadBook.Read(Mathf.Min(s_ReadProgress * s_ReadMinutes / 60f, HoursLeft));
                LogRead("Reading was cut off", s_ReadBook, ElapsedBefore, s_ReadProgress, s_ReadMinutes);
            }
            s_ReadBook = null;
        }

        private static float GetReadDurationSeconds(Panel_Inventory_Examine Panel, bool Accelerated)
        {
            // In multiplayer m_HoursToRead holds minutes. One real second is 12 in-game seconds.
            float RealTimeSeconds = (Panel.m_HoursToRead * 60) / 12f;

            return Accelerated ? RealTimeSeconds / (float)DataStr.c_SpeedUpTimeScale : RealTimeSeconds;
        }

        // Moves the reading progress bar to the duration of the current speed, keeping the fraction already read.
        // Progress comes from our own duration and not from the HUD slider, because the HUD popup isn't active while reading.
        private static void ApplyReadDuration(Panel_Inventory_Examine Panel)
        {
            float Duration = GetReadDurationSeconds(Panel, s_ReadingAccelerated);

            if (s_ReadDurationSeconds > 0 && s_ReadDurationSeconds != Duration)
            {
                Panel.m_ElapsedProgressBarSeconds = Duration * Mathf.Clamp01(Panel.m_ElapsedProgressBarSeconds / s_ReadDurationSeconds);
            }
            s_ReadDurationSeconds = Duration;
            Panel.m_ProgressBarTimeSeconds = Duration;
            s_ReadProgress = Mathf.Clamp01(Panel.m_ElapsedProgressBarSeconds / Duration);
        }

        private static void SetReadingAccelerated(Panel_Inventory_Examine Panel, bool Accelerated)
        {
            if (s_ReadingAccelerated == Accelerated)
            {
                return;
            }
            s_ReadingAccelerated = Accelerated;

            ApplyReadDuration(Panel);
            // Same rate as the server clock, so local needs match the time that really passes.
            GameManager.GetTimeOfDayComponent().SetDayLengthScale(Accelerated ? 1f / (float)DataStr.c_SpeedUpTimeScale : c_ActionTimeScale);
            SkyCoop.Logger.Log(Accelerated ? $"Reading speedup at {s_ReadProgress * 100f:0.0}%" : $"Reading slowdown at {s_ReadProgress * 100f:0.0}%");
        }

        // The window inside the panel stays switched on when the panel closes, so activeSelf isn't enough.
        public static bool IsActionInProgress(Panel_Inventory_Examine Panel)
        {
            return Panel && Panel.m_ActionInProgressWindow && Panel.m_ActionInProgressWindow.activeInHierarchy;
        }

        // The game can close the panel or end the action without putting back a time scale that we changed. The HUD then
        // keeps showing its time popup, with a Cancel button that no longer belongs to anything.
        public static void RestoreTimeAfterAction()
        {
            if (!s_ReadingAccelerated && !s_ActionTimeChanged && !s_ReadStarted)
            {
                return;
            }

            Panel_Inventory_Examine Panel = InterfaceManager.GetPanel<Panel_Inventory_Examine>();
            bool InProgress = ModMain.IsMultiplayer() && IsActionInProgress(Panel);
            bool Reading = InProgress && Panel.IsReading();

            bool CutOff = s_ReadStarted && !Reading;
            if (CutOff)
            {
                s_ReadStarted = false;
                KeepUnfinishedRead();
                if (Panel && Panel.IsReading())
                {
                    // Closed in the middle of reading, the next action on this panel must not be treated as reading.
                    Panel.m_ReadInProgress = false;
                    Panel.StopProgressBarAudio();
                }
            }

            if (CutOff || (s_ReadingAccelerated && !Reading) || (s_ActionTimeChanged && !InProgress))
            {
                s_ReadingAccelerated = false;
                s_ActionTimeChanged = false;
                if (GameManager.m_TimeOfDay)
                {
                    GameManager.m_TimeOfDay.SetDayLengthScale(1f);
                }
                SkyCoop.Logger.Log("Item action finished, time scale restored");
            }
        }

        public static void SpeedUp()
        {
            Panel_Inventory_Examine Panel = InterfaceManager.GetPanel<Panel_Inventory_Examine>();
            if (IsActionInProgress(Panel) && Panel.IsReading())
            {
                SetReadingAccelerated(Panel, true);
            }
            else if (IsActionInProgress(Panel))
            {
                Panel_HUD HUD = InterfaceManager.GetPanel<Panel_HUD>();

                if (HUD)
                {
                    if (HUD.m_AccelTimePopup)
                    {
                        if (HUD.m_AccelTimePopup.m_Slider)
                        {
                            if (!Panel.IsReading())
                            {
                                float RealTimeSeconds = s_LastInventoryActionDurationSeconds / 12;
                                if (Panel.m_ProgressBarTimeSeconds != RealTimeSeconds / (float)DataStr.c_SpeedUpTimeScale)
                                {
                                    float CurrentProgress = HUD.m_AccelTimePopup.m_Slider.value;

                                    s_ActionTimeChanged = true;
                                    GameManager.GetTimeOfDayComponent().Accelerate(DataStr.c_SpeedUpRealSecondsDuration, DataStr.c_SpeedUpHours);
                                    Panel.m_ProgressBarTimeSeconds = RealTimeSeconds / (float)DataStr.c_SpeedUpTimeScale;
                                    Panel.m_ElapsedProgressBarSeconds = Panel.m_ProgressBarTimeSeconds * CurrentProgress;
                                    SkyCoop.Logger.Log($"Panel_Inventory_Examine speedup");
                                }
                            }
                        }
                    }
                }
            }
            Panel_Crafting Panel_Craft = InterfaceManager.GetPanel<Panel_Crafting>();

            if (Panel_Craft && Panel_Craft.IsAcceleratingTime())
            {
                Panel_HUD HUD = InterfaceManager.GetPanel<Panel_HUD>();

                if (HUD)
                {
                    if (HUD.m_AccelTimePopup)
                    {
                        if (HUD.m_AccelTimePopup.m_Slider)
                        {
                            float RealTimeSeconds = s_LastCraftActionDurationSeconds / 12;

                            if (Panel_Craft.m_CraftingOperation.m_RealTimeDuration != RealTimeSeconds / (float)DataStr.c_SpeedUpTimeScale)
                            {
                                float CurrentProgress = HUD.m_AccelTimePopup.m_Slider.value;

                                Panel_Craft.m_CraftingOperation.m_RealTimeDuration = RealTimeSeconds / (float)DataStr.c_SpeedUpTimeScale;
                                Panel_Craft.m_CraftingOperation.m_RealTimeElapsed = Panel_Craft.m_CraftingOperation.m_RealTimeDuration * CurrentProgress;
                                GameManager.GetTimeOfDayComponent().Accelerate(DataStr.c_SpeedUpRealSecondsDuration, DataStr.c_SpeedUpHours, false);
                                SkyCoop.Logger.Log($"Crafting speedup");
                            }
                        }
                    }
                }
            }
        }

        public static void SlowDown()
        {
            if(GameManager.m_TimeOfDay && GameManager.m_TimeOfDay.m_DayLengthScale >= 1)
            {
                return;
            }
            
            Panel_Inventory_Examine Panel = InterfaceManager.GetPanel<Panel_Inventory_Examine>();
            if (IsActionInProgress(Panel) && Panel.IsReading())
            {
                SetReadingAccelerated(Panel, false);
            }
            else if (IsActionInProgress(Panel))
            {
                Panel_HUD HUD = InterfaceManager.GetPanel<Panel_HUD>();

                if (HUD)
                {
                    if (HUD.m_AccelTimePopup)
                    {
                        if (HUD.m_AccelTimePopup.m_Slider)
                        {
                            if (!Panel.IsReading())
                            {
                                float RealTimeSeconds = (s_LastInventoryActionDurationSeconds / 12) * 1.003f;

                                if (Panel.m_ProgressBarTimeSeconds != RealTimeSeconds)
                                {
                                    float CurrentProgress = HUD.m_AccelTimePopup.m_Slider.value;

                                    Panel.m_ProgressBarTimeSeconds = RealTimeSeconds;

                                    s_ActionTimeChanged = true;
                                    GameManager.GetTimeOfDayComponent().Accelerate(Panel.m_ProgressBarTimeSeconds, s_LastInventoryActionDurationSeconds / 60 / 60, false);
                                    Panel.m_ElapsedProgressBarSeconds = Panel.m_ProgressBarTimeSeconds * CurrentProgress;
                                    SkyCoop.Logger.Log($"Panel_Inventory_Examine slowdown");
                                }
                            }
                        }
                    }
                }
            }
            Panel_Crafting Panel_Craft = InterfaceManager.GetPanel<Panel_Crafting>();

            if (Panel_Craft && Panel_Craft.IsAcceleratingTime())
            {
                Panel_HUD HUD = InterfaceManager.GetPanel<Panel_HUD>();

                if (HUD)
                {
                    if (HUD.m_AccelTimePopup)
                    {
                        if (HUD.m_AccelTimePopup.m_Slider)
                        {
                            float RealTimeSeconds = (s_LastCraftActionDurationSeconds / 12) * 1.003f;

                            if (Panel_Craft.m_CraftingOperation.m_RealTimeDuration != RealTimeSeconds)
                            {
                                float CurrentProgress = HUD.m_AccelTimePopup.m_Slider.value;

                                Panel_Craft.m_CraftingOperation.m_RealTimeDuration = RealTimeSeconds;
                                Panel_Craft.m_CraftingOperation.m_RealTimeElapsed = Panel_Craft.m_CraftingOperation.m_RealTimeDuration * CurrentProgress;

                                GameManager.GetTimeOfDayComponent().Accelerate(RealTimeSeconds, s_LastCraftActionDurationSeconds / 60 / 60, false);
                                SkyCoop.Logger.Log($"Crafting slowdown");
                            }
                        }
                    }
                }
            }
        }
    }
}
