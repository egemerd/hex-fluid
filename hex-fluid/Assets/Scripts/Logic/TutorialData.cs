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
    }

    /// <summary>What the player does to move on to the next step.</summary>
    public enum TutorialAdvance
    {
        Click = 0,               // left click anywhere
        HarvestFocusedTile = 1,  // harvest one of the step's tiles (only those can be clicked)
        PressStartButton = 2,    // press the Start button: the tutorial ends and the water starts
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

        [Tooltip("What the player does to go on.\n" +
                 "Click: left click anywhere.\n" +
                 "Harvest Focused Tile: harvest one of this step's tiles (other clicks do nothing).\n" +
                 "Press Start Button: press the Start button; the tutorial ends and the water starts.")]
        public TutorialAdvance advance = TutorialAdvance.Click;

        [Tooltip("Show this step only when the tutorial is ticked 'Is First Tutorial' (e.g. the Start button, explained once at the very beginning of the game).")]
        public bool onlyInFirstTutorial = false;

        [Tooltip("How far the camera pushes in on the target. 0 = it doesn't move, 1 = all the way.")]
        [Range(0f, 1f)] public float cameraFocus = 0.6f;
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
