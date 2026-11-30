using System.Collections.Generic;
using System.Text;
using BarOwner.Localization;
using UnityEngine;

namespace BarOwner.Bar
{
    public enum SpiritKind : byte { None = 0, Gin = 1, Vodka = 2, Rum = 3, Whisky = 4 }
    public enum MixerKind : byte { None = 0, Tonic = 1, Cola = 2, Lemonade = 3, Soda = 4, GingerBeer = 5 }

    /// <summary>Bits for what's on top: ice and garnishes.</summary>
    [System.Flags]
    public enum Garnish : byte { None = 0, Ice = 1, Lime = 2, Lemon = 4, Mint = 8 }

    /// <summary>
    /// What's in a mixed drink (GDD M27 phase 3): one spirit (1–3 shots from the optics), a mixer from the gun (or
    /// none, neat) and ice/garnish from the tray. Packs into a ushort for the network and the drinks list.
    /// </summary>
    public struct MixSpec : System.IEquatable<MixSpec>
    {
        public SpiritKind Spirit;
        public byte Shots;
        public MixerKind Mixer;
        public Garnish Garnish;

        public MixSpec(SpiritKind spirit, int shots, MixerKind mixer, Garnish garnish)
        {
            Spirit = spirit; Shots = (byte)Mathf.Clamp(shots, 0, 3); Mixer = mixer; Garnish = garnish;
        }

        public bool IsEmpty => Spirit == SpiritKind.None && Mixer == MixerKind.None && Garnish == Garnish.None;

        // bits 0-2 spirit, 3-4 shots, 5-7 mixer, 8-11 garnish
        public ushort Pack() => (ushort)((byte)Spirit & 7 | (Shots & 3) << 3 | ((byte)Mixer & 7) << 5 | ((byte)Garnish & 15) << 8);

        public static MixSpec Unpack(ushort v) => new()
        {
            Spirit = (SpiritKind)(v & 7), Shots = (byte)(v >> 3 & 3), Mixer = (MixerKind)(v >> 5 & 7), Garnish = (Garnish)(v >> 8 & 15),
        };

        /// <summary>Same spirit, shots and mixer (garnish may differ).</summary>
        public bool SameDrink(MixSpec o) => Spirit == o.Spirit && Shots == o.Shots && Mixer == o.Mixer;
        public bool Equals(MixSpec o) => SameDrink(o) && Garnish == o.Garnish;
    }

    public static class Spirits
    {
        public static readonly SpiritKind[] Kinds = { SpiritKind.Gin, SpiritKind.Vodka, SpiritKind.Rum, SpiritKind.Whisky };
        public static readonly MixerKind[] Mixers = { MixerKind.Tonic, MixerKind.Cola, MixerKind.Lemonade, MixerKind.Soda, MixerKind.GingerBeer };
        public static readonly Garnish[] Garnishes = { Garnish.Ice, Garnish.Lime, Garnish.Lemon, Garnish.Mint };

        /// <summary>Shots in a 70 cl bottle (25 ml measures).</summary>
        public const int ShotsPerBottle = 28;
        /// <summary>Shots each spirits back bar can hold per spirit (two bottles on the optic).</summary>
        public const int ShotsPerBar = ShotsPerBottle * 2;
        /// <summary>How full the glass looks after a shot, and once a mixer's topped it up.</summary>
        public const float ShotFill = 0.1f, MixerFill = 0.85f;

        public static string Name(SpiritKind k) => k switch
        {
            SpiritKind.Gin => Loc.T("Gin"), SpiritKind.Vodka => Loc.T("Vodka"), SpiritKind.Rum => Loc.T("Rum"), SpiritKind.Whisky => Loc.T("Whisky"), _ => Loc.T("No spirit"),
        };

        public static string Name(MixerKind m) => m switch
        {
            MixerKind.Tonic => Loc.T("Tonic"), MixerKind.Cola => Loc.T("Cola"), MixerKind.Lemonade => Loc.T("Lemonade"),
            MixerKind.Soda => Loc.T("Soda"), MixerKind.GingerBeer => Loc.T("Ginger beer"), _ => Loc.T("Neat"),
        };

        public static string Name(Garnish g) => g switch
        {
            Garnish.Ice => Loc.T("Ice"), Garnish.Lime => Loc.T("Lime"), Garnish.Lemon => Loc.T("Lemon"), Garnish.Mint => Loc.T("Mint"), _ => "",
        };

        /// <summary>"Gin x2, tonic, ice, lime".</summary>
        public static string Describe(MixSpec m)
        {
            var sb = new StringBuilder();
            if (m.Spirit != SpiritKind.None) sb.Append(Name(m.Spirit)).Append(m.Shots > 1 ? $" x{m.Shots}" : "");
            if (m.Mixer != MixerKind.None) sb.Append(sb.Length > 0 ? ", " : "").Append(Name(m.Mixer).ToLowerInvariant());
            else if (m.Spirit != SpiritKind.None) sb.Append(Loc.T(" neat"));
            foreach (var g in Garnishes)
                if ((m.Garnish & g) != 0) sb.Append(", ").Append(Name(g).ToLowerInvariant());
            return sb.ToString();
        }

