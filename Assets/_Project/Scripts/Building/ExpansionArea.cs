using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// Scene-side half of an expansion: the boards/walls that block it while it's locked, and the
    /// lights/props that only switch on once it's open. Plain MonoBehaviour (not networked); the
    /// <see cref="ExpansionManager"/> tells every client which state to show.
    /// </summary>
    public class ExpansionArea : MonoBehaviour
    {
        public static readonly List<ExpansionArea> All = new();

        [SerializeField] private ExpansionId id;
        [SerializeField, Tooltip("Active while locked (boarded doorways, temporary walls, 'coming soon' signs).")]
        private GameObject[] whileLocked;
        [SerializeField, Tooltip("Active once unlocked (lights, furniture).")]
        private GameObject[] onceUnlocked;

        public ExpansionId Id => id;

        private void Awake()
        {
            All.Add(this);
            Apply(ExpansionManager.IsUnlocked(id));
        }

        private void OnDestroy() => All.Remove(this);

        public void Apply(bool unlocked)
        {
            foreach (var go in whileLocked) if (go != null && go.activeSelf == unlocked) go.SetActive(!unlocked);
            foreach (var go in onceUnlocked) if (go != null && go.activeSelf != unlocked) go.SetActive(unlocked);
        }
    }
}
