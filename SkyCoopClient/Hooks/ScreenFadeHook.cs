using Il2Cpp;
using SkyCoop;

namespace SkyCoopClient
{
    public static class ScreenFadeHook
    {
        public const float c_ClearFadeSeconds = 0.5f;

        // The vanilla game slowly fades the screen to black while time is accelerated, and clears it when the action ends.
        // In multiplayer the acceleration can be started, slowed or stopped by what other players do, so the fade
        // can be left without anything to clear it. Actions stay visible instead.
        [HarmonyLib.HarmonyPatch(typeof(TimeOfDay), "Accelerate", new System.Type[] { typeof(float), typeof(float), typeof(bool) })]
        private static class TimeOfDay_Accelerate
        {
            private static void Prefix(ref bool doFadeToBlack)
            {
                if (!ModMain.IsMultiplayer()) { return; }

                doFadeToBlack = false;
            }
        }

        // CameraFade.FinishFade() stops the fade where it is, so the screen can stay dark. Fade back in instead.
        public static void ClearFade()
        {
            if (CameraFade.CurrentAlpha <= 0f || CameraFade.IsFadingIn)
            {
                return;
            }

            // Something (a door, for example) waits for this fade to finish, or a new scene is loading.
            // These clear the screen on their own.
            if (CameraFade.m_OnFadeFinished != null || IsChangingScene())
            {
                return;
            }

            CameraFade.FadeIn(c_ClearFadeSeconds);
        }

        private static bool IsChangingScene()
        {
            if (Minimalizer.s_LoadingFlag)
            {
                return true;
            }

            return GameManager.m_PlayerManager && GameManager.m_PlayerManager.m_SceneTransitionStarted;
        }
    }
}
