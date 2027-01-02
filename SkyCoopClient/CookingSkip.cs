using Il2Cpp;
using SkyCoopClient;
using SkyCoopServer;
using UnityEngine;

namespace SkyCoop
{
    // Waiting for your own food doesn't need the other players. After a short progress bar the fire has burned for as
    // long as the food needed and everything on it is cooked, while the shared clock hasn't moved.
    public static class CookingSkip
    {
        private const float c_MinRealSeconds = 3f;
        private const float c_MaxRealSeconds = 8f;
        private const float c_RealSecondsPerHour = 5f;
        // Melting turns into boiling only once it is a little over the time
        private const float c_ExtraHours = 0.001f;

        private static CookingSkipData s_Pending = null;

        public static void Start(Comps.GearCookingVisual Target)
        {
            CookingSlot Slot = Target.m_CookingSlot;
            Fire Fire = Slot && Slot.m_FireplaceHost ? Slot.m_FireplaceHost.Fire : null;
            Panel_GenericProgressBar Bar = InterfaceManager.GetPanel<Panel_GenericProgressBar>();
            if (!Fire || !Bar || Bar.IsEnabled()) { return; }

            float Hours = Mathf.Min(Target.GetPassTimeSeconds(), Fire.m_MaxOnTODSeconds - Fire.m_ElapsedOnTODSeconds) / 3600f;
            if (Hours <= 0)
            {
                GameAudioManager.PlayGUIError();
                return;
            }

            CookingSkipData Skip = new CookingSkipData();
            Skip.FireGUID = Target.m_FireGUID;
            Skip.Hours = Hours + c_ExtraHours;
            foreach (Comps.GearCookingVisual Visual in UnityEngine.Object.FindObjectsOfType<Comps.GearCookingVisual>())
            {
                if (Visual.m_Gear && Visual.m_FireGUID == Target.m_FireGUID && !string.IsNullOrEmpty(Visual.m_CookingResult) && Visual.GetState() == GearsSync.CookedState.Raw)
                {
                    Skip.Gears.Add(new CookingSkipData.Gear()
                    {
                        GUID = Visual.m_Gear.m_GUID,
                        CookingResult = Visual.m_CookingResult,
                        CookedAtHours = Visual.m_CookingTime + c_ExtraHours
                    });
                }
            }

            // You sit there for the whole time, so it costs the whole time
            LongActionHook.KeepHours(true);
            Bar.Launch(Localization.Get("GAMEPLAY_PassTime"), Mathf.Clamp(Hours * c_RealSecondsPerHour, c_MinRealSeconds, c_MaxRealSeconds), Hours * 60f, 0.0f, "", null, true, false, null);
            s_Pending = Skip;
        }

        [HarmonyLib.HarmonyPatch(typeof(Panel_GenericProgressBar), "ProgressBarEnded")]
        private static class Panel_GenericProgressBar_ProgressBarEnded
        {
            private static void Prefix(Panel_GenericProgressBar __instance, bool success)
            {
                CookingSkipData Skip = s_Pending;
                s_Pending = null;
                if (Skip == null || !ModMain.IsMultiplayer()) { return; }

                if (!success && __instance.m_ProgressBarDurationSeconds > 0)
                {
                    // What was waited for until then still counts
                    Skip.Hours *= Mathf.Clamp01(__instance.m_ProgressBarElapsedSeconds / __instance.m_ProgressBarDurationSeconds);
                }
                ClientSend.SendCookingSkip(Skip);
                Logger.Log($"Waited {Skip.Hours * 60f:0.0} minutes for {Skip.Gears.Count} items on fire {Skip.FireGUID}");
            }
        }
    }
}
