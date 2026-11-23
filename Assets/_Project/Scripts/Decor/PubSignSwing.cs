using UnityEngine;

namespace BarOwner.Decor
{
    /// <summary>The hanging pub sign creaks gently in the breeze (the board pivots at its top hangers, about its local Z).</summary>
    public class PubSignSwing : MonoBehaviour
    {
        [SerializeField] private Transform board;
        [SerializeField] private float degrees = 5f;

        private Quaternion _rest;
        private float _seed;

        private void Awake()
        {
            if (board != null) _rest = board.localRotation;
            _seed = Random.value * 10f;
        }

        private void Update()
        {
            if (board == null) return;
            float t = Time.time + _seed;
            // Two slow waves: a lazy sway with the odd gust.
            float a = Mathf.Sin(t * 1.1f) * degrees + Mathf.Sin(t * 0.37f) * degrees * 0.5f;
            board.localRotation = _rest * Quaternion.Euler(0f, 0f, a);
        }
    }
}
