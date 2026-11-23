using UnityEngine;

namespace BarOwner.UI
{
    /// <summary>Scales its object in with a little overshoot whenever it's shown (or <see cref="Replay"/>ed).</summary>
    public class PopIn : MonoBehaviour
    {
        public float Seconds = 0.28f, From = 0.55f;
        private float _t = 1f;

        private void OnEnable() => Replay();

        public void Replay()
        {
            _t = 0f;
            transform.localScale = Vector3.one * From;
        }

        private void Update()
        {
            if (_t >= 1f) return;
            _t = Mathf.Min(1f, _t + Time.unscaledDeltaTime / Seconds);
            float s = Mathf.LerpUnclamped(From, 1f, HudKit.Pop(_t));
            transform.localScale = new Vector3(s, s, 1f);
        }
    }
}
