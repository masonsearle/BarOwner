using BarOwner.Characters;
using UnityEngine;

namespace BarOwner.Kitchen
{
    /// <summary>
    /// A plate of food: the modelled dish for each DishType (Prop_Food_Chips etc., indexed by dish) when the art is
    /// in, otherwise one greybox heap tinted per dish. Used by carried plates and by meals on customers' tables.
    /// </summary>
    public class DishVisual : MonoBehaviour
    {
        [SerializeField, Tooltip("Modelled dishes, indexed by DishType (0 = none).")] private GameObject[] dishes;
        [SerializeField, Tooltip("Greybox heap used when there's no model for the dish.")] private Renderer fallback;

        /// <param name="cooked">False for a raw portion: the plain heap (tinted raw), not the plated dish.</param>
        public void Show(DishType dish, Color tint, bool cooked = true)
        {
            GameObject model = cooked && dishes != null && (int)dish < dishes.Length ? dishes[(int)dish] : null;
            if (dishes != null)
                foreach (var d in dishes)
                    if (d != null && d.activeSelf != (d == model)) d.SetActive(d == model);
            if (fallback != null) fallback.gameObject.SetActive(model == null);
            if (model != null)
            {
                foreach (var r in model.GetComponentsInChildren<Renderer>(true)) ArtTint.Tint(r, tint, "Food");
            }
            else ArtTint.Tint(fallback, tint);
        }
    }
}
