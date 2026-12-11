using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Keeps count of the pickaxe budget players DIDN'T use. Breaking less is rewarded:
    /// for now the count is only kept (later it turns into an advantage on boss levels).
    ///
    /// Per level, the best saving is remembered (replaying a level can't farm it), in
    /// PlayerPrefs so it survives restarts. LevelManager records it on every win.
    /// </summary>
    public static class PickBank
    {
        private const string Prefix = "HexFluid.SavedPicks.";

        /// <summary>Fires when a level's best saving goes up.</summary>
        public static event System.Action Changed;

        /// <summary>The most pickaxes ever left over when this level was won.</summary>
        public static int Best(string levelName) => PlayerPrefs.GetInt(Prefix + levelName, 0);

        /// <summary>Records a win with 'saved' pickaxes left. Returns true if it beat the level's best.</summary>
        public static bool Record(string levelName, int saved)
        {
            if (string.IsNullOrEmpty(levelName) || saved <= Best(levelName)) return false;
            PlayerPrefs.SetInt(Prefix + levelName, saved);
            PlayerPrefs.Save();
            Changed?.Invoke();
            return true;
        }

        /// <summary>Saved pickaxes over a set of levels (e.g. LevelManager.levels).</summary>
        public static int Total(IEnumerable<LevelData> levels)
        {
            int sum = 0;
            if (levels == null) return 0;
            foreach (var l in levels) if (l != null) sum += Best(l.name);
            return sum;
        }

        /// <summary>Forgets every saving for these levels.</summary>
        public static void Reset(IEnumerable<LevelData> levels)
        {
            if (levels == null) return;
            foreach (var l in levels) if (l != null) PlayerPrefs.DeleteKey(Prefix + l.name);
            PlayerPrefs.Save();
            Changed?.Invoke();
        }
    }
}
