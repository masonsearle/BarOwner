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
        Wall = 7,
        Doorway = 8,
        HalfWall = 9,
        BarCounter = 10,
        BackBar = 11,
        TapLager = 12,
        TapBitter = 13,
        TapCider = 14,
        Till = 15,
        GlassRack = 16,
        GlassSink = 17,
        ToiletCubicle = 18,
        HandBasin = 19,
        OfficeDesk = 20,
        PoolTable = 21,
        PicnicTable = 22,
        Dartboard = 23,
        Window = 24,
    }

    /// <summary>Where something may go.</summary>
    public enum PlacementKind : byte
    {
        Furniture = 0,  // customer areas only
        Structure = 1,  // walls: indoors, not behind the bar
        BarPiece = 2,   // bar counters / back bars: anywhere indoors
        Fixture = 3,    // taps, till, rack, sink: on top of a bar piece
        Facility = 4,   // toilets, basins, office desk: anywhere indoors except behind the bar
    }

    public static class FurnitureCatalog
    {
        public static readonly FurnitureType[] All =
        {
            FurnitureType.Table, FurnitureType.Chair, FurnitureType.Stool, FurnitureType.HighTable,
            FurnitureType.Sofa, FurnitureType.Bench, FurnitureType.CoffeeTable, FurnitureType.PicnicTable, FurnitureType.PoolTable, FurnitureType.Dartboard,
            FurnitureType.Wall, FurnitureType.Doorway, FurnitureType.Window, FurnitureType.HalfWall,
            FurnitureType.BarCounter, FurnitureType.BackBar, FurnitureType.TapLager, FurnitureType.TapBitter,
            FurnitureType.TapCider, FurnitureType.Till, FurnitureType.GlassRack, FurnitureType.GlassSink,
            FurnitureType.ToiletCubicle, FurnitureType.HandBasin, FurnitureType.OfficeDesk,
        };

        public static PlacementKind Placement(FurnitureType type) => type switch
        {
            FurnitureType.Wall or FurnitureType.Doorway or FurnitureType.Window or FurnitureType.HalfWall => PlacementKind.Structure,
            FurnitureType.BarCounter or FurnitureType.BackBar => PlacementKind.BarPiece,
            FurnitureType.TapLager or FurnitureType.TapBitter or FurnitureType.TapCider or FurnitureType.Till
                or FurnitureType.GlassRack or FurnitureType.GlassSink => PlacementKind.Fixture,
            FurnitureType.ToiletCubicle or FurnitureType.HandBasin or FurnitureType.OfficeDesk => PlacementKind.Facility,
            _ => PlacementKind.Furniture,
        };

        /// <summary>Which build-mode tab it's listed under.</summary>
        public static bool IsBarItem(FurnitureType type) =>
            Placement(type) == PlacementKind.BarPiece || Placement(type) == PlacementKind.Fixture;

        public static Bar.BarFixtureKind FixtureKind(FurnitureType type) => type switch
        {
            FurnitureType.Till => Bar.BarFixtureKind.Till,
            FurnitureType.GlassRack => Bar.BarFixtureKind.GlassRack,
            FurnitureType.GlassSink => Bar.BarFixtureKind.Sink,
            _ => Bar.BarFixtureKind.Tap,
        };

        /// <summary>Doorways and windows are cut into a wall piece (and bricked back up when sold).</summary>
        public static bool CutsIntoWall(FurnitureType type) => type == FurnitureType.Doorway || type == FurnitureType.Window;

        /// <summary>Counts as a wall for closing in a room (half walls don't).</summary>
        public static bool EnclosesRoom(FurnitureType type) => type == FurnitureType.Wall || CutsIntoWall(type);

        /// <summary>Walls and doorways: placed on grid lines anywhere indoors (not just customer areas).</summary>
        public static bool IsStructure(FurnitureType type) => Placement(type) == PlacementKind.Structure;

        public static string Name(FurnitureType type) => type switch
        {
            FurnitureType.Table => "Pub table",
            FurnitureType.Chair => "Chair",
            FurnitureType.Stool => "Bar stool",
            FurnitureType.HighTable => "High table",
            FurnitureType.Sofa => "Sofa",
            FurnitureType.Bench => "Bench",
            FurnitureType.CoffeeTable => "Coffee table",
            FurnitureType.Wall => "Wall (1 m)",
            FurnitureType.Doorway => "Doorway",
            FurnitureType.HalfWall => "Half wall (1 m)",
            FurnitureType.BarCounter => "Bar counter (1 m)",
            FurnitureType.BackBar => "Back bar (1 m)",
            FurnitureType.TapLager => "Lager tap",
            FurnitureType.TapBitter => "Bitter tap",
            FurnitureType.TapCider => "Cider tap",
            FurnitureType.Till => "Till",
            FurnitureType.GlassRack => "Glass rack",
            FurnitureType.GlassSink => "Glass-washing sink",
            FurnitureType.ToiletCubicle => "Toilet cubicle",
            FurnitureType.HandBasin => "Hand basin + mirror",
            FurnitureType.OfficeDesk => "Office desk",
            FurnitureType.PoolTable => "Pool table",
            FurnitureType.PicnicTable => "Picnic table",
            FurnitureType.Dartboard => "Dartboard",
            FurnitureType.Window => "Window",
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
            FurnitureType.Wall => 2500,
            FurnitureType.Doorway => 1000,
            FurnitureType.HalfWall => 1500,
            FurnitureType.BarCounter => 12000,
            FurnitureType.BackBar => 8000,
            FurnitureType.TapLager or FurnitureType.TapBitter or FurnitureType.TapCider => 15000,
            FurnitureType.Till => 6000,
            FurnitureType.GlassRack => 4000,
            FurnitureType.GlassSink => 10000,
            FurnitureType.ToiletCubicle => 25000,
            FurnitureType.HandBasin => 8000,
            FurnitureType.OfficeDesk => 12000,
            FurnitureType.PoolTable => 50000,
            FurnitureType.PicnicTable => 9000,
            FurnitureType.Dartboard => 12000,
            FurnitureType.Window => 6000,
            _ => 0,
        };

        public static string Hint(FurnitureType type) => type switch
        {
            FurnitureType.Chair => "1 seat: face it at a table so they've somewhere for their pint",
            FurnitureType.Stool => "1 seat: great along the bar or a high table",
            FurnitureType.Sofa => "2 seats",
            FurnitureType.Bench => "2 seats",
            FurnitureType.Wall => "drag to build a run; close in an area of your land and it becomes a room (floor, ceiling and light go in)",
            FurnitureType.Doorway => "cut into a wall piece (X on a doorway bricks it back up); still counts as wall for the room",
            FurnitureType.Window => "cut into a wall piece (X bricks it back up); still counts as wall for the room",
            FurnitureType.HalfWall => "a waist-high partition: splits a room but you can see over it",
            FurnitureType.BarCounter => "customers order at the front, staff work behind it; holds a tap or the till",
            FurnitureType.BackBar => "a cabinet behind the bar for the glass rack and sink",
            FurnitureType.TapLager or FurnitureType.TapBitter or FurnitureType.TapCider => "goes on a bar counter; fed from the cellar line",
            FurnitureType.Till => "goes on a bar counter",
            FurnitureType.GlassRack or FurnitureType.GlassSink => "goes on a bar counter or back bar",
            FurnitureType.ToiletCubicle => "customers queue outside the door; back it against a wall",
            FurnitureType.HandBasin => "where customers wash their hands after the loo; back it against a wall",
            FurnitureType.OfficeDesk => "the laptop lives here once you've bought it",
            FurnitureType.PoolTable => "4 spots round it to stand and watch; the lads love one",
            FurnitureType.PicnicTable => "4 seats: made for a beer garden",
            FurnitureType.Dartboard => "back it against a wall and keep 2.4 m clear in front for the oche (one per pub)",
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
        [SerializeField, Tooltip("Customers and staff path round it (off for doorways).")] private bool blocksNav = true;
        [SerializeField, Tooltip("Solid parts people path round when the footprint itself is walk-in (toilet cubicle partitions).")]
        private BoxCollider[] navBlockers;

        public bool IsDecor => isDecor;
        public bool HasSeats => seats != null && seats.Length > 0;
        public bool BlocksNav => blocksNav;
        public BoxCollider[] NavBlockers => navBlockers;
        public bool IsStructure => !isDecor && FurnitureCatalog.IsStructure(furnitureType);
        public PlacementKind Placement => isDecor ? PlacementKind.Furniture : FurnitureCatalog.Placement(furnitureType);
        public FurnitureType Furniture => furnitureType;
        public BoxCollider Footprint { get; private set; }

        public int PricePence => isDecor
            ? Decor.DecorCatalog.PricePence(GetComponent<Decor.DecorItem>() != null ? GetComponent<Decor.DecorItem>().Type : 0)
            : FurnitureCatalog.PricePence(furnitureType);

        public string DisplayName => isDecor
            ? Decor.DecorCatalog.Name(GetComponent<Decor.DecorItem>() != null ? GetComponent<Decor.DecorItem>().Type : 0)
            : FurnitureCatalog.Name(furnitureType);

        public static void RaiseSeatsChanged() => SeatsChanged?.Invoke();

        /// <summary>Is there at least one of these placed?</summary>
        public static bool Any(FurnitureType type)
        {
            foreach (var p in All)
                if (p != null && p.IsSpawned && !p.isDecor && p.furnitureType == type) return true;
            return false;
        }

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
        public static bool CanPlace(BoxCollider footprint, Vector3 position, Quaternion rotation, GameObject ignore, out string reason, bool structure = false) =>
            CanPlace(footprint, position, rotation, ignore, out reason, structure ? PlacementKind.Structure : PlacementKind.Furniture);

        public static bool CanPlace(BoxCollider footprint, Vector3 position, Quaternion rotation, GameObject ignore, out string reason, PlacementKind kind)
        {
            reason = null;
            Vector3 probe = position + Vector3.up;
            bool structure = kind == PlacementKind.Structure || kind == PlacementKind.BarPiece;
            switch (kind)
            {
                case PlacementKind.Structure:
                    if ((!PubZones.IsIndoorOpen(probe) && !PubZones.OnLand(probe)) || PubZones.IsBehindBar(probe))
                    {
                        reason = "Walls go on your land or inside the pub (not behind the bar)";
                        return false;
                    }
                    break;
                case PlacementKind.BarPiece:
                    if (!PubZones.IsIndoorOpen(probe))
                    {
                        reason = "The bar goes inside the pub";
                        return false;
                    }
                    break;
                case PlacementKind.Facility:
                    if (!PubZones.IsIndoorOpen(probe) || PubZones.IsBehindBar(probe))
                    {
                        reason = "Goes inside the pub (not behind the bar)";
                        return false;
                    }
                    break;
                case PlacementKind.Fixture:
                    return true; // checked against its bar piece instead (see CanMount)
                default:
                    if (!PubZones.IsPublic(probe))
                    {
                        reason = "Only in the customer areas of the pub";
                        return false;
                    }
                    break;
            }
            if (footprint == null) return true;

            Vector3 size = Vector3.Scale(footprint.size, footprint.transform.lossyScale);
            if (size.y < 0.1f) return true; // flat things (rugs) go under anything

            // Shrink a touch so things can sit snugly side by side, and lift it off the floor. Walls get their
            // ends trimmed more so they can butt up against the building's own walls.
            float endTrim = structure ? 0.14f : 0.02f;
            Vector3 half = new(Mathf.Max(0.01f, size.x * 0.5f - endTrim), Mathf.Max(0.01f, size.y * 0.5f - 0.06f), Mathf.Max(0.01f, size.z * 0.5f - 0.02f));
            Vector3 center = position + rotation * Vector3.Scale(footprint.center, footprint.transform.lossyScale) + Vector3.up * 0.04f;
            int mask = ~((1 << Player.GameLayers.PlayerIndex) | (1 << Player.GameLayers.NpcIndex) | (1 << 2)); // not people, not Ignore Raycast
            // Triggers count only when they're a walk-in footprint (toilet cubicles), so nothing gets built inside one.
            int count = Physics.OverlapBoxNonAlloc(center, half, Hits, rotation, mask, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                if (ignore != null && hit.transform.IsChildOf(ignore.transform)) continue;
                var other = hit.GetComponentInParent<Placeable>();
                if (hit.isTrigger && (other == null || other.Footprint != hit)) continue;
                // Flat things (rugs) don't block.
                if (other != null && other.Footprint != null && other.Footprint.size.y * other.transform.lossyScale.y < 0.1f) continue;
                // Walls can meet and cross other walls (corners, T-junctions), just not sit exactly on one.
                if (kind == PlacementKind.Structure && other != null && other.IsStructure)
                {
                    bool sameSpot = (other.transform.position - position).sqrMagnitude < 0.01f
                                    && Mathf.Abs(Mathf.DeltaAngle(other.transform.eulerAngles.y % 180f, rotation.eulerAngles.y % 180f)) < 1f;
                    if (!sameSpot) continue;
                    reason = "There's already a wall there";
                    return false;
                }
                reason = other != null ? $"In the way of the {other.DisplayName.ToLowerInvariant()}" : "Something's in the way";
                return false;
            }
            return true;
        }

        public static Vector3 Snap(Vector3 position) =>
            new(Mathf.Round(position.x / Grid) * Grid, position.y, Mathf.Round(position.z / Grid) * Grid);

        /// <summary>
        /// Can a fixture of this kind go on the bar piece nearest this point? Returns the piece to snap to.
        /// (<paramref name="moving"/> = the fixture being moved, which doesn't count as occupying its own spot.)
        /// </summary>
        public static Bar.BarPiece CanMount(Bar.BarFixtureKind kind, Vector3 point, GameObject moving, out string reason)
        {
            reason = null;
            var host = Bar.BarPiece.At(point, 0.8f);
            if (host == null) { reason = "Put it on a bar counter or back bar"; return null; }
            if (!Bar.BarFixture.Fits(kind, host)) { reason = "Taps and the till go on a bar counter (not the back bar)"; return null; }
            var existing = host.Fixture;
            if (existing != null && (moving == null || existing.gameObject != moving)) { reason = "There's already something on that bit of bar"; return null; }
            return host;
        }

        /// <summary>A wall piece players have built near this point (doorways and windows are cut into these).</summary>
        public static Placeable FindWallAt(Vector3 point, float range)
        {
            Placeable best = null;
            float bestDistance = range;
            foreach (var p in Placeable.All)
            {
                if (p == null || !p.IsSpawned || p.IsDecor || p.Furniture != FurnitureType.Wall) continue;
                Vector3 d = p.transform.position - point;
                d.y = 0f;
                if (d.magnitude < bestDistance) { best = p; bestDistance = d.magnitude; }
            }
            return best;
        }

        /// <summary>Walls sit on half-metre grid lines.</summary>
        public static Vector3 SnapStructure(Vector3 position) =>
            new(Mathf.Round(position.x * 2f) / 2f, position.y, Mathf.Round(position.z * 2f) / 2f);
    }
}
