// Plays the long actions in the real game, alone in a throwaway world with a fake second player, and compares what they
// cost with what they should. Only runs when UserData/GameTest/run.txt exists. All saves go to UserData/GameTest/Saves.
using Il2Cpp;
using Il2CppTLD.Gear;
using Il2CppTLD.IntBackedUnit;
using Il2CppTLD.Interactions;
using Il2CppTLD.UI.Generics;
using LiteNetLib;
using LiteNetLib.Utils;
using MelonLoader;
using MelonLoader.Utils;
using SkyCoop;
using SkyCoopClient;
using SkyCoopServer;
using System.Collections;
using System.Globalization;
using UnityEngine;

[assembly: MelonInfo(typeof(SkyCoopGameTest.GameTest), "Sky Co-op game test", "1.0.0", "Trey1116")]
[assembly: MelonGame("Hinterland", "TheLongDark")]

namespace SkyCoopGameTest
{
    public class GameTest : MelonMod
    {
        private static readonly string s_Folder = Path.Combine(MelonEnvironment.UserDataDirectory, "GameTest");
        private static string Saves => Path.Combine(s_Folder, "Saves");
        private static bool s_Active = false;
        private static int s_Passed = 0;
        private static int s_Failed = 0;
        private static float s_StartedAt = 0;

        private static NetManager s_Friend = null;
        private static int s_FriendId = -1;

        private static void Write(string Line)
        {
            MelonLogger.Msg("[GameTest] " + Line);
            File.AppendAllText(Path.Combine(s_Folder, "results.txt"), $"{DateTime.Now:HH:mm:ss} {Line}\n");
        }

        private static void Check(bool Ok, string What)
        {
            if (Ok) { s_Passed++; } else { s_Failed++; }
            Write($"{(Ok ? "  ok    " : "  FAILED")} {What}");
        }

        private static string N(float Value) => Value.ToString("0.00", CultureInfo.InvariantCulture);

        public override void OnInitializeMelon()
        {
            s_Active = File.Exists(Path.Combine(s_Folder, "run.txt"));
            if (!s_Active) { return; }

            Directory.CreateDirectory(Path.Combine(Saves, "Survival"));
            Directory.CreateDirectory(Path.Combine(s_Folder, "SavesNoSync", "Survival"));
            File.WriteAllText(Path.Combine(s_Folder, "results.txt"), "");
            File.Delete(Path.Combine(s_Folder, "run.txt")); // One run only
            s_StartedAt = Time.realtimeSinceStartup;
            Application.runInBackground = true;
            MelonCoroutines.Start(Main());
        }

        // The real saves are never opened
        [HarmonyLib.HarmonyPatch(typeof(PersistentDataPath), "Init")]
        private static class PersistentDataPath_Init
        {
            private static void Postfix()
            {
                if (!s_Active) { return; }

                PersistentDataPath.m_Path = Saves;
                PersistentDataPath.m_PathNoSync = Path.Combine(s_Folder, "SavesNoSync");
                PersistentDataPath.m_PathSurvival = Path.Combine(Saves, "Survival");
                PersistentDataPath.m_PathNoSyncSurvival = Path.Combine(s_Folder, "SavesNoSync", "Survival");
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(ModMain), "GetNickName")]
        private static class ModMain_GetNickName
        {
            private static bool Prefix(ref string __result)
            {
                if (!s_Active) { return true; }
                __result = "GameTest";
                return false;
            }
        }

        // "Press any key to continue" on the screens before the main menu
        [HarmonyLib.HarmonyPatch(typeof(InputManager), "HasPressedKey")]
        private static class InputManager_HasPressedKey
        {
            private static void Postfix(ref bool __result)
            {
                if (s_Active) { __result = true; }
            }
        }

        // The same on the loading screen
        private static bool s_Loading = false;

        [HarmonyLib.HarmonyPatch(typeof(InputManager), "AnyButtonsOrKeysPressed")]
        private static class InputManager_AnyButtonsOrKeysPressed
        {
            private static void Postfix(ref bool __result)
            {
                if (s_Active && s_Loading) { __result = true; }
            }
        }

        private static bool IsLoading()
        {
            Panel_Loading Panel = InterfaceManager.GetPanel<Panel_Loading>();
            return Panel && Panel.gameObject.activeInHierarchy;
        }

        public override void OnUpdate()
        {
            if (!s_Active) { return; }

            // Goes on without focus, and never takes the mouse from whoever is using the PC
            Application.runInBackground = true;
            FreeMouse();
            s_Friend?.PollEvents();

            if (Time.realtimeSinceStartup - s_StartedAt > 1080)
            {
                Write("Took more than 18 minutes, giving up");
                Quit();
            }
        }

        public override void OnLateUpdate()
        {
            if (s_Active) { FreeMouse(); }
        }

        private static void FreeMouse()
        {
            if (Cursor.lockState != CursorLockMode.None) { Cursor.lockState = CursorLockMode.None; }
            if (!Cursor.visible) { Cursor.visible = true; }
        }

        private static void Quit()
        {
            s_Active = false;
            Write($"DONE, {s_Passed} ok, {s_Failed} failed");
            s_Friend?.Stop();
            Application.Quit();
        }

        private static void Shot(string Name)
        {
            try { ScreenCapture.CaptureScreenshot(Path.Combine(s_Folder, Name + ".png")); }
            catch (Exception e) { Write("No screenshot: " + e.Message); }
        }

