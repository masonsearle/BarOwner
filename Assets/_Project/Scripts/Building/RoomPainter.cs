using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Building
{
    /// <summary>What a painted bit of floor is for.</summary>
    public enum RoomType : byte
    {
        Default = 0,   // whatever the building says (unpainted)
        Customer = 1,  // customers can go here: seats, decor and glass collecting count
        Staff = 2,     // staff only: customers stay out, no customer furniture
    }

    /// <summary>What a bit of floor is surfaced with (build mode's Floors tab).</summary>
    public enum FloorFinish : byte
    {
        None = 0,
        Carpet = 1,   // indoor
        Boards = 2,   // indoor
        Tiles = 3,    // indoor
        Patio = 4,    // outdoor: makes open land an outdoor customer area
        Decking = 5,  // outdoor
        Gravel = 6,   // outdoor
    }

    public static class FloorFinishes
    {
        public static readonly FloorFinish[] All =
        {
            FloorFinish.Carpet, FloorFinish.Boards, FloorFinish.Tiles, FloorFinish.Patio, FloorFinish.Decking, FloorFinish.Gravel,
        };

        public static bool IsOutdoor(FloorFinish f) => f >= FloorFinish.Patio;

        public static string Name(FloorFinish f) => f switch
        {
            FloorFinish.Carpet => Loc.T("Pub carpet"),
            FloorFinish.Boards => Loc.T("Floorboards"),
            FloorFinish.Tiles => Loc.T("Tiles"),
            FloorFinish.Patio => Loc.T("Patio slabs"),
            FloorFinish.Decking => Loc.T("Decking"),
            FloorFinish.Gravel => Loc.T("Gravel"),
            _ => Loc.T("Bare"),
        };

        /// <summary>Price per half-metre cell, in pence (4 cells to the square metre).</summary>
        public static int PricePerCell(FloorFinish f) => f switch
        {
            FloorFinish.Carpet => 400,
            FloorFinish.Boards => 500,
            FloorFinish.Tiles => 500,
            FloorFinish.Patio => 600,
            FloorFinish.Decking => 600,
            FloorFinish.Gravel => 200,
            _ => 0,
        };
    }

    /// <summary>Roof shapes (build mode's Roof view).</summary>
    public enum RoofStyle : byte { Flat = 0, Gable = 1, GableTurned = 2, Hipped = 3, LeanTo = 4, LeanToTurned = 5 }

    /// <summary>A roof you've dragged out in the Roof view: a rectangle of half-metre cells, a shape and the storey it sits on.</summary>
    [Serializable]
    public struct RoofPiece : INetworkSerializable, IEquatable<RoofPiece>
    {
        public short X0, Z0, X1, Z1; // inclusive cell range (RoomPainter cells)
        public RoofStyle Style;
        public byte Level;           // sits on top of this storey's walls (0 = ground floor, 1 = first)

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref X0); serializer.SerializeValue(ref Z0);
            serializer.SerializeValue(ref X1); serializer.SerializeValue(ref Z1);
            serializer.SerializeValue(ref Style); serializer.SerializeValue(ref Level);
        }

        public bool Contains(int x, int z) => x >= X0 && x <= X1 && z >= Z0 && z <= Z1;
        public bool Equals(RoofPiece o) => X0 == o.X0 && Z0 == o.Z0 && X1 == o.X1 && Z1 == o.Z1 && Style == o.Style && Level == o.Level;
        public override bool Equals(object obj) => obj is RoofPiece o && Equals(o);
        public override int GetHashCode() => (X0 << 16) ^ Z0 ^ (X1 << 8) ^ Z1;
    }

    [Serializable]
    public struct RoomCell : INetworkSerializable, IEquatable<RoomCell>
    {
        public short X, Z;
        public RoomType Type;
        public FloorFinish Floor;
        public byte Level; // 0 = ground floor, 1 = first floor (GDD M28)

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref X);
            serializer.SerializeValue(ref Z);
            serializer.SerializeValue(ref Type);
            serializer.SerializeValue(ref Floor);
            serializer.SerializeValue(ref Level);
        }

        public bool Equals(RoomCell other) => X == other.X && Z == other.Z && Type == other.Type && Floor == other.Floor && Level == other.Level;
        public override bool Equals(object obj) => obj is RoomCell other && Equals(other);
        public override int GetHashCode() => (X << 16) ^ Z;
    }

    /// <summary>
    /// The floor-paint layer from build mode's Rooms tab: half-metre cells painted "customer area" or
    /// "staff only", overriding the building's default zones (<see cref="PubZones"/>). Only indoor
    /// floor in open parts of the pub can be painted, and never the staff side of the bar.
    /// </summary>
    public class RoomPainter : NetworkBehaviour
    {
        public const float Cell = 0.5f;

        public static RoomPainter Instance { get; private set; }

        /// <summary>Raised on every machine when the paint changes (build mode redraws its overlay).</summary>
        public static event Action Changed;

        [SerializeField, Tooltip("Floor finish materials, indexed by FloorFinish (index 0 unused).")] private Material[] finishMaterials;

        private NetworkList<RoomCell> _cells;
        private readonly Dictionary<int, RoomType> _lookup = new();
        private readonly Dictionary<int, FloorFinish> _floors = new();
        private MeshFilter[] _floorMeshes;

        private void Awake()
        {
            _cells = new NetworkList<RoomCell>();
            _roofs = new NetworkList<RoofPiece>();
        }

        // ---------------------------------------------------------------- roofs (pieces you drag out in the Roof view)

        private NetworkList<RoofPiece> _roofs;
        /// <summary>Raised on every machine when a roof is added, changed or taken off (RoomBuilder redraws the roofs).</summary>
        public static event Action RoofsChanged;

        public static int RoofCount => Instance != null ? Instance._roofs.Count : 0;
        public static RoofPiece RoofAt(int index) => Instance._roofs[index];

        /// <summary>The roof piece over this cell (topmost if several), or -1.</summary>
        public static int RoofIndexAt(int x, int z)
        {
            if (Instance == null) return -1;
            int best = -1;
            for (int i = 0; i < Instance._roofs.Count; i++)
                if (Instance._roofs[i].Contains(x, z) && (best < 0 || Instance._roofs[i].Level >= Instance._roofs[best].Level)) best = i;
            return best;
        }

        public void ServerAddRoof(RoofPiece piece) { if (IsServer && _roofs.Count < 200) _roofs.Add(piece); }

        public void ServerRestyleRoof(int index, RoofStyle style)
        {
            if (!IsServer || index < 0 || index >= _roofs.Count) return;
            var p = _roofs[index];
            p.Style = style;
            _roofs[index] = p;
        }

        public void ServerRemoveRoof(int index) { if (IsServer && index >= 0 && index < _roofs.Count) _roofs.RemoveAt(index); }

        public RoofPiece[] ServerExportRoofs()
        {
            var result = new RoofPiece[_roofs.Count];
            for (int i = 0; i < _roofs.Count; i++) result[i] = _roofs[i];
            return result;
        }

        public void ServerImportRoofs(RoofPiece[] pieces)
        {
            if (!IsServer) return;
            _roofs.Clear();
            if (pieces != null) foreach (var p in pieces) _roofs.Add(p);
        }

        private void OnRoofsChanged(NetworkListEvent<RoofPiece> change) => RoofsChanged?.Invoke();

        public override void OnNetworkSpawn()
        {
            Instance = this;
            _cells.OnListChanged += OnCellsChanged;
            _roofs.OnListChanged += OnRoofsChanged;
            OnRoofsChanged(default);
            Staircase.Changed += RebuildFloors;
            RebuildLookup();
        }

        public override void OnNetworkDespawn()
        {
            _cells.OnListChanged -= OnCellsChanged;
            _roofs.OnListChanged -= OnRoofsChanged;
            Staircase.Changed -= RebuildFloors;
            if (Instance == this) Instance = null;
        }

        private static int Key(int x, int z, int level = 0) => ((x & 0x3FFF) << 16) ^ (z & 0xFFFF) ^ (level << 30);
        private static float LevelY(int level) => level * UpperFloor.Height;
        public static int CellX(float x) => Mathf.FloorToInt(x / Cell);
        public static int CellZ(float z) => Mathf.FloorToInt(z / Cell);
        public static Vector3 CellCentre(int x, int z, int level = 0) => new((x + 0.5f) * Cell, LevelY(level), (z + 0.5f) * Cell);

        /// <summary>The painted type at this point, if any.</summary>
        public static bool TryGet(Vector3 p, out RoomType type)
        {
            type = RoomType.Default;
            if (Instance == null || Instance._lookup.Count == 0) return false;
            return Instance._lookup.TryGetValue(Key(CellX(p.x), CellZ(p.z), UpperFloor.LevelOf(p)), out type);
        }

        /// <summary>The floor finish laid at this point (None if bare).</summary>
        public static FloorFinish FloorAt(Vector3 p)
        {
            if (Instance == null || Instance._floors.Count == 0) return FloorFinish.None;
            return Instance._floors.TryGetValue(Key(CellX(p.x), CellZ(p.z), UpperFloor.LevelOf(p)), out var f) ? f : FloorFinish.None;
        }

        /// <summary>Open land with an outdoor surface laid (patio, decking, gravel): an outdoor customer area.</summary>
        public static bool IsOutdoorArea(Vector3 p) => FloorFinishes.IsOutdoor(FloorAt(p))
            && (UpperFloor.LevelOf(p) > 0 ? RoomBuilder.IsRoofTerrace(p) : PubZones.OnLand(p) && !PubZones.IsIndoorOpen(p));

        /// <summary>Can this finish go on this cell? Indoor finishes inside, outdoor ones on open land.</summary>
        public static bool CanSurface(int x, int z, FloorFinish finish, int level = 0)
        {
            Vector3 c = CellCentre(x, z, level) + Vector3.up * 0.5f;
            if (PubZones.IsBehindBar(c) && FloorFinishes.IsOutdoor(finish)) return false;
            if (finish == FloorFinish.None) return true;
            if (!FloorFinishes.IsOutdoor(finish)) return PubZones.IsIndoorOpen(c);
            return level > 0 ? RoomBuilder.IsRoofTerrace(c) : PubZones.OnLand(c) && !PubZones.IsIndoorOpen(c);
        }

        /// <summary>Can this cell be painted at all?</summary>
        public static bool Paintable(int x, int z, int level = 0)
        {
            Vector3 c = CellCentre(x, z, level) + Vector3.up * 0.5f;
            return PubZones.IsIndoorOpen(c) && !PubZones.IsBehindBar(c);
        }

        /// <summary>SERVER: paint a rectangle of cells (world corners). Default = clear the paint.</summary>
        public void ServerPaint(Vector3 cornerA, Vector3 cornerB, RoomType type)
        {
            if (!IsServer) return;
            int level = UpperFloor.LevelOf(cornerA + Vector3.up * 0.1f);
            int x0 = CellX(Mathf.Min(cornerA.x, cornerB.x)), x1 = CellX(Mathf.Max(cornerA.x, cornerB.x));
            int z0 = CellZ(Mathf.Min(cornerA.z, cornerB.z)), z1 = CellZ(Mathf.Max(cornerA.z, cornerB.z));
            if ((x1 - x0 + 1) * (z1 - z0 + 1) > 4000) return; // silly-sized request

            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    if (!Paintable(x, z, level)) continue;
                    int index = IndexOf(x, z, level);
                    var floor = index >= 0 ? _cells[index].Floor : FloorFinish.None;
                    SetCell(index, x, z, type, floor, level);
                }
        }

        /// <summary>Write a cell (removing it when it's back to plain default).</summary>
        private void SetCell(int index, int x, int z, RoomType type, FloorFinish floor, int level)
        {
            var cell = new RoomCell { X = (short)x, Z = (short)z, Type = type, Floor = floor, Level = (byte)level };
            if (type == RoomType.Default && floor == FloorFinish.None)
            {
                if (index >= 0) _cells.RemoveAt(index);
            }
            else if (index >= 0)
            {
                if (!_cells[index].Equals(cell)) _cells[index] = cell;
            }
            else _cells.Add(cell);
        }

        /// <summary>SERVER: what laying this finish over a rectangle would cost (cells that change).</summary>
        public int ServerSurfaceCost(Vector3 cornerA, Vector3 cornerB, FloorFinish finish, out int cells)
        {
            cells = 0;
            int level = UpperFloor.LevelOf(cornerA + Vector3.up * 0.1f);
            int x0 = CellX(Mathf.Min(cornerA.x, cornerB.x)), x1 = CellX(Mathf.Max(cornerA.x, cornerB.x));
            int z0 = CellZ(Mathf.Min(cornerA.z, cornerB.z)), z1 = CellZ(Mathf.Max(cornerA.z, cornerB.z));
            if ((x1 - x0 + 1) * (z1 - z0 + 1) > 4000) return int.MaxValue;
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    if (!CanSurface(x, z, finish, level)) continue;
                    int index = IndexOf(x, z, level);
                    var current = index >= 0 ? _cells[index].Floor : FloorFinish.None;
                    if (current == finish) continue;
                    cells++;
                }
            return cells * FloorFinishes.PricePerCell(finish);
        }

        /// <summary>SERVER: lay a floor finish over a rectangle (None = take it up). Paid for by the caller.</summary>
        public void ServerSurface(Vector3 cornerA, Vector3 cornerB, FloorFinish finish)
        {
            if (!IsServer) return;
            int level = UpperFloor.LevelOf(cornerA + Vector3.up * 0.1f);
            int x0 = CellX(Mathf.Min(cornerA.x, cornerB.x)), x1 = CellX(Mathf.Max(cornerA.x, cornerB.x));
            int z0 = CellZ(Mathf.Min(cornerA.z, cornerB.z)), z1 = CellZ(Mathf.Max(cornerA.z, cornerB.z));
            if ((x1 - x0 + 1) * (z1 - z0 + 1) > 4000) return;
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    if (!CanSurface(x, z, finish, level)) continue;
                    int index = IndexOf(x, z, level);
                    var type = index >= 0 ? _cells[index].Type : RoomType.Default;
                    SetCell(index, x, z, type, finish, level);
                }
        }

        private int IndexOf(int x, int z, int level)
        {
            for (int i = 0; i < _cells.Count; i++)
                if (_cells[i].X == x && _cells[i].Z == z && _cells[i].Level == level) return i;
            return -1;
        }

        public RoomCell[] ServerExport()
        {
            var result = new RoomCell[_cells.Count];
            for (int i = 0; i < _cells.Count; i++) result[i] = _cells[i];
            return result;
        }

        public void ServerImport(RoomCell[] cells)
        {
            if (!IsServer) return;
            _cells.Clear();
            if (cells == null) return;
            foreach (var c in cells) _cells.Add(c);
        }

        private void OnCellsChanged(NetworkListEvent<RoomCell> change) => RebuildLookup();

        private void RebuildLookup()
        {
            _lookup.Clear();
            _floors.Clear();
            foreach (var c in _cells)
            {
                if (c.Type != RoomType.Default) _lookup[Key(c.X, c.Z, c.Level)] = c.Type;
                if (c.Floor != FloorFinish.None) _floors[Key(c.X, c.Z, c.Level)] = c.Floor;
            }
            RebuildFloors();
            Changed?.Invoke();
        }

        /// <summary>One mesh per finish, a hair above the ground/floor, made of the laid cells.</summary>
        private void RebuildFloors()
        {
            if (finishMaterials == null || finishMaterials.Length == 0) return;
            if (_floorMeshes == null)
            {
                _floorMeshes = new MeshFilter[finishMaterials.Length];
                for (int i = 1; i < finishMaterials.Length; i++)
                {
                    var go = new GameObject($"Floor_{(FloorFinish)i}", typeof(MeshFilter), typeof(MeshRenderer));
                    go.transform.SetParent(transform, false);
                    go.transform.position = Vector3.zero;
                    go.transform.rotation = Quaternion.identity;
                    go.GetComponent<MeshRenderer>().sharedMaterial = finishMaterials[i];
                    _floorMeshes[i] = go.GetComponent<MeshFilter>();
                    _floorMeshes[i].sharedMesh = new Mesh { name = go.name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                }
            }
            for (int i = 1; i < _floorMeshes.Length; i++)
            {
                var verts = new List<Vector3>();
                var uvs = new List<Vector2>();
                var tris = new List<int>();
                foreach (var c in _cells)
                {
                    if ((int)c.Floor != i) continue;
                    if (c.Level > 0 && Staircase.InStairwell(CellCentre(c.X, c.Z, c.Level))) continue; // (the stairwell)
                    int x = c.X, z = c.Z;
                    float x0 = x * Cell, z0 = z * Cell, x1 = x0 + Cell, z1 = z0 + Cell;
                    float y = LevelY(c.Level) + 0.016f;
                    int n = verts.Count;
                    verts.Add(new Vector3(x0, y, z0)); verts.Add(new Vector3(x0, y, z1)); verts.Add(new Vector3(x1, y, z1)); verts.Add(new Vector3(x1, y, z0));
                    uvs.Add(new Vector2(x0, z0)); uvs.Add(new Vector2(x0, z1)); uvs.Add(new Vector2(x1, z1)); uvs.Add(new Vector2(x1, z0));
                    tris.Add(n); tris.Add(n + 1); tris.Add(n + 2); tris.Add(n); tris.Add(n + 2); tris.Add(n + 3);
                }
                var mesh = _floorMeshes[i].sharedMesh;
                mesh.Clear();
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
            }
        }
    }
}
