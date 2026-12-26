using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Which items the player has met so far. A tutorial lists the resources it brings
    /// into the game (TutorialData.introduces); from its level on, they count as known.
    /// An item is on the table once every resource in its recipe is known:
    ///   StartTutorial brings Wood       -> Barricade
    ///   Rock Tutorial brings Stone      -> + Bridge, Tunnel
    ///   Metal Tutorial brings Metal     -> + Pipe, Enchanted Axe
    ///
    /// It's worked out from the level order (LevelManager.levels), not from what was
    /// played, so restarting, skipping a tutorial or jumping between levels always shows
    /// the right items.
    ///
    /// Setup: one in the scene (it is on the HexBoard object). The items' stands
    /// (CraftPaper) ask it; without one in the scene every item is always there.
    /// </summary>
    public class ItemUnlocks : MonoBehaviour
    {
        [Tooltip("Auto-found if empty.")]
        public LevelManager levels;

        [Tooltip("For testing: every item is on the table in every level.")]
        public bool unlockEverything = false;

        private readonly HashSet<ResourceType> _known = new HashSet<ResourceType>();
        private int _started = -1;       // the level on the board (-1 = none has been built yet)
        private int _knownFor = -1;      // the level _known was worked out for

        private void Awake()
        {
            if (levels == null) levels = FindFirstObjectByType<LevelManager>();
        }

        private void OnEnable()
        {
            if (levels != null) levels.LevelStarted += OnLevelStarted;
        }

        private void OnDisable()
        {
            if (levels != null) levels.LevelStarted -= OnLevelStarted;
        }

        private void OnLevelStarted(int index, LevelData level)
        {
            _started = index;
            WarnIfUnknown(level);
        }

        /// <summary>Has every resource this item is made of been introduced by now?</summary>
        public bool IsUnlocked(ItemDefinition item)
        {
            if (unlockEverything || levels == null || item == null) return true;
            Refresh();
            foreach (var c in item.recipe)
                if (c.amount > 0 && !_known.Contains(c.resource)) return false;
            return true;
        }

        /// <summary>Everything the tutorials up to (and including) this level bring in.</summary>
        private void Refresh()
        {
            int now = _started >= 0 ? _started : levels.CurrentIndex;   // before the first level is built: the one about to be
            if (now == _knownFor) return;
            _knownFor = now;
            _known.Clear();
            for (int i = 0; i <= now && i < levels.levels.Count; i++)
            {
                var tutorial = levels.levels[i] != null ? levels.levels[i].tutorial : null;
                if (tutorial != null) _known.UnionWith(tutorial.introduces);
            }
        }

        /// <summary>A resource on the board that no tutorial has brought in yet: its items would be missing.</summary>
        private void WarnIfUnknown(LevelData level)
        {
            if (unlockEverything || level == null) return;
            Refresh();
            var warned = new HashSet<ResourceType>();
            foreach (var t in level.tiles)
                if (t != null && t.resource != ResourceType.None && !_known.Contains(t.resource) && warned.Add(t.resource))
                    Debug.LogWarning($"ItemUnlocks: level '{level.name}' has {t.resource}, but no tutorial up to it introduces {t.resource}, so its items aren't on the table. Add it to a tutorial's 'Introduces' list.", level);
        }
    }
}