        /// <summary>The bottle on the optic.</summary>
        public static Color BottleColour(SpiritKind k) => k switch
        {
            SpiritKind.Gin => new Color(0.55f, 0.85f, 0.75f, 0.85f),
            SpiritKind.Vodka => new Color(0.85f, 0.9f, 0.95f, 0.8f),
            SpiritKind.Rum => new Color(0.6f, 0.32f, 0.1f, 0.9f),
            SpiritKind.Whisky => new Color(0.78f, 0.45f, 0.12f, 0.9f),
            _ => Color.grey,
        };

        /// <summary>The drink in the glass: mostly the mixer's colour.</summary>
        public static Color Colour(MixSpec m) => m.Mixer switch
        {
            MixerKind.Cola => new Color(0.22f, 0.09f, 0.04f, 0.95f),
            MixerKind.GingerBeer => new Color(0.88f, 0.72f, 0.4f, 0.85f),
            MixerKind.Lemonade or MixerKind.Soda or MixerKind.Tonic => new Color(0.92f, 0.95f, 0.9f, 0.45f),
            _ => m.Spirit == SpiritKind.Whisky || m.Spirit == SpiritKind.Rum ? new Color(0.72f, 0.4f, 0.1f, 0.9f) : new Color(0.9f, 0.93f, 0.95f, 0.5f),
        };

        public static int BottlePricePence(SpiritKind k) => k switch
        {
            SpiritKind.Gin => 1400, SpiritKind.Vodka => 1300, SpiritKind.Rum => 1400, SpiritKind.Whisky => 1800, _ => 1400,
        };

        /// <summary>What one drink costs the pub: the shots, the mixer and the bits.</summary>
        public static int CostPence(MixSpec m)
        {
            int cost = m.Shots * Mathf.RoundToInt(BottlePricePence(m.Spirit) / (float)ShotsPerBottle);
            if (m.Mixer != MixerKind.None) cost += 25;
            foreach (var g in Garnishes) if ((m.Garnish & g) != 0) cost += g == Garnish.Ice ? 2 : 10;
            return cost;
        }

        /// <summary>What punters expect to pay (pence, to 10p): £3.50 a shot (£4.50 for whisky), +£1 for a mixer, garnish adds a bit.</summary>
        public static int GoingRatePence(MixSpec m)
        {
            int shot = m.Spirit == SpiritKind.Whisky ? 450 : 350;
            int rate = shot + Mathf.Max(0, m.Shots - 1) * (shot - 100) + (m.Mixer != MixerKind.None ? 100 : 0);
            foreach (var g in Garnishes) if (g != Garnish.Ice && (m.Garnish & g) != 0) rate += 40;
            if ((m.Garnish & Garnish.Mint) != 0 && m.Shots >= 2) rate += 150; // a proper cocktail
            return Mathf.RoundToInt(rate / 10f) * 10;
        }

        /// <summary>Strength for show (tenths of a %): 25 ml shots of 40% topped up with ~150 ml of mixer.</summary>
        public static int AbvTenths(MixSpec m)
        {
            float spirit = m.Shots * 25f, total = spirit + (m.Mixer != MixerKind.None ? 150f : 0f);
            return Mathf.Clamp(Mathf.RoundToInt(total > 0f ? spirit * 400f / total : 0f), 1, 255);
        }

        /// <summary>How drunk one gets you compared with an ordinary pint (a single's about half).</summary>
        public static float Strength(MixSpec m) => Mathf.Clamp(m.Shots * 0.45f, 0.3f, 1.6f);

        /// <summary>The classics every pub starts with (names, recipes and prices).</summary>
        public static readonly List<(string name, MixSpec mix)> Classics = new()
        {
            ("Gin & Tonic", new MixSpec(SpiritKind.Gin, 1, MixerKind.Tonic, Garnish.Ice | Garnish.Lime)),
            ("Vodka Lemonade", new MixSpec(SpiritKind.Vodka, 1, MixerKind.Lemonade, Garnish.Ice)),
            ("Rum & Coke", new MixSpec(SpiritKind.Rum, 1, MixerKind.Cola, Garnish.Ice | Garnish.Lime)),
            ("Whisky & Ginger", new MixSpec(SpiritKind.Whisky, 1, MixerKind.GingerBeer, Garnish.Ice)),
            ("Double Whisky", new MixSpec(SpiritKind.Whisky, 2, MixerKind.None, Garnish.None)),
            ("Moscow Mule", new MixSpec(SpiritKind.Vodka, 2, MixerKind.GingerBeer, Garnish.Ice | Garnish.Lime)),
            ("Mojito", new MixSpec(SpiritKind.Rum, 2, MixerKind.Soda, Garnish.Ice | Garnish.Lime | Garnish.Mint)),
        };
    }
}
