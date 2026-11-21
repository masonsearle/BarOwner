using BarOwner.Characters;
using BarOwner.Customers;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Events
{
    /// <summary>
    /// A member of tonight's band (runtime-spawned by the server for live music). Stands where it was spawned, shows
    /// the right instrument, and plays its clip while the band's on (Sing / Play_Guitar / Play_Bass / Play_Drums;
    /// it stands idle until the art has them). Despawned when the night ends.
    /// </summary>
    public class Performer : NetworkBehaviour
    {
        public enum Role : byte { Singer, Guitar, Bass, Drums }

        [SerializeField] private NpcModel model;
        [SerializeField] private GameObject mic;
        [SerializeField] private GameObject guitar;
        [SerializeField] private GameObject bass;
        [SerializeField] private GameObject drumKit;
        [SerializeField] private GameObject placeholderBody;

        private readonly NetworkVariable<Role> _role = new();
        private readonly NetworkVariable<int> _seed = new();
        private readonly NetworkVariable<bool> _playing = new();

        private bool _dressed;

        /// <summary>SERVER: call before Spawn().</summary>
        public void ServerSetup(Role role, int seed)
        {
            _role.Value = role;
            _seed.Value = seed;
        }

        public void ServerPlay(bool playing)
        {
            if (IsServer) _playing.Value = playing;
        }

        public override void OnNetworkSpawn()
        {
            _role.OnValueChanged += (_, _) => _dressed = false;
            _seed.OnValueChanged += (_, _) => _dressed = false;
        }

        private void Update()
        {
            if (!IsSpawned) return;
            if (!_dressed) Dress();
            if (model == null || !model.HasModel) return;
            string clip = !_playing.Value ? null : _role.Value switch
            {
                Role.Singer => "Sing",
                Role.Guitar => "Play_Guitar",
                Role.Bass => "Play_Bass",
                _ => "Play_Drums",
            };
            // Drummers sit on the stool; nobody's holding a pint on stage.
            // The drummer's root is the drum stool (seat ~0.5 m, chair height) for Play_Drums and Sit_Idle alike.
            model.SetState(holding: false, seated: _role.Value == Role.Drums, stool: false, pouring: false, sips: false);
            model.SetOverride(clip);
        }

        private void Dress()
        {
            _dressed = true;
            var role = _role.Value;
            if (mic != null) mic.SetActive(role == Role.Singer);
            if (guitar != null) guitar.SetActive(role == Role.Guitar);
            if (bass != null) bass.SetActive(role == Role.Bass);
            if (drumKit != null) drumKit.SetActive(role == Role.Drums);
            if (model == null || !model.HasModel) return;
            if (placeholderBody != null) placeholderBody.SetActive(false);
            var rng = new System.Random(_seed.Value);
            model.Show(rng.Next(3) == 0);
            model.Dress(rng, NpcOutfit.Band, Customer.HairColour(CustomerType.Student, rng.Next(Identity.HairColours)),
                Color.HSVToRGB((float)rng.NextDouble(), 0.3f, 0.2f), older: false, shorts: false);
        }
    }
}