        // Runs a part of the test, so that an error in it doesn't stop the others
        private static IEnumerator Run(string Name, Func<IEnumerator> Part, float Limit = 150)
        {
            Write("--- " + Name);
            Stack<IEnumerator> Running = new Stack<IEnumerator>();
            float EndAt = Time.realtimeSinceStartup + Limit;
            try { Running.Push(Part()); } catch (Exception e) { Check(false, Name + ": " + e); }

            while (Running.Count > 0)
            {
                object Value = null;
                try
                {
                    if (Time.realtimeSinceStartup > EndAt) { throw new TimeoutException($"took more than {Limit} seconds"); }
                    if (!Running.Peek().MoveNext()) { Running.Pop(); continue; }
                    Value = Running.Peek().Current;
                }
                catch (Exception e)
                {
                    Check(false, Name + ": " + e);
                    Shot("failed-" + Name.Replace(' ', '-'));
                    break;
                }
                if (Value is IEnumerator Inner) { Running.Push(Inner); } else { yield return Value; }
            }

            // A clean start for the next part
            try
            {
                InterfaceManager.TrySetPanelEnabled<Panel_Inventory_Examine>(false);
                InterfaceManager.TrySetPanelEnabled<Panel_Crafting>(false);
                InterfaceManager.TrySetPanelEnabled<Panel_BreakDown>(false);
                InterfaceManager.TrySetPanelEnabled<Panel_BodyHarvest>(false);
                InterfaceManager.TrySetPanelEnabled<Panel_SnowShelterBuild>(false);
                InterfaceManager.TrySetPanelEnabled<Panel_SnowShelterInteract>(false);
                InterfaceManager.TrySetPanelEnabled<Panel_Inventory>(false);
            }
            catch (Exception) { }
            yield return new WaitForSecondsRealtime(3);
        }

        private static IEnumerator Until(Func<bool> Ready, float Seconds, string What)
        {
            float EndAt = Time.realtimeSinceStartup + Seconds;
            float SayAt = Time.realtimeSinceStartup + 20;
            while (!Ready())
            {
                if (Time.realtimeSinceStartup > EndAt) { throw new TimeoutException("waited too long for " + What); }
                if (Time.realtimeSinceStartup > SayAt)
                {
                    SayAt += 20;
                    Write($"  waiting for {What}, scene {ModMain.GetCurrentSceneName()}");
                }
                yield return null;
            }
        }

        private static IEnumerator Main()
        {
            yield return Run("Start", StartWorld, 460);

            if (!ModMain.IsGameplayScene())
            {
                Shot("no-world");
                yield return new WaitForSecondsRealtime(2);
                Quit();
                yield break;
            }

            yield return Run("Nothing going on", Idle);
            yield return Run("Flashlight in the friend's hand", Flashlight);
            yield return Run("Reading", Read);
            yield return Run("Cancel reading", CancelRead);
            yield return Run("Taking clothes apart", TakeApart);
            yield return Run("Crafting", Craft, 200);
            yield return Run("Breaking down furniture", BreakDownSomething);
            yield return Run("Cutting up a rabbit", Rabbit);
            yield return Run("Repairing", Repair);
            yield return Run("Sharpening", Sharpen);
            yield return Run("Cost set to 0", Free);
            yield return Run("Cold and buffs", ColdAndBuffs, 260);
            yield return Run("Cooking", Cook);
            yield return Run("Sleeping", Sleep);
            yield return Run("Snow shelter", Shelter);
            Quit();
        }

        // ---- World ----
        private static void PassBootScreens(int Waited)
        {
            string State = "";
            foreach (EmptyScene Scene in UnityEngine.Object.FindObjectsOfType<EmptyScene>())
            {
                State += $" loading state {Scene.m_State}, result {Scene.m_ErrorResult}";
            }
            foreach (Panel_Boot Boot in UnityEngine.Object.FindObjectsOfType<Panel_Boot>())
            {
                bool Main = Boot.m_MainDisclaimer && Boot.m_MainDisclaimer.activeInHierarchy;
                State += $", screen {Boot.m_DisclaimerScreenIndex} of {Boot.m_DisclaimerScreenList.Length}, main {Main}, ready {Boot.ReadyToActivateScene}, loaded {Boot.m_SceneLoaded}, hold {Boot.m_HoldLoadingUntilInputGiven}, error {Boot.m_ErrorResult}";
                if (Waited < 5) { continue; }
                if (Main && Boot.m_ErrorResult == 0) { Boot.ReadyToActivateScene = true; }
                else if (!Main && Waited % 4 == 0 && !Boot.ReadyToActivateScene && Boot.m_DisclaimerScreenIndex < Boot.m_DisclaimerScreenList.Length) { Boot.OnNextDisclaimerScreen(); }
            }
            if (Waited % 10 == 0) { Write($"  waiting for the menu, scene {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name},{State}, focus {Application.isFocused}"); }
        }

