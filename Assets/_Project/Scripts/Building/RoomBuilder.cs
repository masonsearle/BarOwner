using System;
using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// Turns walls into rooms, on both storeys. Ground floor: any area of land fully closed in by walls (doorways
    /// and windows count; half walls don't), by your own walls alone or against the building's, becomes a room.
    /// First floor (GDD M28, once the First floor upgrade is bought): the roofs (the building and every ground-floor
    /// room) are a walkable deck; walls closing in part of the deck make a room up there. Every room gets a floor,
    /// a ceiling, a light and a flat roof with a parapet (automatic roofing), and counts as indoors (customer area
    /// by default). Every client works this out locally from the placed walls, so nothing extra is networked.
    /// </summary>
    public class RoomBuilder : MonoBehaviour
    {
        public static RoomBuilder Instance { get; private set; }

        /// <summary>Raised whenever the set of built rooms changes.</summary>
        public static event Action Changed;
        /// <summary>Raised after every re-think of the walls (the deck drops its parapet where a wall stands).</summary>
        public static event Action Rebuilt;

        public const float Cell = 0.5f;

        [SerializeField, Tooltip("South-west corner of the grid (x, z); must sit on a half-metre line.")] private Vector2 gridMin = new(-12f, -9f);
        [SerializeField, Tooltip("North-east corner of the grid (x, z).")] private Vector2 gridMax = new(18f, 16f);
        [SerializeField, Tooltip("The building's own outside walls next to the land, as (x0, z0, x1, z1) lines.")] private Vector4[] fixedWalls = Array.Empty<Vector4>();
        [SerializeField] private Material floorMaterial;
        [SerializeField] private Material ceilingMaterial;
        [SerializeField, Tooltip("The flat roof over built rooms (seen from outside): felt / lead grey.")] private Material roofMaterial;
        [SerializeField, Tooltip("The parapet wall round the edge of a built room's roof.")] private Material parapetMaterial;
        [SerializeField, Tooltip("Pitched roofs (slate).")] private Material slateMaterial;
        [SerializeField] private float ceilingHeight = 3.15f;
        [SerializeField, Tooltip("Layer for the ceilings (hidden from the build-mode camera).")] private int ceilingLayer = 10;

        /// <summary>The ground floor's height of a storey (the first floor's surface).</summary>
        public static float StoreyHeight => UpperFloor.Height;

        private sealed class Storey
        {
            public bool[] Built, HBlock, VBlock;
            public GameObject Floor, Ceiling, Roof, Parapet;
            public readonly List<GameObject> Lights = new();
        }

        private int _w, _h;
        private readonly Storey[] _storeys = new Storey[2];
        private int[] _queue;
        private bool[] _reached;
        private int _signature = int.MinValue;
        private float _nextCheck;

        private void Awake()
        {
            Instance = this;
            RoomPainter.RoofsChanged += MarkDirty;
            Interaction.LightSwitch.Toggled += OnLightsToggled;
            Staircase.Changed += MarkDirty;
            _w = Mathf.RoundToInt((gridMax.x - gridMin.x) / Cell);
            _h = Mathf.RoundToInt((gridMax.y - gridMin.y) / Cell);
            for (int l = 0; l < _storeys.Length; l++)
                _storeys[l] = new Storey { Built = new bool[_w * _h], HBlock = new bool[_w * (_h + 1)], VBlock = new bool[(_w + 1) * _h] };
            _reached = new bool[_w * _h];
            _queue = new int[_w * _h];
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Interaction.LightSwitch.Toggled -= OnLightsToggled;
            Staircase.Changed -= MarkDirty;
            RoomPainter.RoofsChanged -= MarkDirty;
        }

        private void MarkDirty() => _signature = int.MinValue;

        /// <summary>Built rooms' lights follow the pub's main light switch.</summary>
        private void OnLightsToggled(bool on)
        {
            foreach (var s in _storeys)
                foreach (var go in s.Lights)
                    if (go != null && go.TryGetComponent(out Light l)) l.enabled = on;
        }

        /// <summary>Have you built any rooms on your land yet?</summary>
        public static bool AnyRoom()
        {
            var r = Instance;
            if (r == null) return false;
            foreach (bool b in r._storeys[0].Built) if (b) return true;
            return false;
        }

        /// <summary>Is this point inside a room you've built (on the land, or upstairs)?</summary>
        public static bool IsBuilt(Vector3 p)
        {
            var r = Instance;
            if (r == null || !r.CellOf(p, out int i, out int j)) return false;
            int level = UpperFloor.LevelOf(p);
            return level < r._storeys.Length && r._storeys[level].Built[i + j * r._w];
        }

        /// <summary>
        /// Is there first-floor deck here (the flat roof over the building or a ground-floor room, once the first
        /// floor's bought)? Stairwells count unless <paramref name="solidOnly"/>.
        /// </summary>
        public static bool IsDeck(Vector3 p, bool solidOnly = false)
        {
            var r = Instance;
            if (r == null || !r.CellOf(p, out int i, out int j)) return false;
            return r.DeckCell(i, j) && (!solidOnly || !Staircase.InStairwell(r.CellCentre(i, j)));
        }

        /// <summary>Upstairs, open to the sky: a roof terrace (an outdoor customer area by default).</summary>
        public static bool IsRoofTerrace(Vector3 p) => UpperFloor.LevelOf(p) == 1 && IsDeck(p, true) && !IsBuilt(p);

        private bool CellOf(Vector3 p, out int i, out int j)
        {
            i = Mathf.FloorToInt((p.x - gridMin.x) / Cell);
            j = Mathf.FloorToInt((p.z - gridMin.y) / Cell);
            return i >= 0 && j >= 0 && i < _w && j < _h;
        }

        /// <summary>The deck: over the original building or a ground-floor room, once the first floor's bought.</summary>
        private bool DeckCell(int i, int j)
        {
            if (!UpperFloor.Open) return false;
            Vector3 c = CellCentre(i, j);
            if (!UpperFloor.OverBuilding(c) && !_storeys[0].Built[i + j * _w]) return false;
            // A pitched roof you've put over a ground-floor room isn't deck (unless there's a room upstairs: it's on that).
            return !PitchedRoofOver(i, j, 0) || _storeys[1].Built[i + j * _w];
        }

        /// <summary>Is there a (non-flat) roof piece over this cell, sitting on this storey?</summary>
        private bool PitchedRoofOver(int i, int j, int level)
        {
            Vector3 c = CellCentre(i, j);
            int x = RoomPainter.CellX(c.x), z = RoomPainter.CellZ(c.z);
            for (int k = 0; k < RoomPainter.RoofCount; k++)
            {
                var p = RoomPainter.RoofAt(k);
                if (p.Level == level && p.Style != RoofStyle.Flat && p.Contains(x, z)) return true;
            }
            return false;
        }

        private bool CoveredByPiece(int i, int j)
        {
            Vector3 c = CellCentre(i, j);
            return RoomPainter.RoofIndexAt(RoomPainter.CellX(c.x), RoomPainter.CellZ(c.z)) >= 0;
        }

        // ---------------------------------------------------------------- roofs: one layer over the top of everything

        private GameObject _roofTiles, _roofWalls, _roofFlat, _roofEdges;

        /// <summary>Which storey is the top of the room at this point (-1 = none).</summary>
        public int TopLevelAt(Vector3 p) => CellOf(p, out int i, out int j) ? TopLevel(i, j) : -1;

        /// <summary>Which storey's ceiling is the top here (1 = a room upstairs, 0 = the ground floor, -1 = open sky).</summary>
        private int TopLevel(int i, int j)
        {
            if (Built(1, i, j)) return 1;
            if (Built(0, i, j) || PubZones.InFixedBuilding(CellCentre(i, j))) return 0;
            return -1;
        }

        /// <summary>The storey a roof dragged over these cells (RoomPainter coordinates) sits on: the highest room under it.</summary>
        public int RoofLevelFor(int x0, int z0, int x1, int z1)
        {
            int level = 0;
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                    if (CellOf(new Vector3((x + 0.5f) * RoomPainter.Cell, 0f, (z + 0.5f) * RoomPainter.Cell), out int i, out int j))
                        level = Mathf.Max(level, TopLevel(i, j));
            return level;
        }

        private void BuildRoofs()
        {
            if (_roofTiles == null)
            {
                _roofTiles = MakeSurface("Roofs_Pitched", slateMaterial != null ? slateMaterial : roofMaterial, ceilingLayer);
                _roofWalls = MakeSurface("Roofs_GableEnds", parapetMaterial != null ? parapetMaterial : ceilingMaterial, ceilingLayer);
                _roofFlat = MakeSurface("Roofs_Flat", roofMaterial != null ? roofMaterial : ceilingMaterial, ceilingLayer);
                _roofEdges = MakeSurface("Roofs_Parapets", parapetMaterial != null ? parapetMaterial : ceilingMaterial, ceilingLayer);
            }
            var tiles = (new List<Vector3>(), new List<Vector2>(), new List<int>());
            var ends = (new List<Vector3>(), new List<Vector2>(), new List<int>());
            var flat = (new List<Vector3>(), new List<Vector2>(), new List<int>());
            var edges = (new List<Vector3>(), new List<Vector2>(), new List<int>());

            // 1. Every room's top that no roof piece covers gets a plain flat roof with a low parapet (over the ground
            //    floor, once the first floor's bought, that's the walkable deck instead: UpperFloor draws it).
            for (int j = 0; j < _h; j++)
                for (int i = 0; i < _w; i++)
                {
                    int top = TopLevel(i, j);
                    if (top < 0 || CoveredByPiece(i, j)) continue;
                    bool building = PubZones.InFixedBuilding(CellCentre(i, j));
                    if (top == 0 && (UpperFloor.Open || building)) continue; // the deck, or the original pitched roof (art)
                    float x0 = gridMin.x + i * Cell, z0 = gridMin.y + j * Cell, x1 = x0 + Cell, z1 = z0 + Cell;
                    Quad(flat.Item1, flat.Item2, flat.Item3, x0, z0, x1, z1, top * StoreyHeight + ceilingHeight + RoofLift, up: true);
                    bool Same(int ni, int nj) => ni >= 0 && nj >= 0 && ni < _w && nj < _h && TopLevel(ni, nj) == top && !CoveredByPiece(ni, nj);
                    float b = top * StoreyHeight;
                    if (!Same(i - 1, j)) Parapet(edges.Item1, edges.Item2, edges.Item3, new Vector3(x0, 0f, z0), new Vector3(x0, 0f, z1), Vector3.left, b);
                    if (!Same(i + 1, j)) Parapet(edges.Item1, edges.Item2, edges.Item3, new Vector3(x1, 0f, z1), new Vector3(x1, 0f, z0), Vector3.right, b);
                    if (!Same(i, j - 1)) Parapet(edges.Item1, edges.Item2, edges.Item3, new Vector3(x1, 0f, z0), new Vector3(x0, 0f, z0), Vector3.back, b);
                    if (!Same(i, j + 1)) Parapet(edges.Item1, edges.Item2, edges.Item3, new Vector3(x0, 0f, z1), new Vector3(x1, 0f, z1), Vector3.forward, b);
                }

            // 2. The roofs you've dragged out.
            for (int k = 0; k < RoomPainter.RoofCount; k++)
            {
                var p = RoomPainter.RoofAt(k);
                AddPiece(tiles, ends, flat, p.Style, p.X0 * RoomPainter.Cell, p.Z0 * RoomPainter.Cell, (p.X1 + 1) * RoomPainter.Cell, (p.Z1 + 1) * RoomPainter.Cell,
                    p.Level * StoreyHeight + ceilingHeight);
            }

            SetMesh(_roofTiles, tiles.Item1, tiles.Item2, tiles.Item3);
            SetMesh(_roofWalls, ends.Item1, ends.Item2, ends.Item3);
            SetMesh(_roofFlat, flat.Item1, flat.Item2, flat.Item3);
            SetMesh(_roofEdges, edges.Item1, edges.Item2, edges.Item3);
            // Roof items (chimneys, vents...) sit on these: give them colliders for build mode's roof view.
            foreach (var go in new[] { _roofTiles, _roofFlat })
            {
                var mesh = go.GetComponent<MeshFilter>().sharedMesh;
                var mc = go.GetComponent<MeshCollider>();
                if (mc == null) { mc = go.AddComponent<MeshCollider>(); go.AddComponent<RoofSurface>(); }
                mc.sharedMesh = null;
                if (mesh.vertexCount > 0) mc.sharedMesh = mesh;
            }
        }

        private static void AddPiece((List<Vector3>, List<Vector2>, List<int>) tiles, (List<Vector3>, List<Vector2>, List<int>) ends,
            (List<Vector3>, List<Vector2>, List<int>) flat, RoofStyle style, float x0, float z0, float x1, float z1, float y)
        {
            if (style == RoofStyle.Flat)
            {
                // A flat roof slab with a fascia all round (a canopy over a garden, or a flat top you chose).
                const float o = 0.15f, t = 0.18f;
                Quad(flat.Item1, flat.Item2, flat.Item3, x0 - o, z0 - o, x1 + o, z1 + o, y + t, up: true);
                Quad(flat.Item1, flat.Item2, flat.Item3, x0 - o, z0 - o, x1 + o, z1 + o, y, up: false);
                var a = new Vector3(x0 - o, 0f, z0 - o); var b = new Vector3(x1 + o, 0f, z0 - o);
                var c = new Vector3(x1 + o, 0f, z1 + o); var d = new Vector3(x0 - o, 0f, z1 + o);
                Face(ends.Item1, ends.Item2, ends.Item3, a, b, y, y + t, Vector3.back);
                Face(ends.Item1, ends.Item2, ends.Item3, b, c, y, y + t, Vector3.right);
                Face(ends.Item1, ends.Item2, ends.Item3, c, d, y, y + t, Vector3.forward);
                Face(ends.Item1, ends.Item2, ends.Item3, d, a, y, y + t, Vector3.left);
                return;
            }
            PitchedRoof(tiles, ends, style, x0, z0, x1, z1, y);
        }

        /// <summary>Build mode's roof ghost: this shape over this rectangle (world corners), at the right height.</summary>
        public void RoofPreview(Vector3 cornerA, Vector3 cornerB, RoofStyle style, Mesh mesh)
        {
            int x0 = RoomPainter.CellX(Mathf.Min(cornerA.x, cornerB.x)), x1 = RoomPainter.CellX(Mathf.Max(cornerA.x, cornerB.x));
            int z0 = RoomPainter.CellZ(Mathf.Min(cornerA.z, cornerB.z)), z1 = RoomPainter.CellZ(Mathf.Max(cornerA.z, cornerB.z));
            float y = RoofLevelFor(x0, z0, x1, z1) * StoreyHeight + ceilingHeight + 0.03f;
            var a = (new List<Vector3>(), new List<Vector2>(), new List<int>());
            AddPiece(a, a, a, style, x0 * RoomPainter.Cell, z0 * RoomPainter.Cell, (x1 + 1) * RoomPainter.Cell, (z1 + 1) * RoomPainter.Cell, y);
            mesh.Clear();
            mesh.SetVertices(a.Item1);
            mesh.SetUVs(0, a.Item2);
            mesh.SetTriangles(a.Item3, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        private const float Pitch = 0.7f, Overhang = 0.3f;

        /// <summary>A pitched roof over a rectangle: gable (ridge along the long side), turned, hipped, or a lean-to.</summary>
        private static void PitchedRoof((List<Vector3> v, List<Vector2> uv, List<int> t) tiles, (List<Vector3> v, List<Vector2> uv, List<int> t) ends,
            RoofStyle style, float x0, float z0, float x1, float z1, float y)
        {
            float wx = x1 - x0, wz = z1 - z0;
            bool turned = style == RoofStyle.GableTurned || style == RoofStyle.LeanToTurned;
            bool ridgeAlongX = turned ? wx < wz : wx >= wz;
            // Work in a frame where the ridge runs along "a" (length la) and the slopes fall across "b" (width lb).
            float la = ridgeAlongX ? wx : wz, lb = ridgeAlongX ? wz : wx;
            Vector3 P(float a, float b, float h) => ridgeAlongX ? new Vector3(x0 + a, y + h, z0 + b) : new Vector3(x0 + b, y + h, z0 + a);
            float o = Overhang, drop = o * Pitch;
            if (style == RoofStyle.LeanTo || style == RoofStyle.LeanToTurned)
            {
                // One slope, high at the back (b = lb) down to the front (b = 0), with triangular side walls.
                float high = lb * Pitch * 0.6f;
                Slope(tiles, P(-o, -o, -drop * 0.6f), P(la + o, -o, -drop * 0.6f), P(la + o, lb + o, high + o * Pitch * 0.6f), P(-o, lb + o, high + o * Pitch * 0.6f), la);
                Tri(ends, P(0f, 0f, 0f), P(0f, lb, 0f), P(0f, lb, high));
                Tri(ends, P(la, lb, 0f), P(la, 0f, 0f), P(la, lb, high));
                // The back wall up to the high edge.
                for (int side = 0; side < 2; side++) // own vertices per side, so the normals don't cancel out
                {
                    int n = ends.v.Count;
                    ends.v.Add(P(0f, lb, 0f)); ends.v.Add(P(la, lb, 0f)); ends.v.Add(P(la, lb, high)); ends.v.Add(P(0f, lb, high));
                    ends.uv.Add(Vector2.zero); ends.uv.Add(new Vector2(la, 0f)); ends.uv.Add(new Vector2(la, high)); ends.uv.Add(new Vector2(0f, high));
                    if (side == 0) { ends.t.Add(n); ends.t.Add(n + 1); ends.t.Add(n + 2); ends.t.Add(n); ends.t.Add(n + 2); ends.t.Add(n + 3); }
                    else { ends.t.Add(n); ends.t.Add(n + 2); ends.t.Add(n + 1); ends.t.Add(n); ends.t.Add(n + 3); ends.t.Add(n + 2); }
                }
                return;
            }
            float rise = lb * 0.5f * Pitch;
            float inset = style == RoofStyle.Hipped ? Mathf.Min(lb * 0.5f, la * 0.5f) : 0f;
            Vector3 r0 = P(inset, lb * 0.5f, rise), r1 = P(la - inset, lb * 0.5f, rise);
            Slope(tiles, P(-o, -o, -drop), P(la + o, -o, -drop), r1, r0, la);
            Slope(tiles, P(la + o, lb + o, -drop), P(-o, lb + o, -drop), r0, r1, la);
            if (style == RoofStyle.Hipped)
            {
                Slope(tiles, P(-o, lb + o, -drop), P(-o, -o, -drop), r0, r0, lb);
                Slope(tiles, P(la + o, -o, -drop), P(la + o, lb + o, -drop), r1, r1, lb);
            }
            else
            {
                Tri(ends, P(0f, 0f, 0f), P(0f, lb, 0f), P(0f, lb * 0.5f, rise));
                Tri(ends, P(la, lb, 0f), P(la, 0f, 0f), P(la, lb * 0.5f, rise));
            }
        }

        /// <summary>A sloped quad a-b-c-d (eaves a→b, then up to c, d): the top faces up, with an underside.</summary>
        private static void Slope((List<Vector3> v, List<Vector2> uv, List<int> t) m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float length)
        {
            int n = m.v.Count;
            m.v.Add(a); m.v.Add(b); m.v.Add(c); m.v.Add(d);
            float up = Vector3.Distance((a + b) * 0.5f, (c + d) * 0.5f);
            m.uv.Add(new Vector2(0f, 0f)); m.uv.Add(new Vector2(length, 0f)); m.uv.Add(new Vector2(length, up)); m.uv.Add(new Vector2(0f, up));
            Vector3 normal = Vector3.Cross(b - a, d - a);
            if (normal.y < 0f) normal = -normal;
            AddFacing(m.t, m.v, n, normal);
            int u = m.v.Count;
            m.v.Add(a); m.v.Add(b); m.v.Add(c); m.v.Add(d);
            m.uv.Add(Vector2.zero); m.uv.Add(Vector2.zero); m.uv.Add(Vector2.zero); m.uv.Add(Vector2.zero);
            AddFacing(m.t, m.v, u, -normal);
        }

        private static void Tri((List<Vector3> v, List<Vector2> uv, List<int> t) m, Vector3 a, Vector3 b, Vector3 c)
        {
            // Both faces, each with its own vertices (shared ones average to a zero normal: NaN shading, glowing bloom).
            for (int side = 0; side < 2; side++)
            {
                int n = m.v.Count;
                m.v.Add(a); m.v.Add(b); m.v.Add(c);
                m.uv.Add(new Vector2(0f, a.y)); m.uv.Add(new Vector2(Vector3.Distance(a, b), b.y)); m.uv.Add(new Vector2(Vector3.Distance(a, b) * 0.5f, c.y));
                if (side == 0) { m.t.Add(n); m.t.Add(n + 1); m.t.Add(n + 2); }
                else { m.t.Add(n); m.t.Add(n + 2); m.t.Add(n + 1); }
            }
        }

        // (UpperFloor builds the deck itself: grid access for it.)
        public Vector2 GridMin => gridMin;
        public int GridWidth => _w;
        public int GridHeight => _h;
        /// <summary>Is there a wall on this storey along a cell edge? (Horizontal: the line below row j; else left of column i.)</summary>
        public bool WallOnEdge(int level, bool alongX, int i, int j)
        {
            var s = _storeys[level];
            return alongX ? i >= 0 && i < _w && j >= 0 && j <= _h && s.HBlock[i + j * _w]
                          : i >= 0 && i <= _w && j >= 0 && j < _h && s.VBlock[i + j * (_w + 1)];
        }

        public bool DeckAt(int i, int j) => i >= 0 && j >= 0 && i < _w && j < _h && DeckCell(i, j);

        private void Update()
        {
            // Walls move on clients without any event, so just keep an eye on where they all are.
            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 0.25f;
            int signature = WallSignature();
            if (signature == _signature) return;
            _signature = signature;
            Rebuild();
        }

        private static int WallSignature()
        {
            unchecked
            {
                int hash = 17 + (UpperFloor.Open ? 7919 : 0);
                foreach (var p in Placeable.All)
                {
                    if (p == null || !p.IsSpawned || p.IsDecor || !FurnitureCatalog.EnclosesRoom(p.Furniture)) continue;
                    Vector3 pos = p.transform.position;
                    int h = Mathf.RoundToInt(pos.x * 4f) * 73856093 ^ Mathf.RoundToInt(pos.z * 4f) * 19349663 ^ Mathf.RoundToInt(p.transform.eulerAngles.y) * 83492791
                            ^ UpperFloor.LevelOf(pos) * 1500450271;
                    hash += h; // order doesn't matter
                }
                foreach (var s in Staircase.All) if (s != null) hash += Mathf.RoundToInt(s.transform.position.x * 4f) * 3 + Mathf.RoundToInt(s.transform.position.z * 4f) * 7;
                return hash;
            }
        }

        // ---------------------------------------------------------------- working out the rooms

        private void Rebuild()
        {
            bool changed = false;
            for (int level = 0; level < _storeys.Length; level++) changed |= RebuildStorey(level);
            for (int level = 0; level < _storeys.Length; level++) BuildVisuals(level); // lights re-laid even if only inner walls moved
            BuildRoofs();
            Rebuilt?.Invoke();
            if (!changed) return;
            Changed?.Invoke();
            Placeable.RaiseSeatsChanged(); // seats in new rooms become usable (or stop being)
        }

        private bool RebuildStorey(int level)
        {
            var s = _storeys[level];
            Array.Clear(s.HBlock, 0, s.HBlock.Length);
            Array.Clear(s.VBlock, 0, s.VBlock.Length);
            if (level == 0) foreach (var line in fixedWalls) BlockLine(s, new Vector2(line.x, line.y), new Vector2(line.z, line.w));
            foreach (var p in Placeable.All)
            {
                if (p == null || !p.IsSpawned || p.IsDecor || !FurnitureCatalog.EnclosesRoom(p.Furniture) || UpperFloor.LevelOf(p.transform.position) != level) continue;
                Vector3 c = p.transform.position;
                Vector3 along = p.transform.right * 0.5f; // wall pieces run along their local X, 1 m long
                BlockLine(s, new Vector2(c.x - along.x, c.z - along.z), new Vector2(c.x + along.x, c.z + along.z));
            }

            // Flood in from the edge of the grid (and, upstairs, from everywhere off the deck): whatever the outside
            // air can't reach is closed in.
            Array.Clear(_reached, 0, _reached.Length);
            int head = 0, tail = 0;
            for (int i = 0; i < _w; i++) { Seed(i, 0, ref tail); Seed(i, _h - 1, ref tail); }
            for (int j = 0; j < _h; j++) { Seed(0, j, ref tail); Seed(_w - 1, j, ref tail); }
            if (level == 1)
                for (int j = 0; j < _h; j++)
                    for (int i = 0; i < _w; i++)
                        if (!DeckCell(i, j)) Seed(i, j, ref tail);
            while (head < tail)
            {
                int cell = _queue[head++];
                int i = cell % _w, j = cell / _w;
                if (i > 0 && !s.VBlock[i + j * (_w + 1)]) Seed(i - 1, j, ref tail);
                if (i < _w - 1 && !s.VBlock[i + 1 + j * (_w + 1)]) Seed(i + 1, j, ref tail);
                if (j > 0 && !s.HBlock[i + j * _w]) Seed(i, j - 1, ref tail);
                if (j < _h - 1 && !s.HBlock[i + (j + 1) * _w]) Seed(i, j + 1, ref tail);
            }

            bool changed = false;
            for (int j = 0; j < _h; j++)
                for (int i = 0; i < _w; i++)
                {
                    Vector3 c = CellCentre(i, j);
                    bool built = !_reached[i + j * _w] && (level == 0 ? PubZones.OnLand(c) && !PubZones.InFixedBuilding(c) : DeckCell(i, j));
                    if (s.Built[i + j * _w] != built) { s.Built[i + j * _w] = built; changed = true; }
                }
            return changed;
        }

        private void Seed(int i, int j, ref int tail)
        {
            int cell = i + j * _w;
            if (_reached[cell]) return;
            _reached[cell] = true;
            _queue[tail++] = cell;
        }

        private Vector3 CellCentre(int i, int j) => new(gridMin.x + (i + 0.5f) * Cell, 1f, gridMin.y + (j + 0.5f) * Cell);

        /// <summary>Mark the cell edges along a straight (X or Z) wall line as blocked.</summary>
        private void BlockLine(Storey s, Vector2 a, Vector2 b)
        {
            if (Mathf.Abs(a.y - b.y) < 0.05f)
            {
                // Runs along X at z = a.y: blocks moving between row j-1 and row j.
                int j = Mathf.RoundToInt((a.y - gridMin.y) / Cell);
                if (j < 0 || j > _h) return;
                int i0 = Mathf.RoundToInt((Mathf.Min(a.x, b.x) - gridMin.x) / Cell), i1 = Mathf.RoundToInt((Mathf.Max(a.x, b.x) - gridMin.x) / Cell);
                for (int i = Mathf.Max(0, i0); i < Mathf.Min(_w, i1); i++) s.HBlock[i + j * _w] = true;
            }
            else if (Mathf.Abs(a.x - b.x) < 0.05f)
            {
                int i = Mathf.RoundToInt((a.x - gridMin.x) / Cell);
                if (i < 0 || i > _w) return;
                int j0 = Mathf.RoundToInt((Mathf.Min(a.y, b.y) - gridMin.y) / Cell), j1 = Mathf.RoundToInt((Mathf.Max(a.y, b.y) - gridMin.y) / Cell);
                for (int j = Mathf.Max(0, j0); j < Mathf.Min(_h, j1); j++) s.VBlock[i + j * (_w + 1)] = true;
            }
            // Walls at odd angles (free placement) don't close rooms.
        }

        // ---------------------------------------------------------------- floor, ceiling, roof, lights

        /// <summary>Every renderer upstairs (build mode hides them while you work on the ground floor).</summary>
        public void CollectUpstairsRenderers(List<Renderer> into)
        {
            var s = _storeys[1];
            foreach (var go in new[] { s.Floor, s.Roof, s.Parapet })
                if (go != null && go.TryGetComponent(out Renderer r)) into.Add(r);
        }

        private void BuildVisuals(int level)
        {
            var s = _storeys[level];
            float baseY = level * StoreyHeight;
            if (s.Floor == null)
            {
                s.Floor = MakeSurface($"BuiltRooms{level}_Floor", floorMaterial, gameObject.layer);
                s.Ceiling = MakeSurface($"BuiltRooms{level}_Ceiling", ceilingMaterial, ceilingLayer);
                s.Roof = MakeSurface($"BuiltRooms{level}_Roof", roofMaterial != null ? roofMaterial : ceilingMaterial, ceilingLayer);
                s.Parapet = MakeSurface($"BuiltRooms{level}_Parapet", parapetMaterial != null ? parapetMaterial : ceilingMaterial, ceilingLayer);
            }
            // Once the first floor's open, the ground floor's roofs are the deck (UpperFloor draws its parapet).
            bool deckAbove = level == 0 && UpperFloor.Open;
            var roofVerts = new List<Vector3>();
            var roofUvs = new List<Vector2>();
            var roofTris = new List<int>();
            var wallVerts = new List<Vector3>();
            var wallUvs = new List<Vector2>();
            var wallTris = new List<int>();
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            var ceilVerts = new List<Vector3>();
            var ceilUvs = new List<Vector2>();
            var ceilTris = new List<int>();
            for (int j = 0; j < _h; j++)
                for (int i = 0; i < _w; i++)
                {
                    if (!Built(level, i, j)) continue;
                    float x0 = gridMin.x + i * Cell, z0 = gridMin.y + j * Cell, x1 = x0 + Cell, z1 = z0 + Cell;
                    bool well = deckAbove && Staircase.InStairwell(CellCentre(i, j));
                    // (Upstairs the stairs come up through here: no floor, but the room's ceiling stays.)
                    if (!(level > 0 && Staircase.InStairwell(CellCentre(i, j)))) Quad(verts, uvs, tris, x0, z0, x1, z1, baseY + 0.012f, up: true);
                    if (well) continue; // the stairs go up through here
                    Quad(ceilVerts, ceilUvs, ceilTris, x0, z0, x1, z1, baseY + ceilingHeight, up: false);  // seen from inside
                    // (Roofs are one layer over everything: see BuildRoofs.)
                }
            SetMesh(s.Floor, verts, uvs, tris);
            SetMesh(s.Ceiling, ceilVerts, ceilUvs, ceilTris);
            SetMesh(s.Roof, roofVerts, roofUvs, roofTris);
            SetMesh(s.Parapet, wallVerts, wallUvs, wallTris);
            BuildLights(level);
        }

        private const float RoofLift = 0.1f, ParapetHeight = 0.45f, ParapetThick = 0.16f;

        private bool Built(int level, int i, int j) => i >= 0 && j >= 0 && i < _w && j < _h && _storeys[level].Built[i + j * _w];

        /// <summary>One cell's length of parapet along an outside edge (a to b), outer face pointing <paramref name="outward"/>.</summary>
        private void Parapet(List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 a, Vector3 b, Vector3 outward, float baseY)
        {
            float top = baseY + ceilingHeight;
            float y0 = top - 0.05f, y1 = top + RoofLift + ParapetHeight;
            Vector3 o = outward * (ParapetThick * 0.5f), inn = -o;
            Face(v, uv, t, a + o, b + o, y0, y1, outward);           // outside
            Face(v, uv, t, b + inn, a + inn, top + RoofLift, y1, -outward); // roof side
            // Coping on top.
            int n = v.Count;
            v.Add(new Vector3(a.x + inn.x, y1, a.z + inn.z)); v.Add(new Vector3(a.x + o.x, y1, a.z + o.z));
            v.Add(new Vector3(b.x + o.x, y1, b.z + o.z)); v.Add(new Vector3(b.x + inn.x, y1, b.z + inn.z));
            uv.Add(new Vector2(0f, 0f)); uv.Add(new Vector2(0f, 0.2f)); uv.Add(new Vector2(Cell, 0.2f)); uv.Add(new Vector2(Cell, 0f));
            AddFacing(t, v, n, Vector3.up);
        }

        private static void Face(List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 a, Vector3 b, float y0, float y1, Vector3 normal)
        {
            int n = v.Count;
            v.Add(new Vector3(a.x, y0, a.z)); v.Add(new Vector3(a.x, y1, a.z)); v.Add(new Vector3(b.x, y1, b.z)); v.Add(new Vector3(b.x, y0, b.z));
            float len = Vector3.Distance(new Vector3(a.x, 0f, a.z), new Vector3(b.x, 0f, b.z));
            uv.Add(new Vector2(0f, y0)); uv.Add(new Vector2(0f, y1)); uv.Add(new Vector2(len, y1)); uv.Add(new Vector2(len, y0));
            AddFacing(t, v, n, normal);
        }

        /// <summary>Two triangles for the quad v[n..n+3], wound so they face <paramref name="normal"/>.</summary>
        private static void AddFacing(List<int> t, List<Vector3> v, int n, Vector3 normal)
        {
            Vector3 cross = Vector3.Cross(v[n + 1] - v[n], v[n + 2] - v[n]);
            if (Vector3.Dot(cross, normal) >= 0f) { t.Add(n); t.Add(n + 1); t.Add(n + 2); t.Add(n); t.Add(n + 2); t.Add(n + 3); }
            else { t.Add(n); t.Add(n + 2); t.Add(n + 1); t.Add(n); t.Add(n + 3); t.Add(n + 2); }
        }

        private GameObject MakeSurface(string name, Material material, int layer)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.layer = layer;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            go.GetComponent<MeshFilter>().sharedMesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            return go;
        }

        private static void Quad(List<Vector3> v, List<Vector2> uv, List<int> t, float x0, float z0, float x1, float z1, float y, bool up)
        {
            int n = v.Count;
            v.Add(new Vector3(x0, y, z0)); v.Add(new Vector3(x0, y, z1)); v.Add(new Vector3(x1, y, z1)); v.Add(new Vector3(x1, y, z0));
            uv.Add(new Vector2(x0, z0)); uv.Add(new Vector2(x0, z1)); uv.Add(new Vector2(x1, z1)); uv.Add(new Vector2(x1, z0));
            if (up) { t.Add(n); t.Add(n + 1); t.Add(n + 2); t.Add(n); t.Add(n + 2); t.Add(n + 3); }
            else { t.Add(n); t.Add(n + 2); t.Add(n + 1); t.Add(n); t.Add(n + 3); t.Add(n + 2); }
        }

        private static void SetMesh(GameObject go, List<Vector3> v, List<Vector2> uv, List<int> t)
        {
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            mesh.Clear();
            mesh.SetVertices(v);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        /// <summary>A warm ceiling light in every built room (more in big ones).</summary>
        private void BuildLights(int level)
        {
            var s = _storeys[level];
            foreach (var l in s.Lights) if (l != null) Destroy(l);
            s.Lights.Clear();

            var seen = new bool[_w * _h];
            var region = new List<int>();
            for (int start = 0; start < s.Built.Length; start++)
            {
                if (!s.Built[start] || seen[start]) continue;
                region.Clear();
                region.Add(start);
                seen[start] = true;
                for (int k = 0; k < region.Count; k++)
                {
                    int cell = region[k], i = cell % _w, j = cell / _w;
                    void Visit(int ni, int nj, bool blocked)
                    {
                        if (ni < 0 || nj < 0 || ni >= _w || nj >= _h || blocked) return;
                        int n = ni + nj * _w;
                        if (!s.Built[n] || seen[n]) return;
                        seen[n] = true;
                        region.Add(n);
                    }
                    Visit(i - 1, j, s.VBlock[i + j * (_w + 1)]);
                    Visit(i + 1, j, i + 1 <= _w && s.VBlock[i + 1 + j * (_w + 1)]);
                    Visit(i, j - 1, s.HBlock[i + j * _w]);
                    Visit(i, j + 1, s.HBlock[i + (j + 1) * _w]);
                }

                // Roughly one light per 20 m², spread through the room.
                float area = region.Count * Cell * Cell;
                int count = Mathf.Clamp(Mathf.CeilToInt(area / 20f), 1, 6);
                for (int n = 0; n < count; n++)
                {
                    int cell = region[(int)((n + 0.5f) / count * region.Count)];
                    var c = CellCentre(cell % _w, cell / _w);
                    var go = new GameObject($"BuiltRoom{level}_Light");
                    go.transform.SetParent(transform, false);
                    go.transform.position = new Vector3(c.x, level * StoreyHeight + ceilingHeight - 0.2f, c.z);
                    var light = go.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.color = new Color(1f, 0.82f, 0.6f);
                    light.intensity = 2.2f;
                    light.range = Mathf.Clamp(Mathf.Sqrt(area / count) * 1.6f, 4f, 9f);
                    light.shadows = LightShadows.None;
                    light.enabled = Interaction.LightSwitch.PubLightsOn;
                    s.Lights.Add(go);
                }
            }
        }
    }
}
