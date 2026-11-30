using System;
using System.Collections;
using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Economy;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Building
{
    /// <summary>
    /// SERVER side of build mode: buying, moving and selling furniture and decor while the pub is closed.
    /// Every request is re-checked here (pub closed, room to put it, enough money). Owns the pub's
    /// furniture layout: spawns the default layout for a new pub, and saves/loads it.
    /// </summary>
    public class BuildManager : NetworkBehaviour
    {
        public static BuildManager Instance { get; private set; }

        [SerializeField, Tooltip("Furniture prefabs, indexed by FurnitureType.")] private NetworkObject[] furniturePrefabs;
        [SerializeField, Tooltip("What a brand-new pub starts with: the bar room's east wall (so you can cut doorways through) and the office desk.")]
        private FurnitureSave[] defaultLayout;
        [SerializeField, Tooltip("The old ready-made bar: saves from before the bar was placeable get it from here.")]
        private FurnitureSave[] classicLayout;
        [SerializeField, Tooltip("A new pub's starter bar: 3 counters, a back bar, lager tap, till, rack, sink, a table and stools.")]
        private FurnitureSave[] starterLayout;
        private bool _defaultsDone, _starterPending;
        [SerializeField, Tooltip("Share of the price you get back when selling.")] private float sellBack = 0.5f;

        [Serializable]
        public struct FurnitureSave
        {
            public int type;
            public Vector3 position;
            public float yaw;
            public int finish; // wall finish (walls only; 0 = the pub wallpaper)
        }


        /// <summary>Bumped when pieces that used to be fixed become placeable (old saves get the defaults added).</summary>
        public const int LayoutVersion = 5;

        private bool _layoutLoaded;
        private float _rebuildNavAt = -1f;

        public override void OnNetworkSpawn()
        {
            Instance = this;
            if (IsServer) StartCoroutine(DefaultLayoutUnlessLoaded());
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        private IEnumerator DefaultLayoutUnlessLoaded()
        {
            // Give the save system a couple of frames to hand us a saved layout first.
            yield return null;
            yield return null;
            yield return null;
            if (_layoutLoaded) yield break;
            _layoutLoaded = true;
            foreach (var f in defaultLayout ?? Array.Empty<FurnitureSave>()) SpawnFurniture((FurnitureType)f.type, f.position, Quaternion.Euler(0f, f.yaw, 0f));
            _defaultsDone = true;
            if (_starterPending) SpawnStarter();
            QueueNavRebuild();
        }

        /// <summary>SERVER (a brand-new pub, unless "empty pub" was picked): put the starter bar in, free.</summary>
        public void ServerPlaceStarterBar()
        {
            if (!IsServer) return;
            _starterPending = true;
            if (_defaultsDone) { SpawnStarter(); QueueNavRebuild(); }
        }

        private void SpawnStarter()
        {
            _starterPending = false;
            foreach (var f in starterLayout ?? Array.Empty<FurnitureSave>())
                SpawnFurniture((FurnitureType)f.type, f.position, Quaternion.Euler(0f, f.yaw, 0f));
        }

        private void Update()
        {
            if (!IsServer || _rebuildNavAt < 0f || Time.time < _rebuildNavAt) return;
            _rebuildNavAt = -1f;
            FindAnyObjectByType<Customers.CustomerDirector>()?.ServerRebuildNavMesh();
        }

        private void QueueNavRebuild() => _rebuildNavAt = Time.time + 0.4f;

        /// <summary>SERVER: the walkable area changed by itself (the first-floor deck grew or got a stairwell).</summary>
        public void ServerQueueNavRebuild() { if (IsServer) QueueNavRebuild(); }

        public static bool BuildingAllowed => DayClock.Instance == null || DayClock.Instance.Phase == PubPhase.Closed;

        // ---------------------------------------------------------------- requests (any player)

        [Rpc(SendTo.Server)]
        public void RequestBuyFurnitureRpc(FurnitureType type, Vector3 position, float yaw)
        {
            if (!BuildingAllowed || (int)type >= furniturePrefabs.Length || furniturePrefabs[(int)type] == null) return;
            if (!Progression.Has(type))
            {
                DayClock.Instance?.ServerAnnounce($"{FurnitureCatalog.Name(type)}: {Progression.LockedText(Progression.For(type)).ToLowerInvariant()}", 2.5f);
                return;
            }
            if (FurnitureCatalog.CutsIntoWall(type)) { ServerCutInto(position, type); return; }
            if (type == FurnitureType.Dartboard && Placeable.Any(FurnitureType.Dartboard))
            {
                DayClock.Instance?.ServerAnnounce(Loc.T("One dartboard's plenty (move the one you've got)"), 2f);
                return;
            }
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            var placement = FurnitureCatalog.Placement(type);
            if (placement == PlacementKind.Fixture)
            {
                // Fixtures sit on top of a bar piece, facing the same way.
                var host = BuildRules.CanMount(FurnitureCatalog.FixtureKind(type), position, null, out string why);
                if (host == null)
                {
                    DayClock.Instance?.ServerAnnounce(Loc.F("Can't put that there: {0}", why), 2f);
                    return;
                }
                position = host.SlotPosition;
                rotation = FixtureRotation(type, host, yaw);
            }
            else if (!BuildRules.CanPlace(furniturePrefabs[(int)type].GetComponent<BoxCollider>(), position, rotation, null, out string reason, placement))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't put that there: {0}", reason), 2f);
                return;
            }
            int price = CurrentPrice(type);
            if (price > 0 && (BarTill.Instance == null || !BarTill.Instance.ServerTrySpend(price, position)))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't afford a {0} ({1})", FurnitureCatalog.Name(type).ToLowerInvariant(), Money.Format(price)), 2.5f);
                return;
            }
            if (price > 0) PubLedger.Instance?.ServerRecordDecorPurchase(price);
            SpawnFurniture(type, position, rotation);
            QueueNavRebuild();
        }

        [Rpc(SendTo.Server)]
        public void RequestBuyDecorRpc(DecorType type, Vector3 position, float yaw)
        {
            var shop = DecorShop.Instance;
            if (!BuildingAllowed || shop == null) return;
            var prefab = shop.PrefabFor(type);
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            if (prefab == null) return;
            if (!Progression.Has(type))
            {
                DayClock.Instance?.ServerAnnounce($"{DecorCatalog.Name(type)}: {Progression.LockedText(Progression.For(type)).ToLowerInvariant()}", 2.5f);
                return;
            }
            if (!BuildRules.CanPlace(prefab.GetComponent<BoxCollider>(), position, rotation, null, out string reason))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't put that there: {0}", reason), 2f);
                return;
            }
            int price = DecorCatalog.PricePence(type);
            if (BarTill.Instance == null || !BarTill.Instance.ServerTrySpend(price, position))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't afford the {0} ({1})", DecorCatalog.Name(type).ToLowerInvariant(), Money.Format(price)), 2.5f);
                return;
            }
            PubLedger.Instance?.ServerRecordDecorPurchase(price);
            shop.ServerSpawn(type, position, rotation);
            QueueNavRebuild();
        }

        /// <summary>Fixtures face the way the bar does; the till can be turned in 90° steps (yaw is what was asked for).</summary>
        private static Quaternion FixtureRotation(FurnitureType type, Bar.BarPiece host, float yaw)
        {
            if (type != FurnitureType.Till) return host.transform.rotation;
            float turn = Mathf.Round(Mathf.DeltaAngle(host.transform.eulerAngles.y, yaw) / 90f) * 90f;
            return host.transform.rotation * Quaternion.Euler(0f, turn, 0f);
        }

        /// <summary>Any client: lay a roof over a dragged rectangle (Roof view). It sits on the highest room under it.</summary>
        [Rpc(SendTo.Server)]
        public void RequestAddRoofRpc(Vector3 cornerA, Vector3 cornerB, RoofStyle style)
        {
            if (!BuildingAllowed || RoomBuilder.Instance == null || RoomPainter.Instance == null) return;
            int x0 = RoomPainter.CellX(Mathf.Min(cornerA.x, cornerB.x)), x1 = RoomPainter.CellX(Mathf.Max(cornerA.x, cornerB.x));
            int z0 = RoomPainter.CellZ(Mathf.Min(cornerA.z, cornerB.z)), z1 = RoomPainter.CellZ(Mathf.Max(cornerA.z, cornerB.z));
            if (x1 - x0 > 60 || z1 - z0 > 60) return;
            int level = RoomBuilder.Instance.RoofLevelFor(x0, z0, x1, z1);
            if (!RoofAllowed(x0, z0, x1, z1, level, style)) return;
            RoomPainter.Instance.ServerAddRoof(new RoofPiece { X0 = (short)x0, Z0 = (short)z0, X1 = (short)x1, Z1 = (short)z1, Style = style, Level = (byte)level });
            QueueNavRebuild();
        }

        /// <summary>Any client: change the shape of the roof at this point (or take it off).</summary>
        [Rpc(SendTo.Server)]
        public void RequestRoofEditRpc(Vector3 point, RoofStyle style, bool remove)
        {
            if (!BuildingAllowed || RoomPainter.Instance == null) return;
            int index = RoomPainter.RoofIndexAt(RoomPainter.CellX(point.x), RoomPainter.CellZ(point.z));
            if (index < 0) return;
            var p = RoomPainter.RoofAt(index);
            if (remove) RoomPainter.Instance.ServerRemoveRoof(index);
            else
            {
                if (!RoofAllowed(p.X0, p.Z0, p.X1, p.Z1, p.Level, style)) return;
                RoomPainter.Instance.ServerRestyleRoof(index, style);
            }
            QueueNavRebuild();
        }

        private bool RoofAllowed(int x0, int z0, int x1, int z1, int level, RoofStyle style)
        {
            bool Over(Vector3 w) { int x = RoomPainter.CellX(w.x), z = RoomPainter.CellZ(w.z); return x >= x0 && x <= x1 && z >= z0 && z <= z1; }
            if (level == 0 && !UpperFloor.Open)
                for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                        if (PubZones.InFixedBuilding(new Vector3((x + 0.5f) * RoomPainter.Cell, 1f, (z + 0.5f) * RoomPainter.Cell)))
                        {
                            DayClock.Instance?.ServerAnnounce(Loc.T("The pub's own roof can change once you've bought the First floor upgrade"), 2.5f);
                            return false;
                        }
            // A pitched roof can't go where stairs come out onto the ground floor's roof deck.
            if (level == 0 && style != RoofStyle.Flat)
                foreach (var s in Staircase.All)
                    if (s != null && Over(s.transform.TransformPoint(s.ExitLocal)))
                    {
                        DayClock.Instance?.ServerAnnounce(Loc.T("Stairs come out there: only a flat roof"), 2.5f);
                        return false;
                    }
            return true;
        }

        /// <summary>Any client: swap a staircase for another shape (straight / turn left / turn right) where it stands.</summary>
        [Rpc(SendTo.Server)]
        public void RequestReshapeStairsRpc(NetworkObjectReference target, FurnitureType shape, Vector3 position, float yaw)
        {
            if (!BuildingAllowed || !target.TryGet(out NetworkObject obj) || !obj.TryGetComponent(out Placeable old)) return;
            if (old.GetComponent<Staircase>() == null) return;
            if (shape != FurnitureType.Staircase && shape != FurnitureType.StaircaseLeft && shape != FurnitureType.StaircaseRight) return;
            var prefab = FurniturePrefab(shape);
            if (prefab == null) return;
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
            if (!BuildRules.CanPlace(prefab.GetComponent<BoxCollider>(), position, rotation, obj.gameObject, out string why, PlacementKind.Facility))
            {
                DayClock.Instance?.ServerAnnounce(why ?? Loc.T("That shape doesn't fit there"), 2f);
                return;
            }
            obj.Despawn();
            SpawnFurniture(shape, position, rotation);
            QueueNavRebuild();
        }

        [Rpc(SendTo.Server)]
        public void RequestMoveRpc(NetworkObjectReference target, Vector3 position, float yaw)
        {
            if (!BuildingAllowed || !target.TryGet(out NetworkObject obj)) return;
            var placeable = obj.GetComponent<Placeable>();
            if (placeable == null) return;
            if (!placeable.IsDecor && FurnitureCatalog.CutsIntoWall(placeable.Furniture)) return; // doorways and windows stay in their wall
            var grab = obj.GetComponent<Interaction.Grabbable>();
            if (grab != null && grab.IsHeld) return;
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            if (placeable.Placement == PlacementKind.Fixture)
            {
                var host = BuildRules.CanMount(FurnitureCatalog.FixtureKind(placeable.Furniture), position, obj.gameObject, out string why);
                if (host == null)
                {
                    DayClock.Instance?.ServerAnnounce(Loc.F("Can't put that there: {0}", why), 2f);
                    return;
                }
                placeable.ServerMoveTo(host.SlotPosition, FixtureRotation(placeable.Furniture, host, yaw));
                return;
            }
            if (!BuildRules.CanPlace(placeable.Footprint, position, rotation, obj.gameObject, out string reason, placeable.Placement))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't put that there: {0}", reason), 2f);
                return;
            }
            // A bar piece takes whatever's sitting on it along with it.
            var piece = obj.GetComponent<Bar.BarPiece>();
            var riding = piece != null ? piece.Fixture : null;
            placeable.ServerMoveTo(position, rotation);
            if (riding != null) riding.GetComponent<Placeable>()?.ServerMoveTo(piece.SlotPosition, rotation);
            QueueNavRebuild();
        }

        [Rpc(SendTo.Server)]
        public void RequestSellRpc(NetworkObjectReference target)
        {
            if (!BuildingAllowed || !target.TryGet(out NetworkObject obj)) return;
            var placeable = obj.GetComponent<Placeable>();
            if (placeable == null) return;
            var grab = obj.GetComponent<Interaction.Grabbable>();
            if (grab != null && grab.IsHeld) return;
            int refund = Mathf.RoundToInt(placeable.PricePence * sellBack / 10f) * 10;
            // Selling a bit of bar sells whatever's on it too.
            var piece = obj.GetComponent<Bar.BarPiece>();
            var riding = piece != null ? piece.Fixture : null;
            if (riding != null && riding.TryGetComponent(out Placeable ridingPlaceable) && ridingPlaceable.IsSpawned)
            {
                refund += Mathf.RoundToInt(ridingPlaceable.PricePence * sellBack / 10f) * 10;
                ridingPlaceable.NetworkObject.Despawn();
            }
            string name = placeable.DisplayName;
            Vector3 where = obj.transform.position + Vector3.up;
            bool doorway = !placeable.IsDecor && FurnitureCatalog.CutsIntoWall(placeable.Furniture);
            var finish = placeable.Finish;
            Vector3 position = obj.transform.position;
            Quaternion rotation = obj.transform.rotation;
            obj.Despawn();
            if (doorway)
            {
                // Bricking a doorway or window up puts the wall piece back.
                SpawnFurniture(FurnitureType.Wall, position, rotation)?.ServerSetFinish(finish);
                if (refund > 0) BarTill.Instance?.ServerDeposit(refund, where);
                DayClock.Instance?.ServerAnnounce(Loc.F("{0} bricked up", name), 1.5f);
                QueueNavRebuild();
                return;
            }
            if (refund > 0) BarTill.Instance?.ServerDeposit(refund, where);
            DayClock.Instance?.ServerAnnounce(Loc.F("Sold the {0} for {1}", name.ToLowerInvariant(), Money.Format(refund)), 2f);
            QueueNavRebuild();
        }

        /// <summary>Lay a floor finish over a rectangle (None = take it up, free). Paid per half-metre cell.</summary>
        [Rpc(SendTo.Server)]
        public void RequestFloorRpc(Vector3 cornerA, Vector3 cornerB, FloorFinish finish)
        {
            if (!BuildingAllowed || RoomPainter.Instance == null) return;
            if (!Progression.Has(Feature.Decor) || (FloorFinishes.IsOutdoor(finish) && !Progression.Has(Feature.Building))) return;
            int cost = RoomPainter.Instance.ServerSurfaceCost(cornerA, cornerB, finish, out int cells);
            if (cells == 0)
            {
                DayClock.Instance?.ServerAnnounce(FloorFinishes.IsOutdoor(finish)
                    ? Loc.T("Outdoor surfaces go on your open land (outside any room)") : Loc.T("Floor finishes go inside the pub"), 2f);
                return;
            }
            Vector3 where = (cornerA + cornerB) * 0.5f;
            if (cost > 0)
            {
                if (BarTill.Instance == null || !BarTill.Instance.ServerTrySpend(cost, where))
                {
                    DayClock.Instance?.ServerAnnounce(Loc.F("Can't afford that much {0} ({1})", FloorFinishes.Name(finish).ToLowerInvariant(), Money.Format(cost)), 2.5f);
                    return;
                }
                PubLedger.Instance?.ServerRecordBuildingWork(cost);
            }
            RoomPainter.Instance.ServerSurface(cornerA, cornerB, finish);
            Placeable.RaiseSeatsChanged(); // outdoor areas make seats usable
        }

        /// <summary>Paint a rectangle of floor as customer area / staff only (or clear it). Free.</summary>
        [Rpc(SendTo.Server)]
        public void RequestPaintRpc(Vector3 cornerA, Vector3 cornerB, RoomType type)
        {
            if (!BuildingAllowed || RoomPainter.Instance == null || !Progression.Has(Feature.Building)) return;
            RoomPainter.Instance.ServerPaint(cornerA, cornerB, type);
            Placeable.RaiseSeatsChanged();
        }

        /// <summary>SERVER: replace the wall piece at this spot with a doorway or window.</summary>
        private void ServerCutInto(Vector3 position, FurnitureType type)
        {
            var wall = BuildRules.FindWallAt(position, 0.3f);
            if (wall == null)
            {
                DayClock.Instance?.ServerAnnounce(Loc.T("Doorways and windows go into a wall piece"), 2f);
                return;
            }
            int price = FurnitureCatalog.PricePence(type);
            if (BarTill.Instance == null || !BarTill.Instance.ServerTrySpend(price, position))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't afford a {0} ({1})", FurnitureCatalog.Name(type).ToLowerInvariant(), Money.Format(price)), 2.5f);
                return;
            }
            PubLedger.Instance?.ServerRecordBuildingWork(price);
            Vector3 at = wall.transform.position;
            Quaternion rotation = wall.transform.rotation;
            var finish = wall.Finish;
            wall.NetworkObject.Despawn();
            SpawnFurniture(type, at, rotation)?.ServerSetFinish(finish); // keeps the wall's paper/paint
            QueueNavRebuild();
        }

        // ---------------------------------------------------------------- spawning / saving

        private Placeable SpawnFurniture(FurnitureType type, Vector3 position, Quaternion rotation)
        {
            var prefab = (int)type < furniturePrefabs.Length ? furniturePrefabs[(int)type] : null;
            if (prefab == null) return null;
            var obj = Instantiate(prefab, position, rotation);
            obj.Spawn();
            return obj.GetComponent<Placeable>();
        }

        /// <summary>Paper or paint a wall piece (doorways and windows too). Paid per piece.</summary>
        [Rpc(SendTo.Server)]
        public void RequestWallFinishRpc(NetworkObjectReference target, WallFinish finish)
        {
            if (!BuildingAllowed || !Progression.Has(Feature.Decor) || !target.TryGet(out NetworkObject obj)) return;
            var placeable = obj.GetComponent<Placeable>();
            if (placeable == null || placeable.IsDecor || !placeable.TakesFinish || placeable.Finish == finish) return;
            if (BarTill.Instance == null || !BarTill.Instance.ServerTrySpend(WallFinishes.PricePerPiece, obj.transform.position + Vector3.up * 1.5f))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't afford {0} ({1} a metre)", WallFinishes.Name(finish).ToLowerInvariant(), Money.Format(WallFinishes.PricePerPiece)), 2f);
                return;
            }
            PubLedger.Instance?.ServerRecordBuildingWork(WallFinishes.PricePerPiece);
            placeable.ServerSetFinish(finish);
        }

        public NetworkObject FurniturePrefab(FurnitureType type) =>
            (int)type < furniturePrefabs.Length ? furniturePrefabs[(int)type] : null;

        public FurnitureSave[] ServerExport()
        {
            var list = new List<FurnitureSave>();
            foreach (var p in Placeable.All)
                if (p != null && p.IsSpawned && !p.IsDecor)
                    list.Add(new FurnitureSave { type = (int)p.Furniture, position = p.transform.position, yaw = p.transform.eulerAngles.y, finish = (int)p.Finish });
            return list.ToArray();
        }

        /// <summary>What it costs right now: your first of each noticeboard is free.</summary>
        public static int CurrentPrice(FurnitureType type) =>
            FurnitureCatalog.IsBoard(type) && !Placeable.Any(type) ? 0 : FurnitureCatalog.PricePence(type);

        /// <summary>The starting bar room (older saves keep only what's in here: see ServerImport).</summary>
        private static bool InBarRoom(Vector3 p) => p.x > -9.05f && p.x < -0.9f && p.z > -6.05f && p.z < 3.05f;

        /// <summary>SERVER (loading a save): replace the default layout with the saved one.</summary>
        public void ServerImport(FurnitureSave[] saved, int layoutVersion)
        {
            if (!IsServer) return;
            _layoutLoaded = true;
            foreach (var p in Placeable.All.ToArray())
                if (p != null && p.IsSpawned && !p.IsDecor) p.NetworkObject.Despawn();

            // Saves from before the building was cut down to the bar room, office and cellar: keep what's in
            // the bar room, give back the money for everything else (it was in rooms that are now open land),
            // and put in the bar room's new east wall and the desk in the moved office.
            bool remodel = layoutVersion < 4;
            int refund = 0;
            var present = new HashSet<FurnitureType>();
            foreach (var f in saved ?? Array.Empty<FurnitureSave>())
            {
                var type = (FurnitureType)f.type;
                if (remodel && (type == FurnitureType.OfficeDesk || !InBarRoom(f.position)))
                {
                    if (type != FurnitureType.OfficeDesk) refund += FurnitureCatalog.PricePence(type);
                    continue;
                }
                SpawnFurniture(type, f.position, Quaternion.Euler(0f, f.yaw, 0f))?.ServerSetFinish((WallFinish)f.finish);
                present.Add(type);
            }

            // Saves from before the bar was placeable: give them the standard bar.
            if (layoutVersion < 1 && !present.Contains(FurnitureType.BarCounter))
                foreach (var f in classicLayout ?? Array.Empty<FurnitureSave>())
                    if (FurnitureCatalog.IsBarItem((FurnitureType)f.type))
                        SpawnFurniture((FurnitureType)f.type, f.position, Quaternion.Euler(0f, f.yaw, 0f));

            if (remodel)
            {
                foreach (var f in defaultLayout ?? Array.Empty<FurnitureSave>())
                {
                    bool taken = false;
                    foreach (var p in Placeable.All)
                        if (p != null && p.IsSpawned && !p.IsDecor && p.IsStructure && (p.transform.position - f.position).sqrMagnitude < 0.04f)
                            taken = true;
                    if (!taken) SpawnFurniture((FurnitureType)f.type, f.position, Quaternion.Euler(0f, f.yaw, 0f));
                }
                if (refund > 0)
                {
                    BarTill.Instance?.ServerDeposit(refund, new Vector3(-5f, 1.5f, -2f));
                    DayClock.Instance?.ServerAnnounce(Loc.F("The pub's been rebuilt round the bar room: {0} back for the furniture that was elsewhere", Money.Format(refund)), 6f);
                }
            }
            // Saves from before the noticeboards were placeable: hang them where they used to be.
            else if (layoutVersion < 5)
            {
                foreach (var f in defaultLayout ?? Array.Empty<FurnitureSave>())
                {
                    var type = (FurnitureType)f.type;
                    if (FurnitureCatalog.IsBoard(type) && !present.Contains(type))
                        SpawnFurniture(type, f.position, Quaternion.Euler(0f, f.yaw, 0f));
                }
            }
            QueueNavRebuild();
        }
    }
}