        private static IEnumerator StartWorld()
        {
            float EndAt = Time.realtimeSinceStartup + 240;
            Panel_MainMenu Menu = null;
            int Waited = 0;
            while (true)
            {
                try { Menu = InterfaceManager.GetPanel<Panel_MainMenu>(); } catch (Exception) { Menu = null; }
                if (Menu && Menu.IsEnabled()) { break; }
                if (Time.realtimeSinceStartup > EndAt) { Shot("no-menu"); throw new TimeoutException("no main menu"); }
                try { PassBootScreens(Waited++); } catch (Exception e) { Write("  boot screens: " + e); }
                yield return new WaitForSecondsRealtime(1);
            }
            Write("In the main menu");
            Shot("menu");
            yield return new WaitForSecondsRealtime(8);

            if (PersistentDataPath.m_Path != Saves) { throw new Exception("Saves go to " + PersistentDataPath.m_Path + ", stopping"); }
            Write("Saves go to the test folder");

            FilesManager.SetSavesFolder(Saves);
            ModMain.Server = new Server(new DataStr.ServerConfig() { m_ServerName = "GameTest", m_Seed = 20270101, m_SceneToSpawn = "CampOffice", m_ExperienceMode = "Stalker" });
            ModMain.Server.StartServer();
            Write("The server runs");
            yield return new WaitForSecondsRealtime(1);
            ModMain.Client.ConnectToServer("localhost");

            yield return Until(() => ModMain.IsGameplayScene() && Me() != null && Me().m_GamePlayState == DataStr.PlayerData.GamePlayState.Alive && GameManager.GetPlayerManagerComponent(), 140, "the world");
            yield return new WaitForSecondsRealtime(5);
            s_Loading = true;
            yield return Until(() => !IsLoading(), 90, "the loading screen to go away");
            s_Loading = false;
            yield return new WaitForSecondsRealtime(8);
            Write($"In {ModMain.GetCurrentSceneName()}, {ExperienceModeManager.GetCurrentExperienceModeType()}");

            // The friend
            EventBasedNetListener Listener = new EventBasedNetListener();
            Listener.NetworkReceiveEvent += (Peer, Reader, _, _) =>
            {
                if (Reader.GetInt() != (int)Packet.Type.Welcome) { return; }
                s_FriendId = Reader.GetInt();
                NetDataWriter Name = new NetDataWriter();
                Name.Put((int)Packet.Type.Welcome);
                Name.Put("Friend");
                Peer.Send(Name, DeliveryMethod.ReliableOrdered);
            };
            s_Friend = new NetManager(Listener);
            s_Friend.Start();
            NetDataWriter Request = new NetDataWriter();
            Request.Put(Packet.c_Key);
            Request.Put(ModBuild.Number);
            s_Friend.Connect("127.0.0.1", new DataStr.ServerConfig().m_Port == 0 ? 0 : Server.c_DefaultPort, Request);
            yield return Until(() => s_FriendId >= 0, 20, "the friend");
            yield return new WaitForSecondsRealtime(1);
            Friend(3);
            Check(!ModMain.Server.m_Timeline.EveryoneIsSleeping(out int Exist, out _) && Exist == 2, $"two players are awake ({Exist})");
            Shot("world");
        }

        private static DataStr.PlayerData Me()
        {
            if (ModMain.Server == null || !ModMain.Client.m_IsReady) { return null; }
            return ModMain.Server.m_PlayersData.GetPlayer(ModMain.Client.GetMyId());
        }

        private static void Friend(int Action)
        {
            DataStr.PlayerData Player = ModMain.Server.m_PlayersData.GetPlayer(s_FriendId);
            Player.m_GamePlayState = DataStr.PlayerData.GamePlayState.Alive;
            Player.m_VisualData.m_LastAction = Action;
        }

        // ---- Measuring ----
        private struct Body
        {
            public float Calories, Thirst, Fatigue, Cold, HP, Clock, GameClock, Real, Burn;
        }

        private static Body Measure()
        {
            return new Body()
            {
                Calories = GameManager.GetHungerComponent().m_CurrentReserveCalories,
                Thirst = GameManager.GetThirstComponent().m_CurrentThirst,
                Fatigue = GameManager.GetFatigueComponent().m_CurrentFatigue,
                Cold = GameManager.GetFreezingComponent().m_CurrentFreezing,
                HP = GameManager.GetConditionComponent().m_CurrentHP,
                Clock = ModMain.Server.m_Timeline.m_ElapsedInGameHours,
                GameClock = GameManager.GetUniStorm().m_ElapsedHours + GameManager.GetUniStorm().m_ElapsedHoursAccumulator,
                Real = Time.realtimeSinceStartup,
            };
        }

        private static void Needs(float Calories = 2000, float Thirst = 20, float Fatigue = 20, float Cold = 0)
        {
            GameManager.GetHungerComponent().m_CurrentReserveCalories = Calories;
            GameManager.GetThirstComponent().m_CurrentThirst = Thirst;
            GameManager.GetFatigueComponent().m_CurrentFatigue = Fatigue;
            GameManager.GetFreezingComponent().m_CurrentFreezing = Cold;
            GameManager.GetConditionComponent().m_CurrentHP = GameManager.GetConditionComponent().m_MaxHP;
        }

        private static float s_ThirstPerHour = 0;

        // Thirst has the same rate whatever you do, so it shows how many hours were paid
        private static Body Compare(string Name, Body Before, float Hours, bool ClockStays = true)
        {
            Body After = Measure();
            float Clock = After.Clock - Before.Clock;
            float Paid = s_ThirstPerHour > 0 ? (After.Thirst - Before.Thirst) / s_ThirstPerHour : 0;
            Write($"  {Name}: {N(After.Real - Before.Real)} s, clock {N(Clock * 60)} min, game clock {N((After.GameClock - Before.GameClock) * 60)} min, calories {N(After.Calories - Before.Calories)}, thirst {N(After.Thirst - Before.Thirst)}, tired {N(After.Fatigue - Before.Fatigue)}, cold {N(After.Cold - Before.Cold)}, condition {N(After.HP - Before.HP)}, paid {N(Paid * 60)} min, expected {N(Hours * 60)}");
            if (ClockStays)
            {
                Check(Clock <= (After.Real - Before.Real + 2.5f) / 300f, "the shared clock kept its normal speed");
            }
            if (Hours >= 0)
            {
                float Off = Mathf.Abs(Paid - Hours - Clock);
                Check(Off < Mathf.Max(0.05f, Hours * 0.1f), $"costs the time shown, off by {N(Off * 60)} min");
            }
            Check(Mathf.Approximately(GameManager.m_TimeOfDay.m_WeatherSystem.m_DayLengthScale, 1f), "time scale is back to 1");
            return After;
        }

