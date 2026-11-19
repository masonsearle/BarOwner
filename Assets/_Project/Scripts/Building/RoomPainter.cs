using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>What a painted bit of floor is for.</summary>
    public enum RoomType : byte
    {
        Default = 0,   // whatever the building says (unpainted)
        Customer = 1,  // customers can go here: seats, decor and glass collecting count
        Staff = 2,     // staff only: customers stay out, no customer furniture
    }

    [Serializable]
    public struct RoomCell : INetworkSerializable, IEquatable<RoomCell>
    {
        public short X, Z;
        public RoomType Type;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref X);
            serializer.SerializeValue(ref Z);
            serializer.SerializeValue(ref Type);
        }

        public bool Equals(RoomCell other) => X == other.X && Z == other.Z && Type == other.Type;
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

        private NetworkList<RoomCell> _cells;
        private readonly Dictionary<int, RoomType> _lookup = new();

        private void Awake() => _cells = new NetworkList<RoomCell>();

        public override void OnNetworkSpawn()
        {
            Instance = this;
            _cells.OnListChanged += OnCellsChanged;
            RebuildLookup();
        }

        public override void OnNetworkDespawn()
        {
            _cells.OnListChanged -= OnCellsChanged;
            if (Instance == this) Instance = null;
        }

        private static int Key(int x, int z) => (x << 16) ^ (z & 0xFFFF);
        public static int CellX(float x) => Mathf.FloorToInt(x / Cell);
        public static int CellZ(float z) => Mathf.FloorToInt(z / Cell);
        public static Vector3 CellCentre(int x, int z) => new((x + 0.5f) * Cell, 0f, (z + 0.5f) * Cell);

        /// <summary>The painted type at this point, if any.</summary>
        public static bool TryGet(Vector3 p, out RoomType type)
        {
            type = RoomType.Default;
            if (Instance == null || Instance._lookup.Count == 0) return false;
            return Instance._lookup.TryGetValue(Key(CellX(p.x), CellZ(p.z)), out type);
        }

        /// <summary>Can this cell be painted at all?</summary>
        public static bool Paintable(int x, int z)
        {
            Vector3 c = CellCentre(x, z) + Vector3.up * 0.5f;
            return PubZones.IsIndoorOpen(c) && !PubZones.IsBehindBar(c);
        }

        /// <summary>SERVER: paint a rectangle of cells (world corners). Default = clear the paint.</summary>
        public void ServerPaint(Vector3 cornerA, Vector3 cornerB, RoomType type)
        {
            if (!IsServer) return;
            int x0 = CellX(Mathf.Min(cornerA.x, cornerB.x)), x1 = CellX(Mathf.Max(cornerA.x, cornerB.x));
            int z0 = CellZ(Mathf.Min(cornerA.z, cornerB.z)), z1 = CellZ(Mathf.Max(cornerA.z, cornerB.z));
            if ((x1 - x0 + 1) * (z1 - z0 + 1) > 4000) return; // silly-sized request

            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    if (!Paintable(x, z)) continue;
                    int index = IndexOf(x, z);
                    if (type == RoomType.Default)
                    {
                        if (index >= 0) _cells.RemoveAt(index);
                    }
                    else if (index >= 0)
                    {
                        if (_cells[index].Type != type) _cells[index] = new RoomCell { X = (short)x, Z = (short)z, Type = type };
                    }
                    else _cells.Add(new RoomCell { X = (short)x, Z = (short)z, Type = type });
                }
        }

        private int IndexOf(int x, int z)
        {
            for (int i = 0; i < _cells.Count; i++)
                if (_cells[i].X == x && _cells[i].Z == z) return i;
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
            foreach (var c in _cells) _lookup[Key(c.X, c.Z)] = c.Type;
            Changed?.Invoke();
        }
    }
}
