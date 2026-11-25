using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using BarOwner.Localization;

namespace BarOwner.Player
{
    /// <summary>Every rebindable game control (GDD L8). The order is the order on the Controls screen.</summary>
    public enum GameAction
    {
        MoveForward, MoveBack, MoveLeft, MoveRight, Jump, Sprint, Grab, Interact, Throw, Talk,
        RotateLeft, RotateRight, Build, Phone, StatusPanel, Guide, Sell, TurnViewLeft, TurnViewRight,
    }

    /// <summary>
    /// The game's controls in one place, so they can be rebound (GDD L8) and all have a gamepad button.
    /// Movement, look, jump, sprint, grab and use live in the project-wide actions (Assets/InputSystem_Actions).
    /// Everything that used to be a hard-coded key (F talk, Q/R turn, B build, P phone, I status, F1 guide, X sell,
    /// Z/C build camera, right mouse throw) is a "Pub" map made here. Rebinding swaps the keyboard/mouse binding;
    /// overrides are saved in PlayerPrefs and loaded before the first scene. Menu and minigame keys (Esc, Enter,
    /// Tab to leave, 1/2/3 answers) stay fixed.
    /// </summary>
    public static class GameInput
    {
        private const string PrefPlayer = "bo.bindings.player", PrefPub = "bo.bindings.pub";

        private struct Entry
        {
            public InputAction Action;
            public int Binding; // the keyboard/mouse binding that rebinding changes
        }

        private static InputActionMap _pub;
        private static readonly Dictionary<GameAction, Entry> Entries = new();
        private static bool _assetDone;

        /// <summary>Fired after a rebind or a reset (on-screen key hints refresh).</summary>
        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Init()
        {
            _pub = null;
            _assetDone = false;
            Entries.Clear();
            Ensure();
        }

        private static void Ensure()
        {
            if (_pub == null)
            {
                _pub = new InputActionMap("Pub");
                Pub(GameAction.Throw, "<Mouse>/rightButton", "<Gamepad>/leftTrigger");
                Pub(GameAction.Talk, "<Keyboard>/f", "<Gamepad>/dpad/up");
                Pub(GameAction.RotateLeft, "<Keyboard>/q", "<Gamepad>/leftShoulder");
                Pub(GameAction.RotateRight, "<Keyboard>/r", "<Gamepad>/rightShoulder");
                Pub(GameAction.Build, "<Keyboard>/b", "<Gamepad>/select");
                Pub(GameAction.Phone, "<Keyboard>/p", "<Gamepad>/dpad/down");
                Pub(GameAction.StatusPanel, "<Keyboard>/i", "<Gamepad>/dpad/right");
                Pub(GameAction.Guide, "<Keyboard>/f1", "<Gamepad>/dpad/left");
                Pub(GameAction.Sell, "<Keyboard>/x", "<Gamepad>/buttonNorth", "<Keyboard>/delete");
                Pub(GameAction.TurnViewLeft, "<Keyboard>/z", null);
                Pub(GameAction.TurnViewRight, "<Keyboard>/c", null);
                if (PlayerPrefs.HasKey(PrefPub)) TryLoad(() => _pub.LoadBindingOverridesFromJson(PlayerPrefs.GetString(PrefPub)));
                _pub.Enable();
            }
            if (!_assetDone && InputSystem.actions != null)
            {
                _assetDone = true;
                var asset = InputSystem.actions;
                if (PlayerPrefs.HasKey(PrefPlayer)) TryLoad(() => asset.LoadBindingOverridesFromJson(PlayerPrefs.GetString(PrefPlayer)));
                Part(GameAction.MoveForward, "up");
                Part(GameAction.MoveBack, "down");
                Part(GameAction.MoveLeft, "left");
                Part(GameAction.MoveRight, "right");
                Asset(GameAction.Jump, "Player/Jump");
                Asset(GameAction.Sprint, "Player/Sprint");
                Asset(GameAction.Grab, "Player/Attack", "<Mouse>");
                Asset(GameAction.Interact, "Player/Interact");
            }
        }

        private static void TryLoad(Action load)
        {
            try { load(); }
            catch (Exception e) { Debug.LogWarning($"[GameInput] Saved key bindings couldn't be read, using the defaults: {e.Message}"); }
        }

