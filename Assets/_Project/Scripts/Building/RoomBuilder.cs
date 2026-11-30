using System;
using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// Turns walls built on your land into rooms. Any area of land fully closed in by walls (doorways and
    /// windows count; half walls don't), whether by your own walls alone or against the building's,
    /// becomes a room: it gets a floor, a ceiling and a light, and counts as indoors (customer area by
    /// default). Every client works this out locally from the placed walls, so nothing extra is networked.
    /// </summary>
    public class RoomBuilder : MonoBehaviour
    {
        public static RoomBuilder Instance { get; private set; }

        /// <summary>Raised whenever the set of built rooms changes.</summary>
        public static event Action Changed;

        public const float Cell = 0.5f;

        [SerializeField, Tooltip("South-west corner of the grid (x, z); must sit on a half-metre line.")] private Vector2 gridMin = new(-12f, -9f);
        [SerializeField, Tooltip("North-east corner of the grid (x, z).")] private Vector2 gridMax = new(18f, 16f);
        [SerializeField, Tooltip("The building's own outside walls next to the land, as (x0, z0, x1, z1) lines.")] private Vector4[] fixedWalls = Array.Empty<Vector4>();
        [SerializeField] private Material floorMaterial;
        [SerializeField] private Material ceilingMaterial;
        [SerializeField, Tooltip("The flat roof over built rooms (seen from outside): felt / lead grey.")] private Material roofMaterial;
        [SerializeField, Tooltip("The parapet wall round the edge of a built room's roof.")] private Material parapetMaterial;
        [SerializeField] private float ceilingHeight = 3.15f;
        [SerializeField, Tooltip("Layer for the ceilings (hidden from the build-mode camera).")] private int ceilingLayer = 10;

        private int _w, _h;
        private bool[] _built;          // per cell: inside a room you've built
        private bool[] _hBlock;         // wall along X on the line below row j: index i + j * _w   (j = 0.._h)
        private bool[] _vBlock;         // wall along Z on the line left of column i: index i + j * (_w + 1)
        private int[] _queue;
        private bool[] _reached;
        private int _signature = int.MinValue;
        private float _nextCheck;
        private GameObject _floor, _ceiling;
        private readonly List<GameObject> _lights = new();

        private void Awake()
        {
            Instance = this;
            Interaction.LightSwitch.Toggled += OnLightsToggled;
            _w = Mathf.RoundToInt((gridMax.x - gridMin.x) / Cell);
            _h = Mathf.RoundToInt((gridMax.y - gridMin.y) / Cell);
            _built = new bool[_w * _h];
            _reached = new bool[_w * _h];
            _queue = new int[_w * _h];
            _hBlock = new bool[_w * (_h + 1)];
            _vBlock = new bool[(_w + 1) * _h];
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Interaction.LightSwitch.Toggled -= OnLightsToggled;
        }

        /// <summary>Built rooms' lights follow the pub's main light switch.</summary>
        private void OnLightsToggled(bool on)
        {
            foreach (var go in _lights)
                if (go != null && go.TryGetComponent(out Light l)) l.enabled = on;
        }

        /// <summary>Have you built any rooms on your land yet?</summary>
        public static bool AnyRoom()
        {
            var r = Instance;
            if (r == null || r._built == null) return false;
            foreach (bool b in r._built) if (b) return true;
            return false;
        }

        /// <summary>Is this point inside a room built on the land?</summary>
        public static bool IsBuilt(Vector3 p)
        {
            var r = Instance;
            if (r == null || r._built == null || p.y > 2.7f) return false; // rooms on the land are one storey
            int i = Mathf.FloorToInt((p.x - r.gridMin.x) / Cell), j = Mathf.FloorToInt((p.z - r.gridMin.y) / Cell);
            if (i < 0 || j < 0 || i >= r._w || j >= r._h) return false;
            return r._built[i + j * r._w];
        }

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
                int hash = 17;
                foreach (var p in Placeable.All)
                {
                    if (p == null || !p.IsSpawned || p.IsDecor || !FurnitureCatalog.EnclosesRoom(p.Furniture) || p.transform.position.y > 2.7f) continue;
                    Vector3 pos = p.transform.position;
                    int h = Mathf.RoundToInt(pos.x * 4f) * 73856093 ^ Mathf.RoundToInt(pos.z * 4f) * 19349663 ^ Mathf.RoundToInt(p.transform.eulerAngles.y) * 83492791;
                    hash += h; // order doesn't matter
                }
                return hash;
            }
        }

        // ---------------------------------------------------------------- working out the rooms

        private void Rebuild()
        {
            Array.Clear(_hBlock, 0, _hBlock.Length);
            Array.Clear(_vBlock, 0, _vBlock.Length);
            foreach (var line in fixedWalls) BlockLine(new Vector2(line.x, line.y), new Vector2(line.z, line.w));
            foreach (var p in Placeable.All)
            {
                if (p == null || !p.IsSpawned || p.IsDecor || !FurnitureCatalog.EnclosesRoom(p.Furniture) || p.transform.position.y > 2.7f) continue;
                Vector3 c = p.transform.position;
                Vector3 along = p.transform.right * 0.5f; // wall pieces run along their local X, 1 m long
                BlockLine(new Vector2(c.x - along.x, c.z - along.z), new Vector2(c.x + along.x, c.z + along.z));
            }

            // Flood in from the edge of the grid: whatever the outside air can't reach is closed in.
            Array.Clear(_reached, 0, _reached.Length);
            int head = 0, tail = 0;
            for (int i = 0; i < _w; i++) { Seed(i, 0, ref tail); Seed(i, _h - 1, ref tail); }
            for (int j = 0; j < _h; j++) { Seed(0, j, ref tail); Seed(_w - 1, j, ref tail); }
            while (head < tail)
            {
                int cell = _queue[head++];
                int i = cell % _w, j = cell / _w;
                if (i > 0 && !_vBlock[i + j * (_w + 1)]) Seed(i - 1, j, ref tail);
                if (i < _w - 1 && !_vBlock[i + 1 + j * (_w + 1)]) Seed(i + 1, j, ref tail);
                if (j > 0 && !_hBlock[i + j * _w]) Seed(i, j - 1, ref tail);
                if (j < _h - 1 && !_hBlock[i + (j + 1) * _w]) Seed(i, j + 1, ref tail);
            }

            bool changed = false;
            for (int j = 0; j < _h; j++)
                for (int i = 0; i < _w; i++)
                {
                    Vector3 c = CellCentre(i, j);
                    bool built = !_reached[i + j * _w] && PubZones.OnLand(c) && !PubZones.InFixedBuilding(c);
                    if (_built[i + j * _w] != built) { _built[i + j * _w] = built; changed = true; }
                }
            BuildVisuals(); // lights get re-laid even if only the walls inside a room moved
            if (!changed) return;
            Changed?.Invoke();
            Placeable.RaiseSeatsChanged(); // seats in new rooms become usable (or stop being)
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
        private void BlockLine(Vector2 a, Vector2 b)
        {
            if (Mathf.Abs(a.y - b.y) < 0.05f)
            {
                // Runs along X at z = a.y: blocks moving between row j-1 and row j.
                int j = Mathf.RoundToInt((a.y - gridMin.y) / Cell);
                if (j < 0 || j > _h) return;
                int i0 = Mathf.RoundToInt((Mathf.Min(a.x, b.x) - gridMin.x) / Cell), i1 = Mathf.RoundToInt((Mathf.Max(a.x, b.x) - gridMin.x) / Cell);
                for (int i = Mathf.Max(0, i0); i < Mathf.Min(_w, i1); i++) _hBlock[i + j * _w] = true;
            }
            else if (Mathf.Abs(a.x - b.x) < 0.05f)
            {
                int i = Mathf.RoundToInt((a.x - gridMin.x) / Cell);
                if (i < 0 || i > _w) return;
                int j0 = Mathf.RoundToInt((Mathf.Min(a.y, b.y) - gridMin.y) / Cell), j1 = Mathf.RoundToInt((Mathf.Max(a.y, b.y) - gridMin.y) / Cell);
                for (int j = Mathf.Max(0, j0); j < Mathf.Min(_h, j1); j++) _vBlock[i + j * (_w + 1)] = true;
            }
            // Walls at odd angles (free placement) don't close rooms.
        }

        // ---------------------------------------------------------------- floor, ceiling, lights

        private void BuildVisuals()
        {
            if (_floor == null)
            {
                _floor = MakeSurface("BuiltRooms_Floor", floorMaterial, gameObject.layer);
                _ceiling = MakeSurface("BuiltRooms_Ceiling", ceilingMaterial, ceilingLayer);
                _roof = MakeSurface("BuiltRooms_Roof", roofMaterial != null ? roofMaterial : ceilingMaterial, ceilingLayer);
                _parapet = MakeSurface("BuiltRooms_Parapet", parapetMaterial != null ? parapetMaterial : ceilingMaterial, ceilingLayer);
            }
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
                    if (!_built[i + j * _w]) continue;
                    float x0 = gridMin.x + i * Cell, z0 = gridMin.y + j * Cell, x1 = x0 + Cell, z1 = z0 + Cell;
                    Quad(verts, uvs, tris, x0, z0, x1, z1, 0.012f, up: true);
                    Quad(ceilVerts, ceilUvs, ceilTris, x0, z0, x1, z1, ceilingHeight, up: false);  // seen from inside
                    // A flat roof over every built room, whatever its shape (like a pub's flat-roofed extension),
                    // with a brick parapet and coping along every outside edge.
                    Quad(roofVerts, roofUvs, roofTris, x0, z0, x1, z1, ceilingHeight + RoofLift, up: true);
                    if (!Built(i - 1, j)) Parapet(wallVerts, wallUvs, wallTris, new Vector3(x0, 0f, z0), new Vector3(x0, 0f, z1), Vector3.left);
                    if (!Built(i + 1, j)) Parapet(wallVerts, wallUvs, wallTris, new Vector3(x1, 0f, z1), new Vector3(x1, 0f, z0), Vector3.right);
                    if (!Built(i, j - 1)) Parapet(wallVerts, wallUvs, wallTris, new Vector3(x1, 0f, z0), new Vector3(x0, 0f, z0), Vector3.back);
                    if (!Built(i, j + 1)) Parapet(wallVerts, wallUvs, wallTris, new Vector3(x0, 0f, z1), new Vector3(x1, 0f, z1), Vector3.forward);
                }
            SetMesh(_floor, verts, uvs, tris);
            SetMesh(_ceiling, ceilVerts, ceilUvs, ceilTris);
            SetMesh(_roof, roofVerts, roofUvs, roofTris);
            SetMesh(_parapet, wallVerts, wallUvs, wallTris);
            BuildLights();
        }

        private GameObject _roof, _parapet;
        private const float RoofLift = 0.1f, ParapetHeight = 0.45f, ParapetThick = 0.16f;

        private bool Built(int i, int j) => i >= 0 && j >= 0 && i < _w && j < _h && _built[i + j * _w];

        /// <summary>One cell's length of parapet along an outside edge (a to b), outer face pointing <paramref name="outward"/>.</summary>
        private void Parapet(List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 a, Vector3 b, Vector3 outward)
        {
            float y0 = ceilingHeight - 0.05f, y1 = ceilingHeight + RoofLift + ParapetHeight;
            Vector3 o = outward * (ParapetThick * 0.5f), inn = -o;
            Face(v, uv, t, a + o, b + o, y0, y1, outward);           // outside
            Face(v, uv, t, b + inn, a + inn, ceilingHeight + RoofLift, y1, -outward); // roof side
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
        private void BuildLights()
        {
            foreach (var l in _lights) if (l != null) Destroy(l);
            _lights.Clear();

            var seen = new bool[_w * _h];
            var region = new List<int>();
            for (int start = 0; start < _built.Length; start++)
            {
                if (!_built[start] || seen[start]) continue;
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
                        if (!_built[n] || seen[n]) return;
                        seen[n] = true;
                        region.Add(n);
                    }
                    Visit(i - 1, j, _vBlock[i + j * (_w + 1)]);
                    Visit(i + 1, j, i + 1 <= _w && _vBlock[i + 1 + j * (_w + 1)]);
                    Visit(i, j - 1, _hBlock[i + j * _w]);
                    Visit(i, j + 1, _hBlock[i + (j + 1) * _w]);
                }

                // Roughly one light per 20 m², spread through the room.
                float area = region.Count * Cell * Cell;
                int count = Mathf.Clamp(Mathf.CeilToInt(area / 20f), 1, 6);
                for (int n = 0; n < count; n++)
                {
                    int cell = region[(int)((n + 0.5f) / count * region.Count)];
                    var c = CellCentre(cell % _w, cell / _w);
                    var go = new GameObject("BuiltRoom_Light");
                    go.transform.SetParent(transform, false);
                    go.transform.position = new Vector3(c.x, ceilingHeight - 0.2f, c.z);
                    var light = go.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.color = new Color(1f, 0.82f, 0.6f);
                    light.intensity = 2.2f;
                    light.range = Mathf.Clamp(Mathf.Sqrt(area / count) * 1.6f, 4f, 9f);
                    light.shadows = LightShadows.None;
                    light.enabled = Interaction.LightSwitch.PubLightsOn;
                    _lights.Add(go);
                }
            }
        }
    }
}
