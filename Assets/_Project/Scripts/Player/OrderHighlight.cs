using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Kitchen;
using UnityEngine;

namespace BarOwner.Player
{
    /// <summary>
    /// Your own screen only: while you're carrying a plate of food or a poured pint, whoever ordered it gets an
    /// outline in your colour so you can find them in a busy pub. A plate lights up the customers waiting for that
    /// dish; a pint lights up whoever's waiting for that drink (at their table, then at the bar). Added to the local
    /// player by PlayerAvatar.
    /// </summary>
    public class OrderHighlight : MonoBehaviour
    {
        private const float Width = 0.014f;
        private const int MaxShown = 3;

        private PlayerInteractor _interactor;
        private Material _material;
        private Color _colour;
        private readonly HashSet<Customer> _lit = new();
        private readonly HashSet<Customer> _want = new();
        private readonly List<(Customer c, float d)> _candidates = new();
        private float _nextCheck;

        public void Init(PlayerInteractor interactor, Material outline, Color colour)
        {
            _interactor = interactor;
            _material = outline;
            _colour = Color.Lerp(colour, Color.white, 0.25f);
        }

        private void Update()
        {
            if (_interactor == null || _material == null || Time.time < _nextCheck) return;
            _nextCheck = Time.time + 0.2f;

            _want.Clear();
            _candidates.Clear();
            var held = _interactor.Held;
            if (held != null)
            {
                Vector3 me = transform.position;
                if (held.TryGetComponent(out FoodItem food) && food.Kind == FoodKind.Plated)
                {
                    foreach (var c in Kitchen.Kitchen.WaitingOrders())
                        if (c != null && c.WantsFood == food.Dish) _candidates.Add((c, (c.transform.position - me).sqrMagnitude));
                }
                else if (held.TryGetComponent(out PintGlass glass) && !glass.IsEmpty && glass.Fill > 0.6f)
                {
                    foreach (var c in Customer.All)
                    {
                        if (c == null || !c.IsSpawned || c.WantsDrink != glass.Drink) continue;
                        bool waiting = c.IsWaitingAtTable || c.State == CustomerState.Ordering;
                        if (waiting) _candidates.Add((c, (c.transform.position - me).sqrMagnitude));
                    }
                }
                // The nearest few (a busy bar can have half a dozen lager drinkers waiting).
                _candidates.Sort((a, b) => a.d.CompareTo(b.d));
                for (int i = 0; i < _candidates.Count && i < MaxShown; i++) _want.Add(_candidates[i].c);
            }

            foreach (var c in _want)
                if (!_lit.Contains(c)) c.SetOrderHighlight(true, _material, _colour, Width);
            var off = new List<Customer>();
            foreach (var c in _lit)
                if (!_want.Contains(c)) off.Add(c);
            foreach (var c in off)
                if (c != null) c.SetOrderHighlight(false, _material, _colour, Width);
            _lit.Clear();
            foreach (var c in _want) _lit.Add(c);
        }

        private void OnDisable()
        {
            foreach (var c in _lit) if (c != null) c.SetOrderHighlight(false, _material, _colour, Width);
            _lit.Clear();
        }
    }
}