        private static void Pub(GameAction a, string key, string pad, string extraKey = null)
        {
            var action = _pub.AddAction(a.ToString(), InputActionType.Button);
            action.AddBinding(key, groups: "Keyboard&Mouse");
            if (extraKey != null) action.AddBinding(extraKey, groups: "Keyboard&Mouse");
            if (pad != null) action.AddBinding(pad, groups: "Gamepad");
            Entries[a] = new Entry { Action = action, Binding = 0 };
        }

        private static void Asset(GameAction a, string path, string device = "<Keyboard>")
        {
            var action = InputSystem.actions.FindAction(path);
            if (action == null) return;
            for (int i = 0; i < action.bindings.Count; i++)
                if (action.bindings[i].path.StartsWith(device)) { Entries[a] = new Entry { Action = action, Binding = i }; return; }
        }

        /// <summary>A part (up/down/left/right) of the first keyboard composite on Player/Move (the WASD one).</summary>
        private static void Part(GameAction a, string part)
        {
            var action = InputSystem.actions.FindAction("Player/Move");
            if (action == null) return;
            for (int i = 0; i < action.bindings.Count; i++)
            {
                var b = action.bindings[i];
                if (b.isPartOfComposite && b.name == part && b.path.StartsWith("<Keyboard>")) { Entries[a] = new Entry { Action = action, Binding = i }; return; }
            }
        }

        // ---------------------------------------------------------------- reading

        public static bool Pressed(GameAction a)
        {
            Ensure();
            return Entries.TryGetValue(a, out var e) && e.Action.WasPressedThisFrame();
        }

        public static bool Held(GameAction a)
        {
            Ensure();
            return Entries.TryGetValue(a, out var e) && e.Action.IsPressed();
        }

        /// <summary>The walk input (WASD, arrows or the left stick), x right, y forward.</summary>
        public static Vector2 Move
        {
            get
            {
                Ensure();
                return Entries.TryGetValue(GameAction.MoveForward, out var e) ? e.Action.ReadValue<Vector2>() : Vector2.zero;
            }
        }

        // ---------------------------------------------------------------- names and labels

        /// <summary>What the Controls screen calls it.</summary>
        public static string Name(GameAction a) => a switch
        {
            GameAction.MoveForward => Loc.T("Walk forward"),
            GameAction.MoveBack => Loc.T("Walk back"),
            GameAction.MoveLeft => Loc.T("Step left"),
            GameAction.MoveRight => Loc.T("Step right"),
            GameAction.Jump => Loc.T("Jump"),
            GameAction.Sprint => Loc.T("Run"),
            GameAction.Grab => Loc.T("Pick up / drop"),
            GameAction.Interact => Loc.T("Use"),
            GameAction.Throw => Loc.T("Throw"),
            GameAction.Talk => Loc.T("Talk / check ID"),
            GameAction.RotateLeft => Loc.T("Turn item left"),
            GameAction.RotateRight => Loc.T("Turn item right"),
            GameAction.Build => Loc.T("Build mode"),
            GameAction.Phone => Loc.T("Phone"),
            GameAction.StatusPanel => Loc.T("Pub status panel"),
            GameAction.Guide => Loc.T("Show / hide the guide"),
            GameAction.Sell => Loc.T("Build: sell"),
            GameAction.TurnViewLeft => Loc.T("Build: turn view left"),
            GameAction.TurnViewRight => Loc.T("Build: turn view right"),
            _ => a.ToString(),
        };

        /// <summary>The key (or mouse button) it's on now, as shown in hints: "B", "F1", "RMB".</summary>
        public static string Label(GameAction a)
        {
            Ensure();
            if (!Entries.TryGetValue(a, out var e)) return "?";
            string s = e.Action.GetBindingDisplayString(e.Binding, InputBinding.DisplayStringOptions.DontIncludeInteractions);
            return string.IsNullOrEmpty(s) ? "—" : s;
        }

        public static bool IsRebound(GameAction a)
        {
            Ensure();
            return Entries.TryGetValue(a, out var e) && !string.IsNullOrEmpty(e.Action.bindings[e.Binding].overridePath);
        }