        private static GearItem Give(string Name, int Units = 1)
        {
            GearItem Gear = GameManager.GetPlayerManagerComponent().InstantiateItemInPlayerInventory(Name, Units, 1f);
            if (!Gear) { throw new Exception("can't make " + Name); }
            GearsSync.GearManualPatch(Gear);
            return Gear;
        }

        // ---- Parts ----
        private static IEnumerator Idle()
        {
            GameObject Lamp = new GameObject("GameTestLight"); // So that it's never too dark to work
            Lamp.transform.position = GameManager.GetPlayerTransform().position + Vector3.up * 2;
            Lamp.AddComponent<Light>().intensity = 3;
            Needs();
            yield return new WaitForSecondsRealtime(2);
            Body Before = Measure();
            yield return new WaitForSecondsRealtime(30);
            Body After = Compare("30 seconds of standing around", Before, -1);
            s_ThirstPerHour = (After.Thirst - Before.Thirst) / (After.GameClock - Before.GameClock);
            Write($"  thirst per hour {N(s_ThirstPerHour)}, calories per hour {N((Before.Calories - After.Calories) / (After.GameClock - Before.GameClock))}");
        }

        private static Panel_Inventory_Examine Examine(GearItem Gear)
        {
            Panel_Inventory_Examine Panel = InterfaceManager.GetPanel<Panel_Inventory_Examine>();
            Panel.m_GearItem = Gear;
            Panel.Enable(true, ComingFromScreenCategory.NotUI);
            Panel.m_GearItem = Gear;
            Panel.RefreshMainWindow();
            return Panel;
        }

        private static GearItem s_Book = null;

        private static IEnumerator Read()
        {
            s_Book = Give("GEAR_BookFireStarting");
            ResearchItem Book = s_Book.m_ResearchItem;
            Write($"  the book takes {N(Book.GetTimeRequirementHoursPrecise())} hours");
            Panel_Inventory_Examine Panel = Examine(s_Book);
            yield return new WaitForSecondsRealtime(1);
            Needs();
            float Had = Book.m_ElapsedHours;
            Panel.m_HoursToRead = 60;
            Body Before = Measure();
            Panel.OnRead();
            yield return new WaitForSecondsRealtime(1.5f);
            Check(Panel.IsReading(), "is reading");
            Panel_HUD HUD = InterfaceManager.GetPanel<Panel_HUD>();
            Check(HUD.m_AccelTimePopup && HUD.m_AccelTimePopup.gameObject.activeInHierarchy, "the bar with Cancel is on the screen");
            Shot("reading");
            yield return Until(() => !Panel.IsReading(), 40, "the end of the chapter");
            yield return null;
            Compare("an hour of reading", Before, 1);
            Check(Mathf.Abs(Book.m_ElapsedHours - Had - 1) < 0.02f, $"the book kept {N((Book.m_ElapsedHours - Had) * 60)} minutes");
        }

        private static IEnumerator CancelRead()
        {
            ResearchItem Book = s_Book.m_ResearchItem;
            Panel_Inventory_Examine Panel = Examine(s_Book);
            yield return new WaitForSecondsRealtime(1);
            Needs();
            float Had = Book.m_ElapsedHours;
            Panel.m_HoursToRead = 60;
            Body Before = Measure();
            Panel.OnRead();
            yield return new WaitForSecondsRealtime(Panel.m_ReadTimeSeconds / 2);
            Panel.OnProgressBarCancel();
            yield return new WaitForSecondsRealtime(1);
            float Kept = Book.m_ElapsedHours - Had;
            Check(!Panel.IsReading(), "stopped");
            Check(Kept > 0.2f && Kept < 0.9f, $"the book kept {N(Kept * 60)} minutes");
            Compare("half an hour of reading", Before, Kept);
        }

        private static IEnumerator TakeApart()
        {
            GearItem Shirt = Give("GEAR_CottonShirt");
            int Cloth = GameManager.GetInventoryComponent().NumGearInInventory("GEAR_Cloth");
            float Hours = Shirt.m_Harvest.m_DurationMinutes / 60f;
            Panel_Inventory_Examine Panel = Examine(Shirt);
            yield return new WaitForSecondsRealtime(1);
            Needs();
            Body Before = Measure();
            Panel.StartHarvest();
            yield return new WaitForSecondsRealtime(1);
            Check(Panel.IsHarvesting(), "is working");
            yield return Until(() => !Panel.IsHarvesting(), 40, "the end");
            yield return null;
            Compare("a shirt", Before, Hours);
            int Got = GameManager.GetInventoryComponent().NumGearInInventory("GEAR_Cloth") - Cloth;
            Check(Got > 0, $"got {Got} cloth");
        }

