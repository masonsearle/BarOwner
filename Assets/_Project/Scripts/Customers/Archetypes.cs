using BarOwner.Bar;
using BarOwner.Events;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    /// <summary>The kinds of people who drink in your pub.</summary>
    public enum CustomerType : byte
    {
        Local = 0,
        Student = 1,
        OfficeWorker = 2,
        Pensioner = 3,
        Lad = 4,
        SportsFan = 5,
    }

    /// <summary>Personality numbers per customer type. 1 = average.</summary>
    public readonly struct CustomerTraits
    {
        public readonly string Name;
        public readonly float[] DrinkWeights; // lager, bitter, cider
        public readonly float Patience;
        public readonly float PriceTolerance;
        public readonly float DrinkTime;
        public readonly float Tips;
        public readonly float Rowdiness;      // 0..1 chance-ish of kicking off when drunk
        public readonly int MaxDrinks;
        public readonly float DrunkPerPint;   // how much each pint goes to their head (1 = paralytic)
        public readonly float Height;
        public readonly Color[] Outfits;

        public CustomerTraits(string name, float[] drinks, float patience, float tolerance, float drinkTime, float tips,
            float rowdiness, int maxDrinks, float drunkPerPint, float height, Color[] outfits)
        {
            Name = name; DrinkWeights = drinks; Patience = patience; PriceTolerance = tolerance; DrinkTime = drinkTime;
            Tips = tips; Rowdiness = rowdiness; MaxDrinks = maxDrinks; DrunkPerPint = drunkPerPint; Height = height; Outfits = outfits;
        }
    }

    public static class CustomerTypes
    {
        public static readonly CustomerType[] All =
        {
            CustomerType.Local, CustomerType.Student, CustomerType.OfficeWorker, CustomerType.Pensioner, CustomerType.Lad, CustomerType.SportsFan,
        };

        private static readonly CustomerTraits[] Table =
        {
            new("Local", new[] { 0.4f, 0.4f, 0.2f }, 1.0f, 1.0f, 1.0f, 1.0f, 0.10f, 3, 0.22f, 1.0f,
                new[] { new Color(0.45f, 0.35f, 0.25f), new Color(0.3f, 0.4f, 0.3f), new Color(0.5f, 0.5f, 0.55f) }),
            new("Student", new[] { 0.5f, 0.1f, 0.4f }, 0.9f, 0.85f, 0.8f, 0.5f, 0.30f, 4, 0.25f, 0.98f,
                new[] { new Color(0.9f, 0.5f, 0.15f), new Color(0.35f, 0.75f, 0.85f), new Color(0.85f, 0.3f, 0.6f) }),
            new(Loc.T("Office worker"), new[] { 0.5f, 0.2f, 0.3f }, 0.8f, 1.15f, 0.9f, 1.3f, 0.10f, 2, 0.2f, 1.0f,
                new[] { new Color(0.15f, 0.2f, 0.35f), new Color(0.3f, 0.3f, 0.32f), new Color(0.9f, 0.9f, 0.9f) }),
            new("Pensioner", new[] { 0.2f, 0.7f, 0.1f }, 1.4f, 0.9f, 1.4f, 0.8f, 0.0f, 2, 0.3f, 0.9f,
                new[] { new Color(0.6f, 0.52f, 0.4f), new Color(0.4f, 0.3f, 0.25f), new Color(0.5f, 0.55f, 0.45f) }),
            new("Lad", new[] { 0.7f, 0.1f, 0.2f }, 0.8f, 1.0f, 0.7f, 0.7f, 0.60f, 5, 0.22f, 1.07f,
                new[] { new Color(0.8f, 0.1f, 0.12f), new Color(0.1f, 0.3f, 0.8f), new Color(0.95f, 0.95f, 0.95f) }),
            new(Loc.T("Sports fan"), new[] { 0.75f, 0.15f, 0.1f }, 0.9f, 1.05f, 0.9f, 1.0f, 0.35f, 4, 0.22f, 1.03f,
                new[] { new Color(0.85f, 0.15f, 0.15f), new Color(0.1f, 0.55f, 0.2f), new Color(0.95f, 0.8f, 0.1f) }),
        };

        public static CustomerTraits Traits(CustomerType t) => Table[(int)t];

        /// <summary>How likely this type is to walk in at this hour, on this kind of night.</summary>
        public static float ArrivalWeight(CustomerType t, float hour, ThemeNight night)
        {
            bool lunch = hour >= 12f && hour < 14f, afternoon = hour >= 14f && hour < 17f, evening = hour >= 17f, late = hour >= 19.5f;
            float w = t switch
            {
                CustomerType.Local => 0.6f,
                CustomerType.Student => late ? 1.0f : evening ? 0.7f : 0.25f,
                CustomerType.OfficeWorker => lunch ? 0.9f : hour >= 17f && hour < 20f ? 1.0f : 0.15f,
                CustomerType.Pensioner => lunch || afternoon ? 1.0f : 0.15f,
                CustomerType.Lad => late ? 1.0f : evening ? 0.4f : 0.1f,
                CustomerType.SportsFan => 0.25f,
                _ => 0.5f,
            };
            w *= night switch
            {
                ThemeNight.Quiz => t == CustomerType.Student ? 2f : t == CustomerType.Pensioner ? 1.6f : t == CustomerType.Lad ? 0.6f : 1f,
                ThemeNight.Karaoke => t == CustomerType.Student ? 2f : t == CustomerType.Lad ? 1.5f : t == CustomerType.Pensioner ? 0.5f : 1f,
                ThemeNight.LiveMusic => t == CustomerType.Student || t == CustomerType.Local ? 1.5f : 1f,
                ThemeNight.Sports => t == CustomerType.SportsFan ? 5f : t == CustomerType.Lad ? 2f : t == CustomerType.Pensioner ? 0.5f : 1f,
                _ => 1f,
            };
            return w;
        }

        public static CustomerType Pick(float hour, ThemeNight night)
        {
            float total = 0f;
            foreach (var t in All) total += ArrivalWeight(t, hour, night);
            float roll = Random.value * total;
            foreach (var t in All)
            {
                roll -= ArrivalWeight(t, hour, night);
                if (roll <= 0f) return t;
            }
            return CustomerType.Local;
        }

        /// <summary>
        /// How much this type fancies a drink of this style tonight: their lager / ale / cider weights (bitter, pale
        /// ale, IPA and stout all count as ale) blended with the theme night's.
        /// </summary>
        public static float StyleWeight(CustomerType t, ThemeNight night, DrinkStyle style)
        {
            if (style == DrinkStyle.Spirit)
            {
                // Spirits and mixers: a bit of everyone's taste, less often than a pint (each mixed drink is one option of many).
                float sum = 0f;
                for (int f = 0; f < 3; f++) sum += Traits(t).DrinkWeights[f] * ThemeNights.DrinkWeights(night)[f];
                return sum / 3f * 0.5f;
            }
            int family = style == DrinkStyle.Lager ? 0 : style == DrinkStyle.Cider ? 2 : 1;
            return Traits(t).DrinkWeights[family] * ThemeNights.DrinkWeights(night)[family];
        }
    }
}
