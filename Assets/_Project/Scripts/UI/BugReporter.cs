using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Text;
using BarOwner.Day;
using BarOwner.Localization;
using BarOwner.Player;
using BarOwner.Saving;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// [F8] Report a bug (GDD L9), from the menus or in game. Takes a screenshot first, asks "what happened?", then
    /// packs a zip: the description, build and machine details, the screenshot, the end of the game's log and (for
    /// the host) the current save. If a Discord webhook is set up (a <c>Resources/BugReportWebhook.txt</c> holding
    /// the URL), the zip is posted there; either way a copy stays in the game's BugReports folder.
    /// The first error in a session pops a small "press F8" toast, so problems get reported while they're fresh.
    /// Made by GameMenus.
    /// </summary>
    public class BugReporter : MonoBehaviour
    {
        public static bool IsOpen => _instance != null && _instance._panel != null && _instance._panel.activeSelf;

        private static BugReporter _instance;
        private const int MaxLogBytes = 2 * 1024 * 1024;

        private GameObject _panel;
        private InputField _field;
        private Text _status;
        private Button _send;
        private byte[] _screenshot;
        private bool _busy;
        private bool _errorToastShown;
        private Font _font;

        public static void Create(Transform canvas, Font font)
        {
            var go = new GameObject("BugReporter", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(canvas, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            _instance = go.AddComponent<BugReporter>();
            _instance._font = font != null ? font : PubUi.Font;
            _instance.Build();
        }

        private void OnEnable() => Application.logMessageReceived += OnLog;
        private void OnDisable() => Application.logMessageReceived -= OnLog;

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        /// <summary>Something went wrong: nudge them to report it (once a session).</summary>
        private void OnLog(string message, string stack, LogType type)
        {
            if (_errorToastShown || (type != LogType.Exception && type != LogType.Error)) return;
            if (message.StartsWith("[Loc]") || message.Contains("BugReport")) return;
            _errorToastShown = true;
            if (PlayerMotor.LocalPlayer != null) PlayerHUD.ShowLocalMessage(Loc.T("Something went wrong. Press [F8] to send us a bug report."), 4f);
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (!IsOpen && kb.f8Key.wasPressedThisFrame && !_busy) StartCoroutine(Open());
            else if (IsOpen && kb.escapeKey.wasPressedThisFrame && !_busy) Close();
        }

        private IEnumerator Open()
        {
            // The screenshot first, before the panel covers anything.
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            _screenshot = shot != null ? shot.EncodeToPNG() : null;
            if (shot != null) Destroy(shot);
            _field.text = "";
            _status.text = Loc.T("What happened, and what were you doing just before? (The screenshot, log and save are added for you.)");
            _send.interactable = true;
            _panel.SetActive(true);
            _field.ActivateInputField();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void Close()
        {
            _panel.SetActive(false);
            _screenshot = null;
            if (PlayerMotor.LocalPlayer != null && !GameMenus.AnyOpen)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void Send()
        {
            if (_busy) return;
            StartCoroutine(SendRoutine(_field.text));
        }

        private IEnumerator SendRoutine(string description)
        {
            _busy = true;
            _send.interactable = false;
            _status.text = Loc.T("Packing it up...");
            string path = null;
            try { path = WriteZip(description); }
            catch (Exception e) { _status.text = Loc.F("Couldn't make the report: {0}", e.Message); _busy = false; _send.interactable = true; yield break; }

            string webhook = Webhook();
            if (string.IsNullOrEmpty(webhook))
            {
                _status.text = Loc.F("Saved, thanks! There's no upload set up in this build, so please send this file to the developer:\n{0}", path);
                _busy = false;
                yield break;
            }

            var form = new WWWForm();
            form.AddField("content", Clip($"**Bug report** {Application.version} · {SystemInfo.operatingSystem}\n{description}", 1900));
            form.AddBinaryData("file", File.ReadAllBytes(path), Path.GetFileName(path), "application/zip");
            using var request = UnityWebRequest.Post(webhook, form);
            request.timeout = 30;
            yield return request.SendWebRequest();
            _status.text = request.result == UnityWebRequest.Result.Success
                ? Loc.T("Sent. Thank you! It really helps.")
                : Loc.F("Couldn't send it ({0}), but it's saved here:\n{1}", request.error, path);
            _busy = false;
            if (request.result == UnityWebRequest.Result.Success) Invoke(nameof(Close), 1.5f);
        }

        private static string Webhook()
        {
            var asset = Resources.Load<TextAsset>("BugReportWebhook");
            return asset != null ? asset.text.Trim() : null;
        }

        private string WriteZip(string description)
        {
            string dir = Path.Combine(Application.persistentDataPath, "BugReports");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"bug_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
            using var file = new FileStream(path, FileMode.Create);
            using var zip = new ZipArchive(file, ZipArchiveMode.Create);

            var about = new StringBuilder();
            about.AppendLine("What happened:");
            about.AppendLine(string.IsNullOrWhiteSpace(description) ? "(nothing written)" : description.Trim());
            about.AppendLine();
            about.AppendLine($"Build: {Application.productName} {Application.version} ({Application.unityVersion})");
            about.AppendLine($"When: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            about.AppendLine($"Machine: {SystemInfo.operatingSystem} · {SystemInfo.processorType} · {SystemInfo.systemMemorySize} MB · {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB)");
            about.AppendLine($"Screen: {Screen.width}x{Screen.height} · {QualitySettings.names[QualitySettings.GetQualityLevel()]} · language {Loc.Language}");
            var nm = Unity.Netcode.NetworkManager.Singleton;
            about.AppendLine($"Network: {(nm == null || !nm.IsListening ? "not in a game" : nm.IsHost ? $"host, {nm.ConnectedClientsIds.Count} player(s)" : "client")}");
            if (DayClock.Instance != null && DayClock.Instance.IsSpawned)
                about.AppendLine($"Pub: day {DayClock.Instance.Day} · {DayClock.Instance.Phase} · everything unlocked {DayClock.Instance.EverythingUnlocked}");
            Add(zip, "about.txt", Encoding.UTF8.GetBytes(about.ToString()));
            if (_screenshot != null) Add(zip, "screenshot.png", _screenshot);

            string log = Application.consoleLogPath;
            if (!string.IsNullOrEmpty(log) && File.Exists(log)) Add(zip, "Player.log", Tail(log));
            if (nm != null && nm.IsServer && SaveSystem.Instance != null && File.Exists(SaveSystem.SavePath))
            {
                SaveSystem.Instance.ServerSave();
                Add(zip, "save.json", File.ReadAllBytes(SaveSystem.SavePath));
            }
            return path;
        }

        private static void Add(ZipArchive zip, string name, byte[] bytes)
        {
            var entry = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
            using var s = entry.Open();
            s.Write(bytes, 0, bytes.Length);
        }

        /// <summary>The end of the log (it's still open for writing, so share it).</summary>
        private static byte[] Tail(string path)
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long start = Math.Max(0, s.Length - MaxLogBytes);
            s.Seek(start, SeekOrigin.Begin);
            var bytes = new byte[s.Length - start];
            int read = 0;
            while (read < bytes.Length)
            {
                int n = s.Read(bytes, read, bytes.Length - read);
                if (n <= 0) break;
                read += n;
            }
            return bytes;
        }

        private static string Clip(string s, int max) => s.Length <= max ? s : s.Substring(0, max - 3) + "...";

        // ---------------------------------------------------------------- UI

        private void Build()
        {
            _panel = new GameObject("BugReportPanel", typeof(RectTransform), typeof(Image));
            var prt = (RectTransform)_panel.transform;
            prt.SetParent(transform, false);
            prt.anchorMin = Vector2.zero;
            prt.anchorMax = Vector2.one;
            prt.offsetMin = prt.offsetMax = Vector2.zero;
            _panel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.55f);

            var card = PubUi.Img(_panel.transform, "Card", Vector2.zero, new Vector2(720f, 470f), new Color(0.12f, 0.085f, 0.06f, 0.98f), PubUi.Rounded, raycast: true);
            var title = PubUi.Label(card.transform, Loc.T("Report a bug"), new Vector2(0f, 190f), new Vector2(640f, 50f), 34, new Color(1f, 0.95f, 0.86f), TextAnchor.MiddleCenter, FontStyle.Bold);
            title.font = _font;

            var fieldGo = DefaultControls.CreateInputField(new DefaultControls.Resources());
            fieldGo.name = "Description";
            var frt = (RectTransform)fieldGo.transform;
            frt.SetParent(card.transform, false);
            frt.anchoredPosition = new Vector2(0f, 30f);
            frt.sizeDelta = new Vector2(640f, 200f);
            fieldGo.GetComponent<Image>().color = new Color(1f, 0.97f, 0.92f);
            _field = fieldGo.GetComponent<InputField>();
            _field.lineType = InputField.LineType.MultiLineNewline;
            _field.characterLimit = 1500;
            foreach (var t in fieldGo.GetComponentsInChildren<Text>(true))
            {
                t.font = _font;
                t.fontSize = 20;
                t.alignment = TextAnchor.UpperLeft;
            }
            if (_field.placeholder is Text ph) ph.text = Loc.T("e.g. I put a keg down in the cellar and it fell through the floor");

            _status = PubUi.Label(card.transform, "", new Vector2(0f, -120f), new Vector2(640f, 70f), 17, new Color(1f, 0.88f, 0.7f, 0.85f), TextAnchor.MiddleCenter);
            _status.font = _font;
            _status.horizontalOverflow = HorizontalWrapMode.Wrap;

            _send = PubUi.Btn(card.transform, Loc.T("Send"), new Vector2(120f, -190f), new Vector2(200f, 54f), new Color(0.98f, 0.76f, 0.36f), new Color(0.2f, 0.12f, 0.05f), 22, Send);
            var cancel = PubUi.Btn(card.transform, Loc.T("Cancel  [Esc]"), new Vector2(-120f, -190f), new Vector2(200f, 54f), new Color(0.25f, 0.18f, 0.13f), new Color(1f, 0.95f, 0.86f), 20, Close);
            foreach (var t in _send.GetComponentsInChildren<Text>(true)) t.font = _font;
            foreach (var t in cancel.GetComponentsInChildren<Text>(true)) t.font = _font;
            _panel.SetActive(false);
        }
    }
}