        private static IEnumerator Craft()
        {
            Panel_Crafting Panel = InterfaceManager.GetPanel<Panel_Crafting>();
            Panel.Enable(true, false);
            yield return new WaitForSecondsRealtime(2);

            // The longest one that needs no water or powder
            BlueprintData Best = null;
            Write($"  {Panel.m_Blueprints.Count} blueprints");
            foreach (BlueprintData Blueprint in Panel.m_Blueprints)
            {
                if (Blueprint.m_RequiredGear == null || Blueprint.m_RequiredGear.Length == 0) { continue; }
                if (Blueprint.m_RequiredPowder != null && Blueprint.m_RequiredPowder.Length > 0 || Blueprint.m_RequiredLiquid != null && Blueprint.m_RequiredLiquid.Length > 0) { continue; }
                if (Blueprint.m_UsesPhoto || Blueprint.Locked || (int)Blueprint.m_CraftingResultType != 0 || Blueprint.GetCraftedResult() == null) { continue; }
                if (Best == null || Blueprint.m_DurationMinutes > Best.m_DurationMinutes) { Best = Blueprint; }
            }
            if (Best == null) { throw new Exception("no blueprint"); }
            Write($"  {Best.name}, {Best.m_DurationMinutes} minutes, made at {Best.m_RequiredCraftingLocation}");
            Best.m_RequiredCraftingLocation = CraftingLocation.Anywhere; // There is no workbench here
            Best.m_RequiredTool = null;
            Best.m_RequiresLitFire = false;
            foreach (var Need in Best.m_RequiredGear)
            {
                Give(Need.m_Item.name, Math.Max(1, Need.m_Count));
            }
            Panel.Enable(false, false);
            yield return new WaitForSecondsRealtime(1);
            Panel.Enable(true, false);
            yield return new WaitForSecondsRealtime(1);
            Panel.ApplyFilter();
            int Index = -1;
            for (int i = 0; i < Panel.m_FilteredBlueprints.Count; i++)
            {
                if (Panel.m_FilteredBlueprints[i].name == Best.name) { Index = i; }
            }
            if (Index < 0) { throw new Exception("the blueprint isn't on the list"); }
            Panel.RefreshSelectedBlueprint(Index);
            yield return null;
            Needs();
            // Long crafts offer to work on it for half an hour at a time. Do all of it.
            CraftingRequirementTimeSelect Select = Panel.m_RequirementContainer.m_TimeSelect;
            Write($"  panel offers {Select.m_DisplayedCraftingTime} of {Select.m_TotalCraftingTime} minutes");
            Select.m_DisplayedCraftingTime = Select.m_TotalCraftingTime;
            float Hours = Mathf.Max(0.12f, Panel.GetFinalCraftingTimeWithAllModifiers() / 60f); // The game's own minimum
            int Items = GameManager.GetInventoryComponent().m_Items.Count;
            Body Before = Measure();
            Panel.OnBeginCrafting();
            yield return new WaitForSecondsRealtime(1);
            Check(Panel.m_CraftingOperation.InProgress, "is crafting");
            Shot("crafting");
            yield return Until(() => !Panel.m_CraftingOperation.InProgress, 60, "the end");
            yield return new WaitForSecondsRealtime(1);
            Compare(Best.name, Before, Hours);
            string Result = Best.m_CraftedResultGear ? Best.m_CraftedResultGear.name : "";
            Check(Result == "" || GameManager.GetInventoryComponent().NumGearInInventory(Result) > 0, $"got {Result}");
        }

        private static IEnumerator BreakDownSomething()
        {
            BreakDown Best = null;
            foreach (BreakDown Thing in BreakDown.m_BreakDownObjects)
            {
                if (!Thing || !Thing.gameObject.activeInHierarchy || Thing.RequiresTool() || Thing.m_CorpseRemoval) { continue; }
                if (!Best || Thing.m_TimeCostHours > Best.m_TimeCostHours) { Best = Thing; }
            }
            if (!Best) { throw new Exception("nothing to break down here"); }
            Write($"  {Best.name}, {N(Best.m_TimeCostHours * 60)} minutes");
            Panel_BreakDown Panel = InterfaceManager.GetPanel<Panel_BreakDown>();
            Panel.m_BreakDown = Best;
            Panel.Enable(true);
            yield return new WaitForSecondsRealtime(1);
            Needs();
            float Hours = Panel.m_DurationHours;
            Write($"  the panel says {N(Hours * 60)} minutes");
            Body Before = Measure();
            Panel.OnBreakDown();
            yield return new WaitForSecondsRealtime(1);
            Check(Panel.IsBreakingDown(), "is working");
            yield return Until(() => !Panel.IsBreakingDown(), 60, "the end");
            yield return new WaitForSecondsRealtime(1);
            Compare(Best ? Best.name : "furniture", Before, Hours);
            Check(!Best || !Best.gameObject.activeInHierarchy, "it is gone");
        }

        private static IEnumerator Rabbit()
        {
            Give("GEAR_Knife");
            GearItem Carcass = Give("GEAR_RabbitCarcass");
            BodyHarvest Body = Carcass.GetComponent<BodyHarvest>();
            float Meat = FireHook.ConvertWeightVolume(Body.m_MeatAvailableKG);
            Panel_BodyHarvest Panel = InterfaceManager.GetPanel<Panel_BodyHarvest>();
            Panel.Enable(true, Body, false, ComingFromScreenCategory.NotUI);
            yield return new WaitForSecondsRealtime(1);
            for (int i = 0; i < 4; i++) { Panel.OnIncreaseMeatHarvest(); yield return null; }
            Panel.OnIncreaseHideHarvest();
            yield return new WaitForSecondsRealtime(0.5f);
            Needs();
            float Hours = Mathf.Max(1, Mathf.RoundToInt(Panel.m_HarvestTimeMinutes * LongActionHook.c_DurationScale)) / 60f;
            Write($"  {Panel.m_Tools.Count} tools, meat {N(FireHook.ConvertWeightVolume(Panel.m_MenuItem_Meat.HarvestAmount))} kg");
            Write($"  {N(Meat)} kg, original time {N(Panel.m_HarvestTimeMinutes)} minutes");
            Body Before = Measure();
            Panel.OnHarvest();
            yield return new WaitForSecondsRealtime(1);
            Check(Panel.IsHarvesting(), "is working");
            yield return Until(() => !Panel.IsHarvesting(), 60, "the end");
            yield return new WaitForSecondsRealtime(1);
            Compare("a rabbit", Before, Hours);
            Check(GameManager.GetInventoryComponent().NumGearInInventory("GEAR_RawMeatRabbit") > 0, "got the meat");
        }

