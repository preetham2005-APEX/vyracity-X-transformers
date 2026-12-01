using System;
using UnityEngine;
using VeyraCity.Assists;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Gameplay
{
    /// <summary>Everything the game needs at runtime, created by the world builder.</summary>
    [CreateAssetMenu(menuName = "Veyra/Game Database")]
    public sealed class GameDatabase : ScriptableObject
    {
        public CarEntry[] Cars = Array.Empty<CarEntry>();
        public AssistPreset Casual, Advanced, AIPreset;
        public SurfaceDefinition DryAsphalt, WetAsphalt, Concrete, Gravel, Grass, Dirt;
        [Tooltip("Realism §1.1: kerbs, old-town cobbles, bridge/port steel, beach sand, rock, plaza paving")]
        public SurfaceDefinition Kerb, Cobblestone, Metal, Sand, Rock, Paving;

        /// <summary>
        /// Default terrain splat-layer → surface rules for <see cref="VehicleSurface.TerrainLayers"/> (the world's terrain
        /// builder assigns them): matched by CityBuilder's layer names (L_Grass, L_ForestFloor, L_Rock, L_Sand, L_Paving,
        /// L_Dirt, L_Farmland, L_Lawn).
        /// </summary>
        public VehicleSurface.LayerRule[] DefaultTerrainLayerRules() => new[]
        {
            new VehicleSurface.LayerRule { NameContains = "Sand", Surface = Sand },
            new VehicleSurface.LayerRule { NameContains = "Rock", Surface = Rock },
            new VehicleSurface.LayerRule { NameContains = "Paving", Surface = Paving },
            new VehicleSurface.LayerRule { NameContains = "Dirt", Surface = Dirt },
            new VehicleSurface.LayerRule { NameContains = "ForestFloor", Surface = Dirt },
            new VehicleSurface.LayerRule { NameContains = "Farmland", Surface = Dirt },
            new VehicleSurface.LayerRule { NameContains = "Lawn", Surface = Grass },
            new VehicleSurface.LayerRule { NameContains = "Grass", Surface = Grass },
        };
        public Material PlaceholderBody, PlaceholderWheel;
        // Runtime material templates moved to the VeyraMaterialLibrary in card F1 (Assets/_Veyra/World/Generated/Materials).
        public GameObject[] TrafficModels = Array.Empty<GameObject>();
        [Tooltip("Driving style layer applied to every car the game spawns (Arcade by default; null = pure simulation)")]
        public HandlingFeel Feel;
        [Tooltip("BUG-087: nitro mode table and timings (null = NITRO_BALANCE_SPEC defaults)")]
        public VeyraCity.Nitro.NitroTuning Nitro;
        [Tooltip("CB 2.3: the player car's assault form and laser weapon (null = CombatFormProfile code defaults)")]
        public CombatFormProfile CombatForm;
        [Tooltip("P3: interpolation, continuous collision and contact solver values of every vehicle body (null = code defaults)")]
        public VehicleBodySettings BodySettings;
        [Tooltip("CB11: vehicle health, damage and destruction (null = VehicleDurabilityProfile code defaults)")]
        public VehicleDurabilityProfile Durability;
        [Tooltip("T1b: traffic and parked cars per Settings level (null = the pre-T1b code values)")]
        public VeyraCity.World.StreetLifeProfile StreetLife;
        [Tooltip("T6: the free-roam hostile fight: waves, spawning, rewards, the hostiles' weapon and driver (null = code defaults)")]
        public CombatEncounterProfile CombatEncounter;

        public CarEntry Car(string id)
        {
            foreach (var c in Cars) if (c.Id == id) return c;
            return Cars.Length > 0 ? Cars[0] : null;
        }
    }
}
