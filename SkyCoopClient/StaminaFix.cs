using Il2Cpp;

namespace SkyCoop
{
    // Two states of the base game that stop stamina from draining and that co-op can leave stuck on.
    public static class StaminaFix
    {
        // Allows for the small gap between the local clock and the last time sent by the server.
        private const float c_ClockToleranceHours = 0.1f;

        // "god" and "unlimited_sprint" set a static flag. The game doesn't save it or clear it when leaving a world,
        // so it follows the player into the next one, where god mode itself is off.
        public static void ClearUnlimitedSprint()
        {
            if (PlayerMovement.m_UnlimitedSprint)
            {
                PlayerMovement.m_UnlimitedSprint = false;
                Logger.Log(ConsoleColor.Yellow, "[StaminaFix] Unlimited sprint was left on from another session, turned it off");
            }
        }

        // The game treats an emergency stim as active until enough hours have passed since it was used, even one that already wore off.
        // The server can set the clock back to before that moment, and then sprinting is free until the clock catches up.
        public static void ClearStimFromFuture(float ServerHours)
        {
            EmergencyStim Stim = GameManager.GetEmergencyStimComponent();
            if (Stim == null || Stim.m_EmergencyStimParams == null)
            {
                return;
            }

            float LastUsage = Stim.m_EmergencyStimParams.m_LastUsageTimeInGameHours;
            if (LastUsage > ServerHours + c_ClockToleranceHours)
            {
                Stim.ResetEmergencyStim();
                Logger.Log(ConsoleColor.Yellow, $"[StaminaFix] Emergency stim used at hour {LastUsage}, but the server is at hour {ServerHours}. Reset it");
            }
        }
    }
}
