using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// The first floor's deck (GDD M28), once the First floor upgrade is bought: the flat, walkable roof over the
    /// original building and over every room you've built on the land. Rebuilt at runtime from RoomBuilder's
    /// half-metre grid: felt on top (with colliders), the building's ceiling underneath, a brick parapet round the
    /// open edges, and a stairwell cut for every staircase. Walls you build up here make rooms (RoomBuilder level 1);
    /// the rest is an open roof terrace. Shown by an ExpansionArea (the pitched roof and old ceiling show until then).
    /// </summary>
    public class UpperFloor : MonoBehaviour
    {
        /// <summary>Height of the first floor's surface (the ground floor's walls are 3.2 m, plus the joists).</summary>
        public const float Height = 3.3f;
        private const float Thickness = 0.1f, ParapetHeight = 0.95f, ParapetThick = 0.18f;

        public static UpperFloor Instance { get; private set; }

        /// <summary>Is the first floor open (bought)?</summary>
        public static bool Open => Instance != null && Instance.isActiveAndEnabled;

        [SerializeField, Tooltip("The original building's footprint (x0, z0) .. (x1, z1).")] private Vector2 min = new(-9f, -6f);
        [SerializeField] private Vector2 max = new(-1f, 9f);
        [SerializeField, Tooltip("The deck surface (roof felt).")] private Material floorMaterial;
        [SerializeField, Tooltip("The building's ceiling underneath.")] private Material ceilingMaterial;
        [SerializeField, Tooltip("The parapet round the deck's open edges.")] private Material parapetMaterial;
        [SerializeField, Tooltip("The ceiling goes on the layer the build camera hides.")] private int ceilingLayer = 10;

        private MeshFilter _top, _bottom, _parapet;
        private Transform _colliders;

        /// <summary>Over the original building's footprint?</summary>
        public static bool OverBuilding(Vector3 p) => Instance != null
            && p.x > Instance.min.x && p.x < Instance.max.x && p.z > Instance.min.y && p.z < Instance.max.y;

        /// <summary>Which floor a point is on (0 = ground, 1 = first).</summary>
        public static int LevelOf(Vector3 p) => p.y > Height - 0.6f ? 1 : 0;

        private void OnEnable()
        {
            Instance = this;
            Staircase.Changed += Rebuild;
            RoomBuilder.Changed += Rebuild;
            RoomBuilder.Rebuilt += Rebuild;
            Rebuild();
        }

        private void OnDisable()
        {
            Staircase.Changed -= Rebuild;
            RoomBuilder.Changed -= Rebuild;
            RoomBuilder.Rebuilt -= Rebuild;
            if (Instance == this) Instance = null;
        }

        /// <summary>Every renderer that belongs to the deck (for build mode's floor switch).</summary>
        public void CollectRenderers(List<Renderer> into)
        {
            if (_top != null) into.Add(_top.GetComponent<Renderer>());
            if (_parapet != null) into.Add(_parapet.GetComponent<Renderer>());
            RoomBuilder.Instance?.CollectUpstairsRenderers(into);
        }

        private bool _builtOnce;

        // (RoomBuilder may wake after us: build as soon as it's there.)
        private void Update()
        {
            if (!_builtOnce && RoomBuilder.Instance != null) Rebuild();
        }

        public void Rebuild()
        {
            var rooms = RoomBuilder.Instance;
            if (rooms == null) return;
            _builtOnce = true;
            if (_top == null)
            {
                _top = MakeMesh("Deck", floorMaterial, gameObject.layer);
                _bottom = MakeMesh("Ceiling", ceilingMaterial, ceilingLayer);
                _parapet = MakeMesh("Parapet", parapetMaterial != null ? parapetMaterial : floorMaterial, gameObject.layer);
                _colliders = new GameObject("Colliders").transform;
                _colliders.SetParent(transform, false);
            }
            float cell = RoomBuilder.Cell;
            Vector2 g = rooms.GridMin;
            int w = rooms.GridWidth, h = rooms.GridHeight;
            var deck = new bool[w * h];
            var solid = new bool[w * h];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    if (!rooms.DeckAt(i, j)) continue;
                    deck[i + j * w] = true;
                    var c = new Vector3(g.x + (i + 0.5f) * cell, 0f, g.y + (j + 0.5f) * cell);
                    solid[i + j * w] = !Staircase.InStairwell(c);
                }

            var top = new MeshData();
            var bottom = new MeshData();
            var wall = new MeshData();
            for (int k = _colliders.childCount - 1; k >= 0; k--) Destroy(_colliders.GetChild(k).gameObject);
            for (int j = 0; j < h; j++)
            {
                for (int i = 0; i < w; i++)
                {
                    if (!deck[i + j * w]) continue;
                    float x0 = g.x + i * cell, z0 = g.y + j * cell, x1 = x0 + cell, z1 = z0 + cell;
                    if (solid[i + j * w])
                    {
                        top.Quad(x0, z0, x1, z1, Height, true);
                        if (OverBuilding(new Vector3(x0 + cell * 0.5f, 0f, z0 + cell * 0.5f))) bottom.Quad(x0, z0, x1, z1, Height - Thickness, false);
                    }
                    // A parapet along every edge that drops off the deck (not round stairwells).
                    bool Off(int ni, int nj) => ni < 0 || nj < 0 || ni >= w || nj >= h || !deck[ni + nj * w];
                    // (No parapet where you've built a wall upstairs along the edge.)
                    if (Off(i - 1, j) && !rooms.WallOnEdge(1, false, i, j)) Parapet(wall, new Vector3(x0, 0f, z0), new Vector3(x0, 0f, z1), Vector3.left);
                    if (Off(i + 1, j) && !rooms.WallOnEdge(1, false, i + 1, j)) Parapet(wall, new Vector3(x1, 0f, z1), new Vector3(x1, 0f, z0), Vector3.right);
                    if (Off(i, j - 1) && !rooms.WallOnEdge(1, true, i, j)) Parapet(wall, new Vector3(x1, 0f, z0), new Vector3(x0, 0f, z0), Vector3.back);
                    if (Off(i, j + 1) && !rooms.WallOnEdge(1, true, i, j + 1)) Parapet(wall, new Vector3(x0, 0f, z1), new Vector3(x1, 0f, z1), Vector3.forward);
                }
                // Floor colliders: one box per run of solid cells along the row.
                int run = 0;
                while (run < w)
                {
                    if (!solid[run + j * w]) { run++; continue; }
                    int start = run;
                    while (run < w && solid[run + j * w]) run++;
                    Box(new Vector3(g.x + (start + run) * 0.5f * cell, Height - Thickness * 0.5f, g.y + (j + 0.5f) * cell),
                        new Vector3((run - start) * cell, Thickness, cell));
                }
            }
            BuildManager.Instance?.ServerQueueNavRebuild(); // (server only: the walkable deck changed)
            top.Apply(_top.sharedMesh);
            bottom.Apply(_bottom.sharedMesh);
            wall.Apply(_parapet.sharedMesh);
        }

        private void Box(Vector3 centre, Vector3 size)
        {
            var go = new GameObject("Box");
            go.layer = gameObject.layer;
            go.transform.SetParent(_colliders, false);
            var box = go.AddComponent<BoxCollider>();
            box.center = centre;
            box.size = size;
        }

        private void Parapet(MeshData m, Vector3 a, Vector3 b, Vector3 outward)
        {
            float y0 = Height - Thickness - 0.05f, y1 = Height + ParapetHeight;
            Vector3 o = outward * ParapetThick * 0.5f;
            m.Face(a + o, b + o, y0, y1, outward);
            m.Face(b - o, a - o, Height, y1, -outward);
            m.Top(a - o, a + o, b + o, b - o, y1);
            Box((a + b) * 0.5f + Vector3.up * (Height + ParapetHeight * 0.5f),
                new Vector3(Mathf.Abs(b.x - a.x) + ParapetThick, ParapetHeight, Mathf.Abs(b.z - a.z) + ParapetThick));
        }

        private MeshFilter MakeMesh(string name, Material mat, int layer)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = layer;
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            var mf = go.GetComponent<MeshFilter>();
            mf.sharedMesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            return mf;
        }

        private sealed class MeshData
        {
            private readonly List<Vector3> _v = new();
            private readonly List<Vector2> _uv = new();
            private readonly List<int> _t = new();

            public void Quad(float x0, float z0, float x1, float z1, float y, bool up)
            {
                int n = _v.Count;
                _v.Add(new Vector3(x0, y, z0)); _v.Add(new Vector3(x0, y, z1)); _v.Add(new Vector3(x1, y, z1)); _v.Add(new Vector3(x1, y, z0));
                _uv.Add(new Vector2(x0, z0)); _uv.Add(new Vector2(x0, z1)); _uv.Add(new Vector2(x1, z1)); _uv.Add(new Vector2(x1, z0));
                Facing(n, up ? Vector3.up : Vector3.down);
            }

            public void Face(Vector3 a, Vector3 b, float y0, float y1, Vector3 normal)
            {
                int n = _v.Count;
                _v.Add(new Vector3(a.x, y0, a.z)); _v.Add(new Vector3(a.x, y1, a.z)); _v.Add(new Vector3(b.x, y1, b.z)); _v.Add(new Vector3(b.x, y0, b.z));
                float len = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
                _uv.Add(new Vector2(0f, y0)); _uv.Add(new Vector2(0f, y1)); _uv.Add(new Vector2(len, y1)); _uv.Add(new Vector2(len, y0));
                Facing(n, normal);
            }

            public void Top(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float y)
            {
                int n = _v.Count;
                _v.Add(new Vector3(a.x, y, a.z)); _v.Add(new Vector3(b.x, y, b.z)); _v.Add(new Vector3(c.x, y, c.z)); _v.Add(new Vector3(d.x, y, d.z));
                _uv.Add(Vector2.zero); _uv.Add(new Vector2(0f, 0.2f)); _uv.Add(new Vector2(0.5f, 0.2f)); _uv.Add(new Vector2(0.5f, 0f));
                Facing(n, Vector3.up);
            }

            private void Facing(int n, Vector3 normal)
            {
                Vector3 cross = Vector3.Cross(_v[n + 1] - _v[n], _v[n + 2] - _v[n]);
                if (Vector3.Dot(cross, normal) >= 0f) { _t.Add(n); _t.Add(n + 1); _t.Add(n + 2); _t.Add(n); _t.Add(n + 2); _t.Add(n + 3); }
                else { _t.Add(n); _t.Add(n + 2); _t.Add(n + 1); _t.Add(n); _t.Add(n + 3); _t.Add(n + 2); }
            }

            public void Apply(Mesh mesh)
            {
                mesh.Clear();
                mesh.SetVertices(_v);
                mesh.SetUVs(0, _uv);
                mesh.SetTriangles(_t, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
            }
        }
    }
}
