using System.Collections.Generic;
using BarOwner.Characters;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace BarOwner.Player
{
    /// <summary>
    /// How a player looks: your colour on the gloves, outline and badge; and, to everyone else, an armless body in
    /// the landlord's kit (tee, apron, bar towel over the shoulder, name badge) with your floating hands round it,
    /// head tilting with where you look. Uses the NPC rig and clips, so walking and idling come for free. Your own
    /// body only casts a shadow for you.
    /// </summary>
    [RequireComponent(typeof(PlayerMotor))]
    public class PlayerAvatar : NetworkBehaviour
    {
        [SerializeField, Tooltip("The rigged body (empty = greybox capsule).")] private NpcModel model;
        [SerializeField] private Transform pivot;
        [SerializeField] private PlayerHandVisual rightHand;
        [SerializeField] private PlayerHandVisual leftHand;
        [SerializeField, Tooltip("Greybox body pieces, hidden once the rigged body is in.")] private GameObject[] greybox;
        [SerializeField, Tooltip("Tinted the player's colour (greybox body, badge, towel stripe).")] private Renderer[] colourParts;
        [SerializeField, Tooltip("Bar towel and badge: hung off the chest bone of the rigged body.")] private Transform[] chestKit;
        [SerializeField] private Material outlineMaterial;
        [SerializeField] private float handOutline = 0.006f;
        [SerializeField] private float bodyOutline = 0.012f;

        private Transform _head, _chest;
        public Color Colour { get; private set; } = Color.white;

        public override void OnNetworkSpawn()
        {
            Colour = PlayerColours.For(OwnerClientId);
            var dark = PlayerColours.Dark(Colour);
            if (rightHand != null) rightHand.SetColour(Colour, dark);
            if (leftHand != null) leftHand.SetColour(Colour, dark);
            if (colourParts != null) foreach (var r in colourParts) ArtTint.Tint(r, Colour);

            bool rigged = model != null && model.HasModel;
            if (rigged)
            {
                // Same random look on every machine (by client id); always in the landlord's kit.
                var rng = new System.Random((int)OwnerClientId * 7919 + 17);
                model.Show(OwnerClientId % 2 == 1);
                Color hair = Customers.Customer.HairColour(Customers.CustomerType.Local, rng.Next(Customers.Identity.HairColours));
                model.Dress(rng, NpcOutfit.Player, hair, Colour, older: false, shorts: false);
                model.SetArmless(true);
                model.SetState(holding: false, seated: false, stool: false, pouring: false, sips: false);
                if (greybox != null) foreach (var g in greybox) if (g != null) g.SetActive(false);

                var anim = model.GetComponentInChildren<Animator>();
                if (anim != null && anim.isHuman)
                {
                    _head = anim.GetBoneTransform(HumanBodyBones.Head);
                    _chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
                }
                // Greybox towel and badge until the Kit_ parts come with the player art.
                bool modelledKit = HasKitArt();
                if (chestKit != null)
                    foreach (var k in chestKit)
                    {
                        if (k == null) continue;
                        if (modelledKit || _chest == null) k.gameObject.SetActive(false);
                        else k.SetParent(_chest, true);
                    }
            }

            // Outlines: your hands for you; your hands and body for everyone else.
            var hands = new List<Renderer>();
            if (rightHand != null) hands.AddRange(rightHand.GetComponentsInChildren<Renderer>(true));
            if (leftHand != null) hands.AddRange(leftHand.GetComponentsInChildren<Renderer>(true));
            PlayerOutline.AddTo(hands, outlineMaterial, Color.Lerp(Colour, Color.white, 0.35f), handOutline);
            if (!IsOwner)
            {
                var body = new List<Renderer>();
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                {
                    if (hands.Contains(r) || r.transform.IsChildOf(pivot)) continue;
                    body.Add(r);
                }
                PlayerOutline.AddTo(body, outlineMaterial, Colour, bodyOutline);
            }
            else
            {
                // Your own body: shadow only (you see your hands, not the inside of your head).
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                    if (!r.transform.IsChildOf(pivot)) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
        }

        private bool HasKitArt()
        {
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("Kit_")) return true;
            return false;
        }

        private void LateUpdate()
        {
            // Look up and down with the head (after the clip has posed it).
            if (_head == null || pivot == null) return;
            float pitch = Mathf.DeltaAngle(0f, pivot.localEulerAngles.x);
            _head.localRotation *= Quaternion.Euler(Mathf.Clamp(pitch, -60f, 60f) * 0.6f, 0f, 0f);
        }
    }
}
