using System;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// What items cost. Choosing an item to build with is free (it only needs CanUse());
    /// the recipe is spent from the PlayerInventory when one is actually placed (Use()).
    /// Items picked back up off the board go into a small stock, and the next one placed
    /// comes from there first, so moving an item never costs anything.
    ///
    /// Put it on your board object (or any object). It finds the inventory itself.
    /// </summary>
    public class ItemCrafting : MonoBehaviour
    {
        public PlayerInventory inventory;

        private readonly Dictionary<ItemDefinition, int> _owned = new Dictionary<ItemDefinition, int>();

        /// <summary>Fires when an item is placed or picked back up.</summary>
        public event Action Changed;

        private void Awake()
        {
            if (inventory == null) inventory = FindObjectOfType<PlayerInventory>();
        }

        /// <summary>Everything picked back up and not placed again yet: item -> how many.</summary>
        public IReadOnlyDictionary<ItemDefinition, int> Stock => _owned;

        public int Owned(ItemDefinition def) =>
            def != null && _owned.TryGetValue(def, out var n) ? n : 0;

        public bool CanCraft(ItemDefinition def)
        {
            if (def == null || inventory == null) return false;
            foreach (var c in def.recipe)
                if (inventory.Get(c.resource) < c.amount) return false;
            return true;
        }

        /// <summary>How many could be made from the resources held right now.</summary>
        public int Affordable(ItemDefinition def)
        {
            if (def == null || inventory == null) return 0;
            int n = 99;                                          // a free item: "plenty"
            foreach (var c in def.recipe)
                n = Mathf.Min(n, inventory.Get(c.resource) / Mathf.Max(1, c.amount));
            return n;
        }

        /// <summary>How many could be placed right now: the stock, plus what the resources are enough for.</summary>
        public int Usable(ItemDefinition def) => Owned(def) + Affordable(def);

        /// <summary>Is there one to place: in the stock, or enough resources to make it?</summary>
        public bool CanUse(ItemDefinition def) => Owned(def) > 0 || CanCraft(def);

        /// <summary>One was placed: take it from the stock, or if there's none, spend its recipe.</summary>
        public bool Use(ItemDefinition def)
        {
            if (Owned(def) > 0) _owned[def] = Owned(def) - 1;
            else if (CanCraft(def))
                foreach (var c in def.recipe) inventory.TrySpend(c.resource, c.amount);
            else return false;
            Changed?.Invoke();
            return true;
        }

        /// <summary>Put one back in the stock (e.g. when you pick a placed item up).</summary>
        public void Add(ItemDefinition def, int count = 1)
        {
            if (def == null || count <= 0) return;
            _owned[def] = Owned(def) + count;
            Changed?.Invoke();
        }

        /// <summary>Empty the whole stock (e.g. when a new level starts).</summary>
        public void Clear()
        {
            _owned.Clear();
            Changed?.Invoke();
        }
    }
}
