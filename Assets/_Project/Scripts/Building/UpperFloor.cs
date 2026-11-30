using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// The first floor (GDD M28): the floorboards upstairs and the ceiling underneath, over the original building.
    /// Built at runtime from half-metre cells so each staircase gets a stairwell (a hole over its upper two thirds).
    /// Part of the First Floor upgrade (an ExpansionArea shows it once bought; the old ceiling shows until then).
    /// </summary>
    public class UpperFloor : MonoBehaviour
    {
        /// <summary>Height of the first floor's surface (the ground floor's walls are 3.2 m, plus the joists).</summary>
        public const float Height = 3.3f;
        private const float Cell = 0.5f, Thickness = 0.1f;

        public static UpperFloor Instance { get; private set; }

        [SerializeField] private Vector2 min = new(-9f, -6f);
        [SerializeField] private Vector2 max = new(-1f, 9f);
        [SerializeField] private Material floorMaterial;
        [SerializeField] private Material ceilingMaterial;
        [SerializeField, Tooltip("The ceiling underneath goes on the layer the build camera hides.")] private int ceilingLayer = 10;
        [SerializeField, Tooltip("The upstairs walls, windows, lights (hidden from the build camera on the ground floor).")] private GameObject shell;

        private MeshFilter _top, _bottom;
        private Transform _colliders;

        public GameObject Shell => shell;

        /// <summary>Is this point over the first floor's footprint (ignoring stairwells)?</summary>
        public static bool Over(Vector3 p) => Instance != null && Instance.isActiveAndEnabled
            && p.x > Instance.min.x && p.x < Instance.max.x && p.z > Instance.min.y && p.z < Instance.max.y;

        /// <summary>Which floor a point is on (0 = ground, 1 = first).</summary>
        public static int LevelOf(Vector3 p) => p.y > Height - 0.6f ? 1 : 0;

        private void OnEnable()
        {
            Instance = this;
            Staircase.Changed += Rebuild;
            Rebuild();
        }

        private void OnDisable()
        {
            Staircase.Changed -= Rebuild;
            if (Instance == this) Instance = null;
        }

        /// <summary>Every renderer that belongs to the upstairs (for build mode's floor switch).</summary>
        public void CollectRenderers(List<Renderer> into)
        {
            into.AddRange(GetComponentsInChildren<Renderer>(true));
            if (shell != null) into.AddRange(shell.GetComponentsInChildren<Renderer>(true));
        }

        public void Rebuild()
        {
            if (_top == null)
            {
                _top = MakeMesh("Floorboards", floorMaterial, gameObject.layer);
                _bottom = MakeMesh("Ceiling", ceilingMaterial, ceilingLayer);
                _colliders = new GameObject("Colliders").transform;
                _colliders.SetParent(transform, false);
            }
            int w = Mathf.RoundToInt((max.x - min.x) / Cell), h = Mathf.RoundToInt((max.y - min.y) / Cell);
            var solid = new bool[w * h];
            var wells = new List<Rect>();
            foreach (var s in Staircase.All) if (s != null && s.isActiveAndEnabled) wells.Add(s.Stairwell);
            for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                var c = new Vector2(min.x + (i + 0.5f) * Cell, min.y + (j + 0.5f) * Cell);
                bool hole = false;
                foreach (var r in wells) if (r.Contains(c)) { hole = true; break; }
                solid[i + j * w] = !hole;
            }

            BuildQuads(_top.sharedMesh, solid, w, h, Height, up: true);
            BuildQuads(_bottom.sharedMesh, solid, w, h, Height - Thickness, up: false);

            // Colliders: one box per run of solid cells along each row.
            for (int k = _colliders.childCount - 1; k >= 0; k--) Destroy(_colliders.GetChild(k).gameObject);
            for (int j = 0; j < h; j++)
            {
                int i = 0;
                while (i < w)
                {
                    if (!solid[i + j * w]) { i++; continue; }
                    int start = i;
                    while (i < w && solid[i + j * w]) i++;
                    var go = new GameObject("Run");
                    go.layer = gameObject.layer;
                    go.transform.SetParent(_colliders, false);
                    var box = go.AddComponent<BoxCollider>();
                    float x0 = min.x + start * Cell, x1 = min.x + i * Cell, z = min.y + (j + 0.5f) * Cell;
                    box.center = new Vector3((x0 + x1) * 0.5f, Height - Thickness * 0.5f, z);
                    box.size = new Vector3(x1 - x0, Thickness, Cell);
                }
            }
        }

        private MeshFilter MakeMesh(string name, Material mat, int layer)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = layer;
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            var mf = go.GetComponent<MeshFilter>();
            mf.sharedMesh = new Mesh { name = name };
            return mf;
        }

        private void BuildQuads(Mesh mesh, bool[] solid, int w, int h, float y, bool up)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                if (!solid[i + j * w]) continue;
                float x0 = min.x + i * Cell, z0 = min.y + j * Cell, x1 = x0 + Cell, z1 = z0 + Cell;
                int n = verts.Count;
                verts.Add(new Vector3(x0, y, z0)); verts.Add(new Vector3(x0, y, z1)); verts.Add(new Vector3(x1, y, z1)); verts.Add(new Vector3(x1, y, z0));
                uvs.Add(new Vector2(x0, z0)); uvs.Add(new Vector2(x0, z1)); uvs.Add(new Vector2(x1, z1)); uvs.Add(new Vector2(x1, z0));
                if (up) { tris.Add(n); tris.Add(n + 1); tris.Add(n + 2); tris.Add(n); tris.Add(n + 2); tris.Add(n + 3); }
                else { tris.Add(n); tris.Add(n + 2); tris.Add(n + 1); tris.Add(n); tris.Add(n + 3); tris.Add(n + 2); }
            }
            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
    }
}
