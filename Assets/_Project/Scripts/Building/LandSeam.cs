using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// A wall between two bits of the building (the starting rooms or plots of land). It stands until you
    /// own both sides, then comes down so the space joins up and you can lay it out however you like.
    /// Plain MonoBehaviour: every client works it out from <see cref="ExpansionManager"/>.
    /// </summary>
    public class LandSeam : MonoBehaviour
    {
        [SerializeField, Tooltip("Expansion id on one side (-1 = the starting building).")] private int sideA = -1;
        [SerializeField, Tooltip("Expansion id on the other side (-1 = the starting building).")] private int sideB = -1;
        [SerializeField, Tooltip("The wall (and its signs): hidden once both sides are owned.")] private GameObject wall;

        private void Awake()
        {
            ExpansionManager.Changed += Apply;
            Apply();
        }

        private void OnDestroy() => ExpansionManager.Changed -= Apply;

        private static bool Owned(int id) => id < 0 || ExpansionManager.IsUnlocked((ExpansionId)id);

        public void Apply()
        {
            if (wall == null) return;
            bool open = Owned(sideA) && Owned(sideB);
            if (wall.activeSelf == open) wall.SetActive(!open);
        }
    }
}
