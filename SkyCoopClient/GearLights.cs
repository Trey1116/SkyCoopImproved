using Il2Cpp;
using Il2CppTLD.Gear;
using SkyCoopClient;
using UnityEngine;

namespace SkyCoop
{
    // Light for the copies of lamps, torches, flares, matches and flashlights that other players hold or that lie in the world.
    // Those copies have no GearItem (and lamps lose KeroseneLampItem too), so the game never lights them by itself.
    public static class GearLights
    {
        public const int Unlit = 0;
        public const int Lit = 1;
        public const int Spent = 2;
        public const int LitHigh = 3; // Only flashlights, their high beam.

        // Same meaning as the Style value of dropped torches and flares.
        public static int GetState(GearItem Gear)
        {
            if (Gear == null)
            {
                return Unlit;
            }

            if (Gear.m_KeroseneLampItem)
            {
                return Gear.m_KeroseneLampItem.IsOn() || Gear.m_KeroseneLampItem.IsPaused() ? Lit : Unlit;
            }
            if (Gear.m_TorchItem)
            {
                switch (Gear.m_TorchItem.m_State)
                {
                    case TorchState.Fresh:
                        return Unlit;
                    case TorchState.Burning:
                    case TorchState.Paused: // Opening the inventory pauses it, it's still lit.
                        return Lit;
                    default:
                        return Spent;
                }
            }
            if (Gear.m_FlareItem)
            {
                switch (Gear.m_FlareItem.m_State)
                {
                    case FlareState.Fresh:
                        return Unlit;
                    case FlareState.Burning:
                    case FlareState.Paused: // Opening the inventory pauses it, it's still lit.
                        return Lit;
                    default:
                        return Spent;
                }
            }
            if (Gear.m_MatchesItem)
            {
                return Gear.m_MatchesItem.IsBurning() ? Lit : Unlit;
            }
            if (Gear.m_FlashlightItem)
            {
                FlashlightItem.State State = Gear.m_FlashlightItem.m_State;
                if (State == FlashlightItem.State.Paused) // Hidden for a moment, it goes back to what it was.
                {
                    State = Gear.m_FlashlightItem.m_PreviousState;
                }
                switch (State)
                {
                    case FlashlightItem.State.Low:
                        return Lit;
                    case FlashlightItem.State.High:
                        return LitHigh;
                    default:
                        return Unlit;
                }
            }
            return Unlit;
        }

        public static void GetLampDropState(KeroseneLampItem Lamp, float ServerTime, out int Style, out float FinishAt)
        {
            Style = Unlit;
            FinishAt = 0;

            // Paused means the game hid the light for a moment, the lamp is still on.
            if (!Lamp.IsOn() && !Lamp.IsPaused())
            {
                return;
            }

            Style = Lit;

            float Fuel = FireHook.ConvertLiquidVolume(Lamp.m_CurrentFuelLiters);
            float BurnPerHour = FireHook.ConvertLiquidVolume(Lamp.GetModifiedFuelBurnLitersPerHour());

            if (Fuel <= 0)
            {
                Style = Unlit;
            }
            else if (BurnPerHour > 0)
            {
                FinishAt = ServerTime + (Fuel / BurnPerHour);
            }
        }

        // Call it in the same frame the copy was created: the game components are only gone at the end of the frame.
        public static Comps.RemoteGearLight Attach(GameObject Obj, string GearName, bool Held)
        {
            try
            {
                return CreateLight(Obj, GearName, Held);
            }
            catch (Exception e)
            {
                // A missing light is better than a player or an item that doesn't show up.
                Logger.Log(ConsoleColor.Red, $"Can't add light to {GearName}: {e}");
                return null;
            }
        }

        // The same for a flashlight in a player's hand. It has a beam, so it also has to point somewhere.
        public static void AttachFlashlight(GameObject Obj, string GearName, Comps.NetworkPlayer Player)
        {
            try
            {
                FlashlightItem Item = Obj.GetComponent<FlashlightItem>();
                if (Item)
                {
                    Obj.AddComponent<Comps.RemoteFlashlight>().Setup(Player, Item, AssetManager.GetAssetFromGame<GameObject>(GearName));
                }
            }
            catch (Exception e)
            {
                Logger.Log(ConsoleColor.Red, $"Can't set up {GearName}: {e}");
            }
        }