        // What the mod is going to charge for the action that just started
        private static float Charged()
        {
            return (float)typeof(LongActionHook).GetField("s_ChargedHours", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
        }

        private static IEnumerator Repair()
        {
            Give("GEAR_SewingKit");
            Give("GEAR_Cloth", 5);
            GearItem Coat = Give("GEAR_CottonShirt");
            Coat.SetNormalizedHP(0.4f, true);
            float Had = Coat.GetNormalizedCondition();
            Panel_Inventory_Examine Panel = Examine(Coat);
            yield return new WaitForSecondsRealtime(1);
            Panel.OnSelectRepairButton();
            yield return new WaitForSecondsRealtime(1);
            Needs();
            Body Before = Measure();
            Write($"  can repair {Panel.CanRepair()}, takes {Coat.m_Repairable.m_DurationMinutes} minutes before skills");
            Panel.OnRepair();
            yield return null;
            if (!Panel.IsRepairing()) { Panel.OnSelectRepairTool(); }
            yield return new WaitForSecondsRealtime(1);
            Check(Panel.IsRepairing(), "is working");
            float Hours = Charged();
            yield return Until(() => !Panel.IsRepairing(), 40, "the end");
            yield return null;
            Compare("repairing a shirt", Before, Hours);
            Write($"  charged {N(Hours * 60)} minutes");
            Write($"  condition {N(Had)} to {N(Coat.GetNormalizedCondition())}, repairing can fail");
        }

        private static IEnumerator Sharpen()
        {
            Give("GEAR_SharpeningStone");
            GearItem Knife = Give("GEAR_Knife");
            Knife.SetNormalizedHP(0.4f, true);
            float Had = Knife.GetNormalizedCondition();
            Panel_Inventory_Examine Panel = Examine(Knife);
            yield return new WaitForSecondsRealtime(1);
            Panel.OnSelectSharpenButton();
            yield return new WaitForSecondsRealtime(1);
            Needs();
            Body Before = Measure();
            Panel.OnSharpen();
            yield return new WaitForSecondsRealtime(1);
            Check(Panel.IsSharpening(), "is working");
            float Hours = Charged();
            yield return Until(() => !Panel.IsSharpening(), 40, "the end");
            yield return null;
            Compare("sharpening a knife", Before, Hours);
            Check(Knife.GetNormalizedCondition() > Had, $"condition {N(Had)} to {N(Knife.GetNormalizedCondition())}");
        }

        // Only the cost: there is no snow in here
        private static IEnumerator Shelter()
        {
            Give("GEAR_Stick", 20);
            Give("GEAR_Cloth", 10);
            SnowShelter Shelter = GameManager.GetSnowShelterManager().InstantiateSnowShelter();
            Shelter.transform.position = GameManager.GetPlayerTransform().position + GameManager.GetPlayerTransform().forward * 2.5f;
            Panel_SnowShelterBuild Panel = InterfaceManager.GetPanel<Panel_SnowShelterBuild>();
            Panel.SetSnowShelterInstance(Shelter);
            Panel.Enable(true);
            yield return new WaitForSecondsRealtime(1);
            Needs();
            float Hours = Panel.m_DurationHours;
            Write($"  the panel says {N(Hours * 60)} minutes");
            Body Before = Measure();
            Panel.OnBuild();
            yield return new WaitForSecondsRealtime(1);
            Check(Panel.IsBuilding(), "is building");
            Shot("shelter");
            yield return Until(() => !Panel.IsBuilding(), 40, "the end");
            yield return null;
            Compare("building a snow shelter", Before, Hours);
            yield return new WaitForSecondsRealtime(3);

            Shelter = SnowShelterManager.m_SnowShelters.Count > 0 ? SnowShelterManager.m_SnowShelters[0] : null;
            if (!Shelter) { throw new Exception("the shelter is gone"); }
            Panel_SnowShelterInteract Use = InterfaceManager.GetPanel<Panel_SnowShelterInteract>();
            Use.SetSnowShelterInstance(Shelter);
            Use.Enable(true);
            yield return new WaitForSecondsRealtime(1);
            Use.OnSelectDismantleButton();
            yield return new WaitForSecondsRealtime(0.5f);
            Needs();
            Hours = Shelter.m_MinutesToDismantle / 60f;
            Before = Measure();
            Use.OnDismantle();
            yield return new WaitForSecondsRealtime(1);
            Check(Use.IsDismantling(), "is dismantling");
            yield return Until(() => !Use.IsDismantling(), 40, "the end");
            yield return null;
            Compare("dismantling it", Before, Hours);
        }

        private static IEnumerator Free()
        {
            int Was = Settings.m_Options.m_LongActionCost;
            Settings.m_Options.m_LongActionCost = 0;
            try
            {
                Panel_Inventory_Examine Panel = Examine(Give("GEAR_BookFireStarting"));
                yield return new WaitForSecondsRealtime(1);
                Needs();
                Panel.m_HoursToRead = 60;
                Body Before = Measure();
                Panel.OnRead();
                yield return new WaitForSecondsRealtime(1);
                yield return Until(() => !Panel.IsReading(), 40, "the end of the chapter");
                yield return null;
                Compare("reading for free", Before, 0);
            }
            finally { Settings.m_Options.m_LongActionCost = Was; }
        }

        private static Fire s_Fire = null;
        private static FireplaceInteraction s_Fireplace = null;
        private static string s_FireGUID = "";

        private static DataStr.FireSyncData ServerFire()
        {
            return ModMain.Server.m_ScenesData.GetFire(s_FireGUID, ModMain.GetCurrentSceneName());
        }

        private static IEnumerator ColdAndBuffs()
        {
            foreach (FireplaceInteraction Place in UnityEngine.Object.FindObjectsOfType<FireplaceInteraction>())
            {
                if (Place.Fire && Place.m_CookingSlots != null && Place.m_CookingSlots.Count > 1) { s_Fireplace = Place; s_Fire = Place.Fire; break; }
            }
            if (!s_Fire) { throw new Exception("no stove here"); }

            PlayerManager PM = GameManager.GetPlayerManagerComponent();
            Panel_Inventory_Examine Panel = Examine(Give("GEAR_BookCooking"));

            // Without a fire, in the cold
            Freezing Cold = GameManager.GetFreezingComponent();
            Needs(Cold: 10);
            PM.ApplyFreezingBuff(0, 1f, 2f, 2f);
            float Buff = PM.m_FreezingBuffHoursRemaining;
            Panel.m_HoursToRead = 60;
            Body Before = Measure();
            Panel.OnRead();
            yield return new WaitForSecondsRealtime(1);
            yield return Until(() => !Panel.IsReading(), 40, "the end of the chapter");
            yield return null;
            Body After = Compare("reading without a fire", Before, 1);
            Write($"  body temperature {N(Cold.CalculateBodyTemperature())}, rate per hour {N(Cold.m_CurrentFreezingPerHour)}");
            Check(Mathf.Abs(Buff - PM.m_FreezingBuffHoursRemaining - 1) < 0.15f, $"an hour of reading used {N((Buff - PM.m_FreezingBuffHoursRemaining) * 60)} minutes of the warmth of a tea");

            // Next to one
            s_FireGUID = FireHook.GetGUID(s_Fire.gameObject);
            Transform Player = GameManager.GetPlayerTransform();
            PM.TeleportPlayer(s_Fire.transform.position + (Player.position - s_Fire.transform.position).normalized * 1.2f, Player.rotation);
            ClientSend.SendStartFire(s_FireGUID, 4 * 3600, 40, 3, 8, 60, false, s_Fireplace.m_CookingSlots.Count);
            yield return Until(() => ServerFire() != null && ServerFire().m_FireState == 6 && s_Fire.GetFireState() == FireState.FullBurn, 90, "the fire");
            yield return new WaitForSecondsRealtime(15);
            Needs(Cold: 90);
            yield return new WaitForSecondsRealtime(5);
            Body Idle = Measure();
            yield return new WaitForSecondsRealtime(5);
            float PerSecond = (Idle.Cold - Measure().Cold) / 5f;
            Panel.m_HoursToRead = 60;
            Before = Measure();
            Panel.OnRead();
            yield return new WaitForSecondsRealtime(1);
            yield return Until(() => !Panel.IsReading(), 40, "the end of the chapter");
            yield return null;
            After = Compare("reading at the fire", Before, 1);
            float Warmed = Before.Cold - After.Cold, Normal = PerSecond * (After.Real - Before.Real);
            Check(Warmed < Normal * 1.5f + 1f, $"warmed up by {N(Warmed)}, standing there would be {N(Normal)}");
        }

        private static Comps.GearCookingVisual OnStove(string Result)
        {
            foreach (Comps.GearCookingVisual Visual in UnityEngine.Object.FindObjectsOfType<Comps.GearCookingVisual>())
            {
                if (Visual.m_Gear && Visual.m_FireGUID == s_FireGUID && (Result == "" || Visual.m_CookingResult == Result)) { return Visual; }
            }
            return null;
        }

        // The friend stands in front of the camera, seen from the side, and looks a bit down
        private static IEnumerator Flashlight()
        {
            Comps.NetworkPlayer Friend = PlayersManager.GetPlayer(s_FriendId);
            Transform Me = GameManager.GetPlayerTransform();
            Friend.transform.position = Me.position + Me.forward * 1.6f;
            Friend.transform.rotation = Me.rotation * Quaternion.Euler(0, 90, 0);
            Friend.m_Tilt = 20;
            Friend.gameObject.SetActive(true);

            foreach (string Name in new string[] { "GEAR_Flashlight", "GEAR_Flashlight_LongLasting" })
            {
                Comps.OtherPlayerGear Gear = null;
                foreach (Comps.OtherPlayerGear Held in Friend.m_VisualGears) { if (Held.m_GearName == Name) { Gear = Held; } }
                if (!Gear) { Write($"  {Name} isn't there, needs the DLC?"); continue; }

                foreach (int State in new int[] { GearLights.Unlit, GearLights.Lit, GearLights.LitHigh })
                {
                    Friend.SetGear(Name, State);
                    yield return new WaitForSecondsRealtime(2);
                    Light Beam = Gear.transform.FindChild("RemoteFlashlight").GetComponent<Light>();
                    Check(Gear.gameObject.activeInHierarchy, $"{Name} is in the hand");
                    Check(Beam.enabled == (State != GearLights.Unlit), $"{Name} state {State}, light {Beam.enabled}, {Beam.type}, intensity {N(Beam.intensity)}, range {N(Beam.range)}, angle {N(Beam.spotAngle)}");
                    float Off = Vector3.Angle(Beam.transform.forward, Friend.transform.rotation * Quaternion.Euler(20, 0, 0) * Vector3.forward);
                    Check(Off < 3, $"it points {N(Off)} degrees away from where the friend looks");
                    float FromHand = Vector3.Distance(Beam.transform.position, Gear.transform.parent.position);
                    Check(FromHand < 0.5f, $"the lens is {N(FromHand)} m from the wrist");
                    Shot($"flashlight-{Name}-{State}");
                    yield return new WaitForSecondsRealtime(1);
                }
            }
            Friend.SetGear("", 0);
            Friend.gameObject.SetActive(false);

            // What the others would be told about a flashlight of ours
            FlashlightItem Mine = Give("GEAR_Flashlight").m_FlashlightItem;
            Mine.m_State = FlashlightItem.State.High;
            Check(GearLights.GetState(Mine.m_GearItem) == GearLights.LitHigh, "a high beam is sent as one");
            Mine.m_PreviousState = FlashlightItem.State.Low;
            Mine.m_State = FlashlightItem.State.Paused;
            Check(GearLights.GetState(Mine.m_GearItem) == GearLights.Lit, "a hidden one is still on");
            Mine.m_State = FlashlightItem.State.Off;
            Check(GearLights.GetState(Mine.m_GearItem) == GearLights.Unlit, "one that is off is sent as off");
        }

        private static IEnumerator Cook()
        {
            if (ServerFire() == null) { throw new Exception("no fire"); }

            GearItem Pot = Give("GEAR_CookingPot");
            FireHook.DoCookingAction("DoFirePickerAction", Pot, s_Fireplace.gameObject);
            yield return Until(() => OnStove(""), 20, "the pot");
            string PotGUID = OnStove("").m_Gear.m_GUID;
            ClientSend.SendGearRecipe(PotGUID, "BadWater", 1f);
            yield return Until(() => OnStove("BadWater"), 20, "the snow");
            GearItem Meat = Give("GEAR_RawMeatRabbit");
            string Cooked = Meat.m_Cookable.m_CookedPrefab.name;
            FireHook.DoCookingAction("DoFirePickerAction", Meat, s_Fireplace.gameObject);
            yield return Until(() => OnStove(Cooked), 20, "the meat");
            yield return new WaitForSecondsRealtime(3);

            Comps.GearCookingVisual Snow = OnStove("BadWater"), MeatVisual = OnStove(Cooked);
            Write($"  snow {N(Snow.m_BeingCookedTime * 60)} of {N(Snow.m_CookingTime * 60)} min, meat {N(MeatVisual.m_BeingCookedTime * 60)} of {N(MeatVisual.m_CookingTime * 60)} min, burns after {N(MeatVisual.m_BurningTime * 60)}");
            Needs();
            Body Before = Measure();
            float Hours = Snow.GetPassTimeSeconds() / 3600f, Fuel = ServerFire().RemaningTime();
            string SnowGUID = Snow.m_Gear.m_GUID, MeatGUID = MeatVisual.m_Gear.m_GUID;
            FireHook.HandlePassTime(Snow.m_Gear);
            yield return new WaitForSecondsRealtime(1.5f);
            Panel_GenericProgressBar Bar = InterfaceManager.GetPanel<Panel_GenericProgressBar>();
            Check(Bar.IsEnabled(), "the bar is on the screen");
            Shot("cooking");
            yield return Until(() => !Bar.IsEnabled(), 30, "the bar");
            yield return new WaitForSecondsRealtime(3);
            Compare("waiting for the snow", Before, Hours);
            DataStr.SceneData Scene = ModMain.Server.m_ScenesData.GetSceneData(ModMain.GetCurrentSceneName());
            Check(Scene.m_Gears[SnowGUID].m_Visual.m_CookingResult == "GoodWater", "the snow is melted");
            DataStr.GearDataVisual OnServer = Scene.m_Gears[MeatGUID].m_Visual;
            Comps.GearCookingVisual Mine = OnStove(Cooked);
            Write($"  meat {N(OnServer.m_BeingCookedTime * 60)} min");
            Check(Mine && Mine.GetState() != GearsSync.CookedState.Overcooked, "the meat isn't burned");
            float Burned = (Fuel - ServerFire().RemaningTime()) / 3600f;
            Check(Mathf.Abs(Burned - Hours) < 0.1f, $"the fire burned {N(Burned * 60)} minutes for {N(Hours * 60)}");
            Shot("cooked");
        }

        private static IEnumerator Sleep()
        {
            Bed Bed = null;
            foreach (Bed Found in UnityEngine.Object.FindObjectsOfType<Bed>()) { if (Found.gameObject.activeInHierarchy) { Bed = Found; } }
            if (!Bed) { throw new Exception("no bed here"); }

            Needs(Fatigue: 80);
            SleepHook.s_DesiredTimeToSleep = 10 * 3600;
            Friend(3);
            Body Before = Measure();
            SleepHook.OnStartSleeping(GameManager.GetRestComponent(), Bed);
            yield return new WaitForSecondsRealtime(8);
            Check(GameManager.GetRestComponent().IsSleeping(), "is asleep");
            Compare("8 seconds asleep while the friend works", Before, -1);

            Friend(7);
            yield return new WaitForSecondsRealtime(2);
            Before = Measure();
            yield return new WaitForSecondsRealtime(8);
            Body After = Measure();
            Shot("sleeping");
            Write($"  8 seconds asleep together: clock {N((After.Clock - Before.Clock) * 60)} min, game clock {N((After.GameClock - Before.GameClock) * 60)} min, tired {N(After.Fatigue - Before.Fatigue)}");
            Check(After.Clock - Before.Clock > 0.5f, "the night passes when both sleep");
            Friend(3);
            SleepHook.OnCancle();
            yield return new WaitForSecondsRealtime(3);
            Check(!GameManager.GetRestComponent().IsSleeping(), "is awake again");
            Before = Measure();
            yield return new WaitForSecondsRealtime(6);
            Compare("awake again", Before, -1);
        }
    }
}