        /// <summary>Another control on the same key, if any (the Controls screen flags it).</summary>
        public static GameAction? ClashWith(GameAction a)
        {
            Ensure();
            if (!Entries.TryGetValue(a, out var e)) return null;
            string path = e.Action.bindings[e.Binding].effectivePath;
            foreach (var kv in Entries)
            {
                if (kv.Key == a) continue;
                // Build-mode keys only clash with each other; Q/R turn both your held item and the piece you place.
                bool buildA = a >= GameAction.Sell, buildB = kv.Key >= GameAction.Sell;
                if (buildA != buildB && (kv.Key == GameAction.RotateLeft || kv.Key == GameAction.RotateRight || a == GameAction.RotateLeft || a == GameAction.RotateRight)) continue;
                if (kv.Value.Action.bindings[kv.Value.Binding].effectivePath == path) return kv.Key;
            }
            return null;
        }

        // The default key shown in hints, for swapping in the player's own key: "[B]" becomes "[N]" if Build's on N.
        private static readonly Dictionary<string, GameAction> DefaultKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            ["E"] = GameAction.Interact, ["F"] = GameAction.Talk, ["B"] = GameAction.Build, ["P"] = GameAction.Phone,
            ["I"] = GameAction.StatusPanel, ["F1"] = GameAction.Guide, ["Q"] = GameAction.RotateLeft, ["R"] = GameAction.RotateRight,
            ["X"] = GameAction.Sell, ["Z"] = GameAction.TurnViewLeft, ["C"] = GameAction.TurnViewRight,
            ["Space"] = GameAction.Jump, ["Shift"] = GameAction.Sprint, ["RMB"] = GameAction.Throw, ["LMB"] = GameAction.Grab,
        };

        /// <summary>A hint's key text with the player's binding swapped in (null when it's not a rebound control).</summary>
        public static string Remap(string defaultKey)
        {
            if (string.IsNullOrEmpty(defaultKey) || !DefaultKeys.TryGetValue(defaultKey.Trim(), out var a) || !IsRebound(a)) return null;
            return Label(a);
        }

        // ---------------------------------------------------------------- rebinding

        /// <summary>
        /// Wait for the next key or mouse button and put <paramref name="a"/> on it. Esc cancels. Calls
        /// <paramref name="done"/> with whether it changed. Returns the operation (cancel it if the screen closes).
        /// </summary>
        public static InputActionRebindingExtensions.RebindingOperation Rebind(GameAction a, Action<bool> done)
        {
            Ensure();
            if (!Entries.TryGetValue(a, out var e)) { done?.Invoke(false); return null; }
            bool wasEnabled = e.Action.enabled;
            e.Action.Disable();
            var op = e.Action.PerformInteractiveRebinding(e.Binding)
                .WithControlsHavingToMatchPath("<Keyboard>")
                .WithControlsHavingToMatchPath("<Mouse>")
                .WithControlsExcluding("<Mouse>/position")
                .WithControlsExcluding("<Mouse>/delta")
                .WithControlsExcluding("<Mouse>/scroll")
                .WithControlsExcluding("<Keyboard>/anyKey")
                .WithCancelingThrough("<Keyboard>/escape")
                .OnMatchWaitForAnother(0.05f);
            op.OnComplete(o =>
            {
                o.Dispose();
                if (wasEnabled) e.Action.Enable();
                Save();
                Changed?.Invoke();
                done?.Invoke(true);
            });
            op.OnCancel(o =>
            {
                o.Dispose();
                if (wasEnabled) e.Action.Enable();
                done?.Invoke(false);
            });
            return op.Start();
        }

        /// <summary>Every control back on its default key.</summary>
        public static void ResetAll()
        {
            Ensure();
            InputSystem.actions?.RemoveAllBindingOverrides();
            _pub.RemoveAllBindingOverrides();
            Save();
            Changed?.Invoke();
        }

        private static void Save()
        {
            if (InputSystem.actions != null) PlayerPrefs.SetString(PrefPlayer, InputSystem.actions.SaveBindingOverridesAsJson());
            PlayerPrefs.SetString(PrefPub, _pub.SaveBindingOverridesAsJson());
            PlayerPrefs.Save();
        }
    }
}