        private static Comps.RemoteGearLight CreateLight(GameObject Obj, string GearName, bool Held)
        {
            KeroseneLampItem Lamp = Obj.GetComponent<KeroseneLampItem>();
            TorchItem Torch = Obj.GetComponent<TorchItem>();
            FlareItem Flare = Obj.GetComponent<FlareItem>();
            MatchesItem Matches = Obj.GetComponent<MatchesItem>();

            if (!Lamp && !Torch && !Flare && !Matches)
            {
                return null;
            }

            Comps.RemoteGearLight Result = Obj.AddComponent<Comps.RemoteGearLight>();
            Result.m_Dropped = !Held;

            foreach (Light GameLight in Obj.GetComponentsInChildren<Light>(true))
            {
                Result.m_GameLights.Add(GameLight);
            }

            // Values come from the prefab, because the game changes them on the copy as soon as it's created.
            GameObject Prefab = AssetManager.GetAssetFromGame<GameObject>(GearName);
            Light Indoor = null;
            Light Outdoor = null;
            float IndoorIntensity = 0;
            float OutdoorIntensity = 0;
            float DefaultRange = 12;

            if (Lamp)
            {
                KeroseneLampIntensity Source = Prefab.GetComponent<KeroseneLampIntensity>();
                if (Source)
                {
                    Indoor = Source.m_IndoorLight ? Source.m_IndoorLight.GetComponent<Light>() : null;
                    Outdoor = Source.m_OutdoorLight ? Source.m_OutdoorLight.GetComponent<Light>() : null;
                    IndoorIntensity = Source.m_IndoorIntensity;
                    OutdoorIntensity = Source.m_OutdoorIntensity;
                }

                KeroseneLampIntensity Copy = Obj.GetComponent<KeroseneLampIntensity>();
                Result.AddEffect(Lamp.m_FXGameObject, Lit);
                if (Copy)
                {
                    Result.AddEffect(Copy.m_FlameParticles, Lit);
                    Result.AddEffect(Copy.m_LitGlass, Lit);
                    Result.AddEffect(Copy.m_RadialGradient, Lit);
                    if (Copy.m_LitGlass)
                    {
                        Result.AddEffect(Copy.m_Glass, Unlit);
                    }
                }
            }
            else if (Torch)
            {
                TorchIntensity Source = Prefab.GetComponent<TorchIntensity>();
                if (Source)
                {
                    Indoor = GetLight(Source.m_IndoorLight);
                    Outdoor = GetLight(Source.m_OutdoorLight);
                    IndoorIntensity = GetIntensity(Source.m_IndoorIntensityMin, Source.m_IndoorIntensityMax);
                    OutdoorIntensity = GetIntensity(Source.m_OutdoorIntensityMin, Source.m_OutdoorIntensityMax);
                }

                // Torches on the ground keep TorchItem, which already handles how they look.
                if (Held)
                {
                    Result.AddEffect(Torch.m_FXGameObject, Lit);
                    Transform Gradient = Obj.transform.FindChild("RadialGradient");
                    if (Gradient)
                    {
                        Result.AddEffect(Gradient.gameObject, Lit);
                    }
                    Result.AddEffect(Torch.m_TorchMeshGameObject, Unlit);
                    Result.AddEffect(Torch.m_TorchBurntMeshGameObject, Lit, Spent);
                }
            }
            else if (Flare)
            {
                FlareIntensity Source = Prefab.GetComponent<FlareIntensity>();
                if (Source)
                {
                    Indoor = GetLight(Source.m_IndoorLight);
                    Outdoor = GetLight(Source.m_OutdoorLight);
                    IndoorIntensity = GetIntensity(Source.m_IndoorIntensityMin, Source.m_IndoorIntensityMax);
                    OutdoorIntensity = GetIntensity(Source.m_OutdoorIntensityMin, Source.m_OutdoorIntensityMax);
                }

                if (Held)
                {
                    Result.AddEffect(Flare.m_FXGameObject, Lit);
                    Result.AddEffect(Flare.m_FlareCapMeshObject, Unlit);
                }
            }
            else
            {
                DefaultRange = 4;
                if (Matches.m_FXTransform)
                {
                    Result.AddEffect(Matches.m_FXTransform.gameObject, Lit);
                }
            }

            if (Held)
            {
                // Without its GearItem the game logic of a held copy can only get in the way: burning out, wind, audio.
                Disable(Torch);
                Disable(Obj.GetComponent<TorchIntensity>());
                Disable(Flare);
                Disable(Obj.GetComponent<FlareIntensity>());
            }

            if (!Indoor && !Outdoor)
            {
                foreach (Light PrefabLight in Prefab.GetComponentsInChildren<Light>(true))
                {
                    Indoor = PrefabLight;
                    break;
                }
            }

            Result.Setup(Indoor ? Indoor : Outdoor, IndoorIntensity, Outdoor ? Outdoor : Indoor, OutdoorIntensity, DefaultRange, Prefab.transform);
            return Result;
        }

        private static void Disable(Behaviour Component)
        {
            if (Component)
            {
                Component.enabled = false;
            }
        }

        private static Light GetLight(GameObject Obj)
        {
            return Obj ? Obj.GetComponent<Light>() : null;
        }

        private static float GetIntensity(AnimationCurve Min, AnimationCurve Max)
        {
            if (Min == null || Max == null)
            {
                return 0;
            }
            return (Min.Evaluate(1) + Max.Evaluate(1)) / 2;
        }
    }
}
