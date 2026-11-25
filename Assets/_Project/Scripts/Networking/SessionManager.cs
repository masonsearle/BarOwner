using System;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Networking
{
    /// <summary>
    /// Starts and stops games. Two ways to play together:
    ///  • Online (default): Unity Multiplayer Services session over Relay. The host gets a short join
    ///    code; friends type it in. No port forwarding. Needs the project linked to Unity Cloud.
    ///  • LAN / direct IP: plain Unity Transport, for same-network play or when services are down.
    /// The session's network handler starts/stops the NetworkManager for us in online mode.
    /// </summary>
    public class SessionManager : MonoBehaviour
    {
        public static SessionManager Instance { get; private set; }

        public const int MaxPlayers = 4;

        [SerializeField] private ushort lanPort = 7777;

        private ISession _session;
        private bool _servicesReady;

        public bool Busy { get; private set; }
        public string JoinCode => _session?.Code;
        public bool IsOnline => _session != null;

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- online (Relay)

        public async Task HostOnlineAsync()
        {
            await Run(async () =>
            {
                await EnsureServicesAsync();
                var options = new SessionOptions { MaxPlayers = MaxPlayers, IsPrivate = true }.WithRelayNetwork();
                _session = await MultiplayerService.Instance.CreateSessionAsync(options);
                Debug.Log($"[Session] Hosting. Join code: {_session.Code}");
            });
        }

        public async Task JoinOnlineAsync(string code)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            if (code.Length == 0) throw new ArgumentException(Loc.T("Type the host's join code first."));
            await Run(async () =>
            {
                await EnsureServicesAsync();
                _session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code);
                Debug.Log($"[Session] Joined session {_session.Id}");
            });
        }

        // ---------------------------------------------------------------- LAN / direct IP

        public void HostLan()
        {
            var nm = NetworkManager.Singleton;
            nm.GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", lanPort, "0.0.0.0");
            if (!nm.StartHost()) throw new Exception(Loc.T("Couldn't start hosting (is the port already in use?)"));
        }

        public void JoinLan(string address)
        {
            var nm = NetworkManager.Singleton;
            nm.GetComponent<UnityTransport>().SetConnectionData(string.IsNullOrWhiteSpace(address) ? "127.0.0.1" : address.Trim(), lanPort);
            if (!nm.StartClient()) throw new Exception(Loc.T("Couldn't start the client."));
        }

        // ---------------------------------------------------------------- leaving

        public async Task LeaveAsync()
        {
            var session = _session;
            _session = null;
            try
            {
                if (session != null) await session.LeaveAsync();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Session] Leave: {e.Message}");
            }

            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsListening) nm.Shutdown();
        }

        // ---------------------------------------------------------------- helpers

        private async Task EnsureServicesAsync()
        {
            if (_servicesReady) return;
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                // A per-launch profile lets two copies on one PC (Build + Editor, Multiplayer Play Mode)
                // sign in as different anonymous players.
                var options = new InitializationOptions().SetProfile($"p{Guid.NewGuid().ToString("N").Substring(0, 8)}");
                await UnityServices.InitializeAsync(options);
            }
            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            _servicesReady = true;
        }

        private async Task Run(Func<Task> work)
        {
            if (Busy) throw new InvalidOperationException(Loc.T("Already connecting..."));
            Busy = true;
            try { await work(); }
            finally { Busy = false; }
        }
    }
}
