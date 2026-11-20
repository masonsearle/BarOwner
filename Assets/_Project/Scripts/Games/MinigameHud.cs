using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.Games
{
    /// <summary>The overlay every minigame shares: score line, last call, controls, a meter (power/steadiness), and a pop-up.</summary>
    public class MinigameHud : MonoBehaviour
    {
        public static MinigameHud Instance { get; private set; }

        [SerializeField] private GameObject root;
        [SerializeField] private Text header;
        [SerializeField] private Text message;
        [SerializeField] private Text hint;
        [SerializeField] private GameObject powerRoot;
        [SerializeField] private RectTransform powerFill;
        [SerializeField] private Image powerImage;
        [SerializeField] private Text toast;
        [SerializeField] private Text meterLabel;

        private float _toastUntil;

        private void Awake()
        {
            Instance = this;
            if (root != null) root.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Show(bool on)
        {
            if (root != null) root.SetActive(on);
            if (!on && toast != null) toast.text = "";
        }

        /// <summary>power &lt; 0 hides the bar.</summary>
        public void Set(string headerText, string messageText, string hintText, float power, string meterName = "POWER")
        {
            if (meterLabel != null && meterLabel.text != meterName) meterLabel.text = meterName;
            if (header != null && header.text != headerText) header.text = headerText;
            if (message != null && message.text != messageText) message.text = messageText;
            if (hint != null && hint.text != hintText) hint.text = hintText;
            if (powerRoot != null) powerRoot.SetActive(power >= 0f);
            if (power >= 0f && powerFill != null)
            {
                powerFill.localScale = new Vector3(Mathf.Clamp01(power), 1f, 1f);
                float hot = meterName == "STEADY" ? 1f - power : power; // full steadiness is good, full power is the red end
                if (powerImage != null) powerImage.color = Color.Lerp(new Color(0.4f, 0.9f, 0.4f), new Color(1f, 0.3f, 0.2f), hot);
            }
        }

        public void Toast(string text)
        {
            if (toast == null) return;
            toast.text = text;
            _toastUntil = Time.unscaledTime + 1.6f;
        }

        private void Update()
        {
            if (toast != null && toast.text.Length > 0 && Time.unscaledTime > _toastUntil) toast.text = "";
        }
    }
}
