using System;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>What a tutorial step points the camera and the spotlight at.</summary>
    public enum TutorialFocus
    {
        None = 0,          // just the text, nothing highlighted
        Tiles = 1,         // the tiles listed in the step (q, r)
        Cities = 2,        // every City tile of the level
        Graveyards = 3,    // every Goal tile (the graveyard the water has to reach)
        Sources = 4,       // every Source tile (where the water comes from)
        StartButton = 5,   // the button on the table that sets the water off
        SceneObject = 6,   // any object in the scene, found by its name
        Item = 7,          // an item's recipe paper on the table (pick the item asset)
        Resource = 8,      // every tile of one resource on the board (wood, stone, metal...)
    }

    /// <summary>What the player does to move on to the next step.</summary>
    public enum TutorialAdvance
    {
        Click = 0,               // left click anywhere
        HarvestFocusedTile = 1,  // harvest one of the step's tiles (only those can be clicked)
        PressStartButton = 2,    // press the Start button: the tutorial ends and the water starts
        TakeItem = 3,            // click the step's item on the table to pick it up
        PlaceItem = 4,           // put the step's item on the edge between the step's first two tiles
    }

    /// <summary>One step: where to look, what to say, and what the player must do to go on.</summary>
    [Serializable]
    public class TutorialStep
    {
        [Tooltip("The text shown at the bottom of the screen (or at the top, if the highlighted thing is down there).")]
        [TextArea(2, 6)] public string text = "";

        [Tooltip("What the camera turns to and the spotlight lights up.")]
        public TutorialFocus focus = TutorialFocus.Tiles;

        [Tooltip("Focus = Tiles: the tiles to highlight, as (q, r). Easiest to pick in Window > HexFluid > Level Editor > Tutorial.")]
        public List<HexCoord> tiles = new List<HexCoord>();

        [Tooltip("Focus = Scene Object: the name of the object in the scene to highlight.")]
        public string sceneObjectName = "";

        [Tooltip("Focus = Item, or Take Item / Place Item: which item (Barricade, Bridge, Pipe, Tile Mover...). Focus = Item lights up its stand on the table.\n" +
                 "In the text, {item} is replaced by its name and {recipe} by what it costs (e.g. 1 Metal + 1 Wood).")]
        public ItemDefinition item;

        [Tooltip("Focus = Resource: every tile with this resource on the board gets lit up.\n" +
                 "In the text, {resource} is replaced by its name. With 'Harvest Focused Tile', harvesting any of them goes on.")]
        public ResourceType resource = ResourceType.Wood;

        [Tooltip("What the player does to go on.\n" +
                 "Click: left click anywhere.\n" +
                 "Harvest Focused Tile: harvest one of this step's tiles (other clicks do nothing).\n" +
                 "Press Start Button: press the Start button; the tutorial ends and the water starts.\n" +
                 "Take Item: click this step's Item on its stand (harvest what it costs in an earlier step).\n" +
                 "Place Item: put this step's Item on the edge between the first two Tiles (a see-through copy shows where).")]
        public TutorialAdvance advance = TutorialAdvance.Click;

        [Tooltip("Show this step only when the tutorial is ticked 'Is First Tutorial' (e.g. the Start button, explained once at the very beginning of the game).")]
        public bool onlyInFirstTutorial = false;

        [Tooltip("How far the camera pushes in on the target. 0 = it doesn't move, 1 = all the way.")]
        [Range(0f, 1f)] public float cameraFocus = 0.6f;

        /// <summary>The board tiles this step points at (Tiles: its list; Resource: every tile with that resource).</summary>
        public void GetFocusTiles(LevelData level, List<HexCoord> into)
        {
            if (focus == TutorialFocus.Tiles) { if (tiles != null) into.AddRange(tiles); }
            else if (focus == TutorialFocus.Resource && level != null && level.tiles != null)
                foreach (var t in level.tiles)
                    if (t != null && t.resource == resource && resource != ResourceType.None) into.Add(t.coord);
        }

        /// <summary>The text with {item}, {recipe} and {resource} filled in.</summary>
        public string FormattedText()
        {
            string s = text ?? "";
            if (s.IndexOf('{') < 0) return s;
            if (item != null)
            {
                s = s.Replace("{item}", item.DisplayName);
                var sb = new System.Text.StringBuilder();
                foreach (var c in item.recipe)
                {
                    if (sb.Length > 0) sb.Append(" + ");
                    sb.Append(c.amount).Append(' ').Append(c.resource);
                }
                s = s.Replace("{recipe}", sb.ToString());
            }
            return s.Replace("{resource}", resource.ToString());
        }
    }

    /// <summary>
    /// An interactive tutorial: a list of steps. Each one turns the camera to something
    /// (cities, the graveyard, chosen tiles, the Start button...), dims the rest of the
    /// screen around it, shows a text, and waits for the player (a click, a harvest, or
    /// the Start button).
    ///
    /// Attach it to a level (Level asset > Tutorial, or in the Level Editor window) and it
    /// plays when that level starts (see TutorialDirector). Any number of levels can have
    /// their own tutorial.
    ///
    /// Create via: Assets > Create > HexFluid > Tutorial.
    /// </summary>
    [CreateAssetMenu(fileName = "NewTutorial", menuName = "HexFluid/Tutorial", order = 1)]
    public class TutorialData : ScriptableObject
    {
        [Tooltip("The very first tutorial of the game. Steps ticked 'Only In First Tutorial' (like the Start button) are shown only when this is on.")]
        public bool isFirstTutorial = true;

        [Tooltip("Resources this tutorial brings into the game. From its level on, the items made only of resources introduced so far are on the table (see ItemUnlocks).")]
        public List<ResourceType> introduces = new List<ResourceType>();

        [Tooltip("The steps, in order.")]
        public List<TutorialStep> steps = new List<TutorialStep>();

        /// <summary>The steps that are actually shown (skips the first-tutorial-only ones when this isn't the first).</summary>
        public IEnumerable<TutorialStep> ActiveSteps()
        {
            foreach (var s in steps)
                if (s != null && (isFirstTutorial || !s.onlyInFirstTutorial))
                    yield return s;
        }

        /// <summary>Fills in the usual first-level walkthrough: cities, graveyard, a harvest, the Start button.</summary>
        public void FillWithDefaultSteps()
        {
            steps = new List<TutorialStep>
            {
                new TutorialStep
                {
                    focus = TutorialFocus.Cities,
                    text = "These are the cities. The water must NEVER reach them.",
                    advance = TutorialAdvance.Click,
                },
                new TutorialStep
                {
                    focus = TutorialFocus.Graveyards,
                    text = "This is the graveyard. Lead the water here to win.",
                    advance = TutorialAdvance.Click,
                },
                new TutorialStep
                {
                    focus = TutorialFocus.Tiles,
                    text = "Harvest this tile: click it to collect its resources.",
                    advance = TutorialAdvance.HarvestFocusedTile,
                },
                new TutorialStep
                {
                    focus = TutorialFocus.StartButton,
                    text = "When you are ready, press this button to set the water off.",
                    advance = TutorialAdvance.Click,
                    onlyInFirstTutorial = true,
                    cameraFocus = 0.45f,
                },
            };
        }

        private void Reset() => FillWithDefaultSteps();
    }
}
