using BarOwner.Player;
using UnityEngine;

namespace BarOwner.Games
{
    /// <summary>
    /// A local "minigame mode": the player's first-person camera hands over to the shared
    /// <see cref="MinigameCamera"/>, and their walking/looking/interacting input is paused (PlayerInputReader checks
    /// <see cref="Active"/>). One owner at a time; the owner drives the camera with <see cref="MinigameCamera"/>.
    /// Purely local: the game itself stays server-authoritative.
    /// </summary>
    public static class Minigame
    {
        private static Object _owner;
        private static Camera _playerCamera;

        public static bool Active => _owner != null;
        public static bool IsOwnedBy(Object owner) => owner != null && _owner == owner;

        /// <summary>Take over the camera. Starts the camera where the player's eyes are, so the first cut is a smooth move.</summary>
        public static bool Enter(Object owner)
        {
            if (owner == null || _owner != null) return false;
            var cam = MinigameCamera.Instance;
            var player = PlayerMotor.LocalPlayer;
            if (cam == null || player == null) return false;
            _playerCamera = player.Camera;
            _owner = owner;
            if (_playerCamera != null)
            {
                cam.Snap(_playerCamera.transform.position, _playerCamera.transform.position + _playerCamera.transform.forward, _playerCamera.fieldOfView);
                _playerCamera.enabled = false;
            }
            cam.SetActive(true);
            return true;
        }

        public static void Exit(Object owner)
        {
            if (_owner == null || _owner != owner) return;
            _owner = null;
            if (MinigameCamera.Instance != null) MinigameCamera.Instance.SetActive(false);
            if (_playerCamera != null) _playerCamera.enabled = true;
            _playerCamera = null;
        }

        /// <summary>The owner's gone (despawned, scene change): give the player their eyes back.</summary>
        public static void ForceExit()
        {
            if (_owner == null && _playerCamera == null) return;
            _owner = null;
            if (MinigameCamera.Instance != null) MinigameCamera.Instance.SetActive(false);
            if (_playerCamera != null) _playerCamera.enabled = true;
            _playerCamera = null;
        }
    }
}
