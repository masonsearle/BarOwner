using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Building;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Decor
{
    /// <summary>
    /// How nice the bar room feels (0–20), recalculated by the server every couple of seconds:
    /// + decor standing in the bar room (repeats of the same item count half)
    /// − empty glasses left lying around in the bar room
    /// − the lights being off, and having no toilets
    /// + the rooms you've opened up (lounge, games room, beer garden)
    /// Higher ambience = more patient customers, more of them, and better tips.
    /// </summary>
    public class Atmosphere : NetworkBehaviour
    {
        public static Atmosphere Instance { get; private set; }

        public const float Max = 20f;

        [SerializeField] private Light[] barLights;
        [SerializeField, Tooltip("Empties tolerated before they start dragging the mood down.")] private int messTolerance = 3;

        private readonly NetworkVariable<float> _ambience = new(0f);
        private float _nextCalc;

        public float Ambience => _ambience.Value;

        /// <summary>0..1 version for scaling effects.</summary>
        public float Normalised => Mathf.Clamp01(_ambience.Value / Max);

        public override void OnNetworkSpawn() => Instance = this;

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (!IsServer || Time.time < _nextCalc) return;
            _nextCalc = Time.time + 2f;
            _ambience.Value = Calculate();
        }

        private float Calculate()
        {
            float score = 0f;
            var seen = new HashSet<DecorType>();
            foreach (var item in DecorItem.All)
            {
                if (item == null || !item.IsSpawned || !item.IsInPublicArea || item.GetComponent<Interaction.Grabbable>().IsHeld) continue;
                float value = DecorCatalog.Ambience(item.Type);
                score += seen.Add(item.Type) ? value : value * 0.5f;
            }

            // Wall decor from build mode (the fireplace, frames, the brewery mirror...): only where customers can see it.
            var seenFurniture = new HashSet<Building.FurnitureType>();
            foreach (var piece in Building.Placeable.All)
            {
                if (piece == null || piece.IsDecor) continue;
                float value = Building.FurnitureCatalog.Ambience(piece.Furniture);
                if (value <= 0f) continue;
                Vector3 front = piece.transform.position + piece.transform.forward * 0.6f + Vector3.up * 0.5f;
                if (!PubZones.IsPublic(front)) continue;
                score += seenFurniture.Add(piece.Furniture) ? value : value * 0.5f;
            }

            int mess = 0;
            foreach (var glass in PintGlass.All)
            {
                if (glass == null || !glass.IsSpawned || !glass.IsEmpty || glass.Grabbable.IsHeld) continue;
                Vector3 p = glass.transform.position;
                // Washed glasses on a drainer or one waiting on a drip tray aren't mess (the bar top is customer area).
                if (PubZones.IsPublic(p) && !SinkFixture.OnAnyDrainer(p) && !BeerTap.OnAnyTray(p)) mess++;
            }
            score -= Mathf.Max(0, mess - messTolerance) * 0.75f;
            // Beer on the floor and grim toilets: customers notice.
            score -= Spill.All.Count * 0.5f;
            score -= ToiletCubicle.DirtyCount * 1.5f;

            bool lightsOn = false;
            foreach (var l in barLights)
                if (l != null && l.enabled) { lightsOn = true; break; }
            if (barLights != null && barLights.Length > 0 && !lightsOn) score -= 6f;

            // The building itself: nicer rooms add a bit; no toilets is a big minus.
            foreach (var id in Expansions.All)
                if (ExpansionManager.IsUnlocked(id)) score += Expansions.Ambience(id);
            if (!Building.ToiletCubicle.AnyUsable && Day.Progression.Has(Day.Feature.Toilets)) score -= 3f;

            // Someone kicking off ruins the mood for everyone.
            foreach (var c in Customers.Customer.All)
                if (c != null && c.IsSpawned && c.IsTroublemaker) score -= 2.5f;

            return Mathf.Clamp(score, 0f, Max);
        }
    }
}
