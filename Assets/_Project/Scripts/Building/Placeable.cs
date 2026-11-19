using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>Furniture you can buy and place in build mode.</summary>
    public enum FurnitureType : byte
    {
        Table = 0,
        Chair = 1,
        Stool = 2,
        HighTable = 3,
        Sofa = 4,
        Bench = 5,
        CoffeeTable = 6,
    }

    public static class FurnitureCatalog
    {
        public static readonly FurnitureType[] All =
        {
            FurnitureType.Table, FurnitureType.Chair, FurnitureType.Stool, FurnitureType.HighTable,
            FurnitureType.Sofa, FurnitureType.Bench, FurnitureType.CoffeeTable,
        };

        public static string Name(FurnitureType type) => type switch
        {
            FurnitureType.Table => "Pub table",
            FurnitureType.Chair => "Chair",
            FurnitureType.Stool => "Bar stool",
            FurnitureType.HighTable => "High table",
            FurnitureType.Sofa => "Sofa",
            FurnitureType.Bench => "Bench",
            FurnitureType.CoffeeTable => "Coffee table",
            _ => "Furniture",
        };

        public static int PricePence(FurnitureType type) => type switch
        {
            FurnitureType.Table => 4000,
            FurnitureType.Chair => 1500,
            FurnitureType.Stool => 1200,
            FurnitureType.HighTable => 4500,
            FurnitureType.Sofa => 9000,
            FurnitureType.Bench => 3500,
            FurnitureType.CoffeeTable => 3000,
            _ => 0,
        };

        public static string Hint(FurnitureType type) => type switch
        {
            FurnitureType.Chair => "1 seat: face it at a table so they've somewhere for their pint",
            FurnitureType.Stool => "1 seat: great along the bar or a high table",
            FurnitureType.Sofa => "2 seats",
            FurnitureType.Bench => "2 seats",
            _ => "a surface for drinks",
        };
    }

    /// <summary>
    /// Anything that can be placed, moved and sold in build mode: furniture (with seats customers
    /// use) and decor. The server moves it; its BoxCollider is its footprint for overlap checks.
    /// </summary>
    public class Placeable : NetworkBehaviour
    {
        public static readonly List<Placeable> All = new();

        /// <summary>Raised whenever seats appear, move or disappear (the customer director re-reads them).</summary>
        public static event Action SeatsChanged;

        [SerializeField] private bool isDecor;
        [SerializeField] private FurnitureType furnitureType;
        [SerializeField, Tooltip("Where customers sit; forward = the way they face.")] private Transform[] seats;

        public bool IsDecor => isDecor;
        public bool HasSeats => seats != null && seats.Length > 0;
        public FurnitureType Furniture => furnitureType;
        public BoxCollider Footprint { get; private set; }

        public int PricePence => isDecor
            ? Decor.DecorCatalog.PricePence(GetComponent<Decor.DecorItem>() != null ? GetComponent<Decor.DecorItem>().Type : 0)
            : FurnitureCatalog.PricePence(furnitureType);

        public string DisplayName => isDecor
            ? Decor.DecorCatalog.Name(GetComponent<Decor.DecorItem>() != null ? GetComponent<Decor.DecorItem>().Type : 0)
            : FurnitureCatalog.Name(furnitureType);

        public static IEnumerable<Transform> AllSeats()
        {
            foreach (var p in All)
                if (p != null && p.IsSpawned && p.seats != null)
                    foreach (var s in p.seats)
                        if (s != null) yield return s;
        }

        private void Awake() => Footprint = GetComponent<BoxCollider>();

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            SeatsChanged?.Invoke();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            SeatsChanged?.Invoke();
        }

        /// <summary>SERVER: put it here (decor gets its physics settled; ownership comes back to the server).</summary>
        public void ServerMoveTo(Vector3 position, Quaternion rotation)
        {
            if (!IsServer) return;
            if (NetworkObject.OwnerClientId != NetworkManager.ServerClientId) NetworkObject.RemoveOwnership();
            var body = GetComponent<Rigidbody>();
            if (body != null)
            {
                body.position = position;
                body.rotation = rotation;
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
            }
            transform.SetPositionAndRotation(position, rotation);
            Physics.SyncTransforms();
            SeatsChanged?.Invoke();
        }
    }

    /// <summary>The rules for where things can go in build mode (shared by the ghost preview and the server).</summary>
    public static class BuildRules
    {
        private static readonly Collider[] Hits = new Collider[32];

        /// <summary>Grid cell size (m). Hold Alt in build mode for free placement.</summary>
        public const float Grid = 0.25f;

        /// <summary>
        /// Can something with this footprint (BoxCollider in its local space) stand here?
        /// Must be on the customer side of an open area, and not overlap walls, the bar or other furniture.
        /// </summary>
        public static bool CanPlace(BoxCollider footprint, Vector3 position, Quaternion rotation, GameObject ignore, out string reason)
        {
            reason = null;
            if (!PubZones.IsPublic(position + Vector3.up))
            {
                reason = "Only in the customer areas of the pub";
                return false;
            }
            if (footprint == null) return true;

            Vector3 size = Vector3.Scale(footprint.size, footprint.transform.lossyScale);
            if (size.y < 0.1f) return true; // flat things (rugs) go under anything

            // Shrink a touch so things can sit snugly side by side, and lift it off the floor.
            Vector3 half = new(Mathf.Max(0.01f, size.x * 0.5f - 0.02f), Mathf.Max(0.01f, size.y * 0.5f - 0.06f), Mathf.Max(0.01f, size.z * 0.5f - 0.02f));
            Vector3 center = position + rotation * Vector3.Scale(footprint.center, footprint.transform.lossyScale) + Vector3.up * 0.04f;
            int mask = ~((1 << Player.GameLayers.PlayerIndex) | (1 << Player.GameLayers.NpcIndex) | (1 << 2)); // not people, not Ignore Raycast
            int count = Physics.OverlapBoxNonAlloc(center, half, Hits, rotation, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                if (ignore != null && hit.transform.IsChildOf(ignore.transform)) continue;
                // Flat things (rugs) don't block.
                var other = hit.GetComponentInParent<Placeable>();
                if (other != null && other.Footprint != null && other.Footprint.size.y * other.transform.lossyScale.y < 0.1f) continue;
                reason = other != null ? $"In the way of the {other.DisplayName.ToLowerInvariant()}" : "Something's in the way";
                return false;
            }
            return true;
        }

        public static Vector3 Snap(Vector3 position) =>
            new(Mathf.Round(position.x / Grid) * Grid, position.y, Mathf.Round(position.z / Grid) * Grid);
    }
}
