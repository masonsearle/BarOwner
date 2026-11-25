using System;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Characters
{
    /// <summary>
    /// How your landlord looks: made in the character screen on the main menu, kept on this computer, and sent with
    /// you into every game you host or join (PlayerAvatar shares it with everyone). Small indexes into the option
    /// lists below, so it's a few bytes on the network.
    /// </summary>
    [Serializable]
    public struct CharacterLook : INetworkSerializable, IEquatable<CharacterLook>
    {
        public bool female;
        public byte skin;        // NpcModel.SkinTones
        public byte hair;        // HairStyles(female); 0 = none (men only)
        public byte hairColour;  // HairColours
        public byte facial;      // FacialStyles; 0 = clean-shaven
        public byte glasses;     // GlassesStyles; 0 = none
        public byte hat;         // HatStyles; 0 = none
        public byte hatColour;   // ShirtColours
        public byte shirt;       // ShirtColours (the landlord's tee)
        public byte build;       // 0..100 (the Bulk blend shape, scaled down a bit)
        public bool set;         // false = never made one (a default look is used)

        // ---------------------------------------------------------------- options

        public static readonly string[] MaleHair = { null, "Crop", "Quiff", "Mop", "Horseshoe" };
        public static readonly string[] FemaleHair = { "Bob", "Long", "Ponytail", "Bun" };
        public static readonly string[] FacialStyles = { null, "Beard", "Tache", "Goatee" };
        public static readonly string[] GlassesStyles = { null, "Round", "Square" };
        public static readonly string[] HatStyles = { null, "Beanie", "Cap", "FlatCap" };

        public static string[] HairStyles(bool female) => female ? FemaleHair : MaleHair;

        public static string Label(string style) => style switch
        {
            null => Loc.T("None"),
            "FlatCap" => "Flat cap",
            "Tache" => Loc.T("Moustache"),
            "Horseshoe" => Loc.T("Balding"),
            _ => style,
        };

        public static readonly Color[] HairColours =
        {
            new(0.06f, 0.05f, 0.05f), new(0.2f, 0.12f, 0.07f), new(0.38f, 0.24f, 0.13f), new(0.62f, 0.42f, 0.22f),
            new(0.86f, 0.7f, 0.42f), new(0.62f, 0.24f, 0.1f), new(0.55f, 0.55f, 0.55f), new(0.88f, 0.88f, 0.86f),
        };

        public static readonly Color[] ShirtColours =
        {
            new(0.12f, 0.13f, 0.16f), new(0.85f, 0.84f, 0.8f), new(0.55f, 0.12f, 0.12f), new(0.12f, 0.24f, 0.5f),
            new(0.14f, 0.36f, 0.22f), new(0.95f, 0.55f, 0.15f), new(0.55f, 0.4f, 0.75f), new(0.9f, 0.75f, 0.25f),
            new(0.35f, 0.65f, 0.8f), new(0.5f, 0.32f, 0.2f),
        };

        public string HairStyle => Pick(HairStyles(female), hair);
        public string FacialStyle => female ? null : Pick(FacialStyles, facial);
        public string GlassesStyle => Pick(GlassesStyles, glasses);
        public string HatStyle => Pick(HatStyles, hat);
        public Color SkinColour => NpcModel.SkinTones[Mathf.Clamp(skin, 0, NpcModel.SkinTones.Length - 1)];
        public Color HairColour => HairColours[Mathf.Clamp(hairColour, 0, HairColours.Length - 1)];
        public Color ShirtColour => ShirtColours[Mathf.Clamp(shirt, 0, ShirtColours.Length - 1)];
        public Color HatColour => ShirtColours[Mathf.Clamp(hatColour, 0, ShirtColours.Length - 1)];

        private static string Pick(string[] list, int i) => list[Mathf.Clamp(i, 0, list.Length - 1)];

        /// <summary>Everything in range (after switching body, or from an old / edited file).</summary>
        public CharacterLook Clamped()
        {
            var l = this;
            l.skin = (byte)Mathf.Clamp(l.skin, 0, NpcModel.SkinTones.Length - 1);
            l.hair = (byte)Mathf.Clamp(l.hair, 0, HairStyles(l.female).Length - 1);
            l.hairColour = (byte)Mathf.Clamp(l.hairColour, 0, HairColours.Length - 1);
            l.facial = l.female ? (byte)0 : (byte)Mathf.Clamp(l.facial, 0, FacialStyles.Length - 1);
            l.glasses = (byte)Mathf.Clamp(l.glasses, 0, GlassesStyles.Length - 1);
            l.hat = (byte)Mathf.Clamp(l.hat, 0, HatStyles.Length - 1);
            l.hatColour = (byte)Mathf.Clamp(l.hatColour, 0, ShirtColours.Length - 1);
            l.shirt = (byte)Mathf.Clamp(l.shirt, 0, ShirtColours.Length - 1);
            l.build = (byte)Mathf.Clamp(l.build, 0, 100);
            return l;
        }

        public static CharacterLook Random(System.Random rng)
        {
            bool female = rng.Next(2) == 0;
            return new CharacterLook
            {
                female = female,
                skin = (byte)rng.Next(NpcModel.SkinTones.Length),
                hair = (byte)(female ? rng.Next(FemaleHair.Length) : 1 + rng.Next(MaleHair.Length - 1)),
                hairColour = (byte)rng.Next(HairColours.Length - 2), // greys are a choice, not a roll
                facial = (byte)(!female && rng.Next(10) < 4 ? 1 + rng.Next(FacialStyles.Length - 1) : 0),
                glasses = (byte)(rng.Next(5) == 0 ? 1 + rng.Next(GlassesStyles.Length - 1) : 0),
                hat = 0,
                hatColour = (byte)rng.Next(ShirtColours.Length),
                shirt = (byte)rng.Next(ShirtColours.Length),
                build = (byte)(rng.Next(3) == 0 ? rng.Next(20, 70) : rng.Next(0, 25)),
                set = true,
            };
        }

        // ---------------------------------------------------------------- yours (this computer)

        private const string Key = "bo.character";
        private static CharacterLook? _mine;

        /// <summary>The look you made (or a random one, kept, the first time).</summary>
        public static CharacterLook Mine
        {
            get
            {
                if (_mine.HasValue) return _mine.Value;
                CharacterLook look = default;
                string json = PlayerPrefs.GetString(Key, "");
                if (!string.IsNullOrEmpty(json))
                {
                    try { look = JsonUtility.FromJson<CharacterLook>(json); } catch (Exception) { look = default; }
                }
                if (!look.set) look = Random(new System.Random());
                _mine = look.Clamped();
                return _mine.Value;
            }
        }

        /// <summary>True once you've saved a look in the character screen (not just the starter one).</summary>
        public static bool HasMadeOne => PlayerPrefs.HasKey(Key);

        public static void SaveMine(CharacterLook look)
        {
            look.set = true;
            look = look.Clamped();
            _mine = look;
            PlayerPrefs.SetString(Key, JsonUtility.ToJson(look));
            PlayerPrefs.Save();
        }

        // ---------------------------------------------------------------- network / equality

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref female);
            s.SerializeValue(ref skin);
            s.SerializeValue(ref hair);
            s.SerializeValue(ref hairColour);
            s.SerializeValue(ref facial);
            s.SerializeValue(ref glasses);
            s.SerializeValue(ref hat);
            s.SerializeValue(ref hatColour);
            s.SerializeValue(ref shirt);
            s.SerializeValue(ref build);
            s.SerializeValue(ref set);
        }

        public bool Equals(CharacterLook o) =>
            female == o.female && skin == o.skin && hair == o.hair && hairColour == o.hairColour && facial == o.facial
            && glasses == o.glasses && hat == o.hat && hatColour == o.hatColour && shirt == o.shirt && build == o.build && set == o.set;

        public override bool Equals(object obj) => obj is CharacterLook o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(female, skin, hair, hairColour, facial, glasses, hat, (shirt << 8) | build);
    }
}
