using Il2Cpp;
using SkyCoop;
using SkyCoopServer;
using UnityEngine;

namespace SkyCoopClient
{
    // The game has no timed autosave on PC, so without this a crash loses everything since the last nap or door.
    // The host saves together with the world, so that after a crash both are from the same moment.
    public static class CharacterAutosave
    {
        const float c_Period = Server.c_AutoSavePeriod;
        const float c_RetryPeriod = 1;

        static float s_SecondsLeft = c_Period;
        static float s_SecondsToRetry = 0;

        public static void OnWorldSaved()
        {
            s_SecondsLeft = 0;
        }

        // Called for every save, so the game's own ones (sleeping, doors, injuries) push the next one back.
        public static void OnCharacterSaved()
        {
            s_SecondsLeft = c_Period;
        }

        public static void Update()
        {
            if (!IsPlaying())
            {
                s_SecondsLeft = c_Period;
                return;
            }

            bool Hosting = ModMain.Server != null && ModMain.Server.m_IsReady;
            if (!Hosting)
            {
                s_SecondsLeft -= Time.unscaledDeltaTime;
            }
            s_SecondsToRetry -= Time.unscaledDeltaTime;

            if (s_SecondsLeft > 0 || s_SecondsToRetry > 0)
            {
                return;
            }
            s_SecondsToRetry = c_RetryPeriod;

            if (IsGoodMoment())
            {
                SkyCoop.Logger.Log(ConsoleColor.Green, "[CharacterAutosave] Saving character");
                // Shows the save icon, and ends up in OnCharacterSaved.
                GameManager.TriggerSurvivalSaveAndDisplayHUDMessage();
            }
        }

        static bool IsPlaying()
        {
            return ModMain.Client != null && ModMain.Client.m_IsReady
                && !ModMain.s_MapEditor
                && ModMain.IsGameplayScene()
                && GameManager.m_PlayerManager
                // Never write into a save that isn't this server's character.
                && MenuHook.TryGetCharacterSaveLabel(out _);
        }

        static bool IsGoodMoment()
        {
            // Spectators are healed when they start watching, so their health doesn't tell that they are dead.
            if (GameManager.s_IsGameplaySuspended || PlayersManager.s_Spectator
                || GameManager.GetConditionComponent().IsConsideredDead()
                || GameManager.GetBrokenBody().HasAffliction
                || GameManager.GetRestComponent().IsSleeping()
                || SleepHook.s_PassingTime
                || PlayersManager.IsCurrentWorking())
            {
                return false;
            }

            switch (GameManager.GetPlayerManagerComponent().GetControlMode())
            {
                case PlayerControlMode.Normal:
                case PlayerControlMode.BigCarry:
                case PlayerControlMode.InVehicle:
                case PlayerControlMode.InSnowShelter:
                case PlayerControlMode.InSeat:
                    break;
                default:
                    return false;
            }

            // The game's own checks: the first covers loading, falling, climbing and thin ice, the second open menus,
            // struggles and a save that is still being written. Waiting here instead of letting the game queue the save
            // keeps it from going off later, when the checks above may not hold.
            return GameManager.AllowedToSave(SaveState.Autosave) && !GameManager.SaveShouldBePending();
        }
    }
}
