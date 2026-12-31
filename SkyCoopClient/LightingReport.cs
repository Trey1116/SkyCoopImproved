using System.Globalization;
using System.Text;
using Il2Cpp;
using SkyCoop;
using UnityEngine;

namespace SkyCoopClient
{
    // Writes the lighting state to the log shortly after entering a building in multiplayer.
    // Players report buildings that are pitch dark at midday (upstream issue 116). The game's own lighting code
    // can't be read, so this records which input to it is wrong when that happens. It changes nothing in the game.
    public static class LightingReport
    {
        public const string c_Prefix = "[LightingReport]";

        // The second report shows if the darkness corrected itself.
        private static readonly float[] s_ReportDelaysSeconds = { 3f, 20f };

        private static int s_NextReport = s_ReportDelaysSeconds.Length;
        private static float s_EnteredAt = 0;

        public static void OnSceneLoaded()
        {
            s_NextReport = 0;
            s_EnteredAt = Time.realtimeSinceStartup;
        }

        public static void Update()
        {
            if (s_NextReport >= s_ReportDelaysSeconds.Length || Minimalizer.s_LoadingFlag)
            {
                return;
            }

            float SecondsInside = Time.realtimeSinceStartup - s_EnteredAt;
            if (SecondsInside < s_ReportDelaysSeconds[s_NextReport])
            {
                return;
            }
            s_NextReport++;

            try
            {
                if (!ModMain.IsMultiplayer() || !ModMain.IsGameplayScene() || !GameManager.m_Weather || !GameManager.m_Weather.IsIndoorScene())
                {
                    s_NextReport = s_ReportDelaysSeconds.Length;
                    return;
                }
                SkyCoop.Logger.Log(Build(SecondsInside));
            }
            catch (Exception e)
            {
                s_NextReport = s_ReportDelaysSeconds.Length;
                SkyCoop.Logger.Log(ConsoleColor.Yellow, $"{c_Prefix} failed: {e.Message}");
            }
        }

        private static string Build(float SecondsInside)
        {
            StringBuilder Text = new StringBuilder();
            bool IsHost = ModMain.Server != null && ModMain.Server.m_IsReady;

            Text.Append($"{c_Prefix} {ModMain.GetCurrentSceneName()} after {F(SecondsInside)}s, {(IsHost ? "host" : "client")}");
            Text.Append($" | fade alpha={F(CameraFade.CurrentAlpha)} fading={CameraFade.IsFading}");

            UniStormWeatherSystem Uni = GameManager.GetUniStorm();
            if (Uni)
            {
                Text.Append($" | time={F(Uni.m_NormalizedTime * 24f)}h state={Uni.GetTODBlendState()} weather={Uni.m_PreviousWeatherStage}->{Uni.m_CurrentWeatherStage} blend={F(Uni.m_CurrentWeatherBlend)}");
            }

            WeatherTransition Transition = GameManager.m_WeatherTransition;
            if (Transition && Transition.m_CurrentWeatherSet)
            {
                Text.Append($" set={Transition.m_CurrentWeatherSet.m_CharacterizingType} stage={Transition.m_CurrentWeatherSet.m_CurrentIndex}");
            }
            else
            {
                Text.Append(" set=none");
            }

            Wind Wind = GameManager.m_Wind;
            if (Wind)
            {
                Text.Append($" | wind={F(Wind.m_CurrentMPH)}mph phase={F(Wind.m_PhaseElapsedTODSeconds)}s/{F(Wind.m_PhaseDurationHours)}h");
            }

            // The game has two interior lighting managers. Report whichever this building has.
            InteriorLightingManager Interior = UnityEngine.Object.FindObjectOfType<InteriorLightingManager>();
            if (Interior)
            {
                Text.Append($" | interior init={Interior.m_Initialized} weather={F(Interior.m_CurWeatherVal)} sun={F(Interior.m_TodIntensitySun)} calc={F(Interior.m_TodIntensityCalc)} bright={F(Interior.m_SunBright)} midday={F(Interior.m_CurMiddayVal)} blend={F(Interior.m_WeatherBlend)} aurora={F(Interior.m_AuroraFade)} scrub={F(Interior.m_ScrubTimer)}");
            }

            DarkLightingManager Dark = UnityEngine.Object.FindObjectOfType<DarkLightingManager>();
            if (Dark)
            {
                Text.Append($" | dark init={Dark.m_Initialized} sun={F(Dark.m_SunIntensity)} average={F(Dark.m_SunAverage)} tod={F(Dark.m_TodIntensity)} aurora={F(Dark.m_AuroraFade)} weather={Dark.m_PrevWeatherStage}");
            }

            if (!Interior && !Dark)
            {
                Text.Append(" | no lighting manager");
            }

            Color Ambient = RenderSettings.ambientLight;
            Text.Append($" | ambient={F(Ambient.r)},{F(Ambient.g)},{F(Ambient.b)}");

            int Total = 0;
            int Lit = 0;
            int Broken = 0;
            float Brightest = 0;
            foreach (Light Light in UnityEngine.Object.FindObjectsOfType<Light>())
            {
                Total++;
                float Intensity = Light.intensity;
                if (float.IsNaN(Intensity) || float.IsInfinity(Intensity))
                {
                    Broken++;
                }
                else if (Light.enabled && Intensity > 0.01f)
                {
                    Lit++;
                    Brightest = Math.Max(Brightest, Intensity);
                }
            }
            Text.Append($" | lights={Lit}/{Total} brightest={F(Brightest)} broken={Broken}");

            return Text.ToString();
        }

        private static string F(float Value)
        {
            return Value.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
