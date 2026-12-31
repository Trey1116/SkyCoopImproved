using Il2Cpp;
using Il2CppTLD.Gameplay;
using SkyCoop;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyCoopClient
{
    // The game decides which interior is behind each prepper cache hatch once, when a survival game starts,
    // and keeps the result in the player's own save. The server never sees it, so every player rolls their own.
    // Here the roll is made from the world seed instead, both for new characters and for loaded saves.
    public static class PrepperCacheHook
    {
        public static bool s_Distributing = false;
        private static readonly Dictionary<int, BunkerInteriorSpecification[]> s_OriginalInteriors = new Dictionary<int, BunkerInteriorSpecification[]>();

        // The roll may reorder the interiors asset, and it stays reordered until the game is closed.
        // Remember the order it shipped with, before the first roll of any kind, singleplayer included.
        private static void RememberInteriorsOrder(BunkerDistributor Distributor)
        {
            var Interiors = Distributor.m_BunkerInteriors;
            int ID = Distributor.GetInstanceID();
            if (Interiors == null || s_OriginalInteriors.ContainsKey(ID)) { return; }

            BunkerInteriorSpecification[] Original = new BunkerInteriorSpecification[Interiors.Length];
            for (int i = 0; i < Interiors.Length; i++)
            {
                Original[i] = Interiors[i];
            }
            s_OriginalInteriors.Add(ID, Original);
        }

        private static void RestoreInteriorsOrder(BunkerDistributor Distributor)
        {
            var Interiors = Distributor.m_BunkerInteriors;
            if (Interiors == null || !s_OriginalInteriors.TryGetValue(Distributor.GetInstanceID(), out var Original)) { return; }

            for (int i = 0; i < Interiors.Length && i < Original.Length; i++)
            {
                Interiors[i] = Original[i];
            }
        }

        private static string Describe(BunkerDistributor Distributor)
        {
            List<string> Lines = new List<string>();
            var Replacements = Distributor.m_Replacements;
            if (Replacements != null)
            {
                for (int i = 0; i < Replacements.Count; i++)
                {
                    BunkerLocationReference Location = Replacements[i].m_LocationReference;
                    BunkerInteriorSpecification Interior = Replacements[i].m_ReplacementInterior;
                    Lines.Add($"{(Location != null ? Location.Guid : "none")} = {(Interior != null ? Interior.name : "none")}");
                }
            }
            Lines.Sort(StringComparer.Ordinal);
            return string.Join("\n", Lines);
        }

        private static string Roll(BunkerDistributor Distributor)
        {
            Distributor.ClearReplacementData();
            Distributor.DistributeBunkerInteriors(); // Seeded by the patch below.
            return Describe(Distributor);
        }

        // Rolls twice, to be sure that the world seed is the only thing that decides the result.
        private static bool ApplySeededLayout(BunkerDistributor Distributor)
        {
            string First = Roll(Distributor);
            string Second = Roll(Distributor);

            // Both players should have the same number here.
            SkyCoop.Logger.Log(ConsoleColor.Cyan, $"[PrepperCaches] World seed {MenuHook.s_LastMultiplayerWorldSeed} Layout {ModMain.GetDeterministicSeed(Second)}\n{Second}");

            if (First != Second || string.IsNullOrEmpty(Second))
            {
                SkyCoop.Logger.Log(ConsoleColor.Red, "[PrepperCaches] Layout is empty or doesn't follow the world seed, players may have different prepper caches!");
                return false;
            }
            return true;
        }

        [HarmonyLib.HarmonyPatch(typeof(BunkerDistributor), "DistributeBunkerInteriors")]
        private static class BunkerDistributor_DistributeBunkerInteriors
        {
            private static void Prefix(BunkerDistributor __instance, out UnityEngine.Random.State __state)
            {
                __state = UnityEngine.Random.state;
                RememberInteriorsOrder(__instance);
                if (!ModMain.IsMultiplayer()) { return; }

                RestoreInteriorsOrder(__instance);
                s_Distributing = true;
                UnityEngine.Random.InitState(MenuHook.s_LastMultiplayerWorldSeed);
            }

            private static void Postfix(UnityEngine.Random.State __state)
            {
                if (!s_Distributing) { return; }

                s_Distributing = false;
                UnityEngine.Random.state = __state;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(BunkerDistributor), "GetBunkerLocations")]
        private static class BunkerDistributor_GetBunkerLocations
        {
            // Gives the roll its own sorted list, so load order can't matter.
            private static void Postfix(ref Il2CppSystem.Collections.Generic.IList<BunkerLocationReference> __result)
            {
                if (!s_Distributing || __result == null) { return; }

                var Collection = __result.Cast<Il2CppSystem.Collections.Generic.ICollection<BunkerLocationReference>>();
                List<BunkerLocationReference> Locations = new List<BunkerLocationReference>();
                for (int i = 0; i < Collection.Count; i++)
                {
                    Locations.Add(__result[i]);
                }

                var Sorted = new Il2CppSystem.Collections.Generic.List<BunkerLocationReference>();
                foreach (BunkerLocationReference Location in Locations.OrderBy(x => x.Guid, StringComparer.Ordinal))
                {
                    Sorted.Add(Location);
                }
                __result = Sorted.Cast<Il2CppSystem.Collections.Generic.IList<BunkerLocationReference>>();
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(SandboxConfig), "StartGame")]
        private static class SandboxConfig_StartGame
        {
            private static void Postfix(SandboxConfig __instance)
            {
                if (!ModMain.IsMultiplayer() || __instance.m_BunkerSetup == null) { return; }

                ApplySeededLayout(__instance.m_BunkerSetup);
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(SandboxConfig), "LoadGame")]
        private static class SandboxConfig_LoadGame
        {
            // Saves made before this fix hold a layout that only that player has.
            private static void Postfix(SandboxConfig __instance)
            {
                if (!ModMain.IsMultiplayer() || __instance.m_BunkerSetup == null) { return; }

                if (!ApplySeededLayout(__instance.m_BunkerSetup))
                {
                    var Saved = __instance.m_SaveData != null ? __instance.m_SaveData.m_BunkerSetup : null;
                    if (Saved != null)
                    {
                        __instance.m_BunkerSetup.ClearReplacementData();
                        __instance.m_BunkerSetup.Deserialize(Saved);
                    }
                }
            }
        }
    }
}
