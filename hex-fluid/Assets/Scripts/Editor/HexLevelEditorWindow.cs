#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace HexFluid.EditorTools
{
    /// <summary>
    /// The level generator tool. Open via: Window > HexFluid > Level Editor.
    ///
    /// Workflow:
    ///   1. Assign (or create) a LevelData asset at the top.
    ///   2. Pick a Paint Mode in the toolbar.
    ///   3. Left-click hexes in the 2D grid to paint tiles / roles / resources.
    ///   4. Click an EDGE (the line between two hexes) to toggle barricades.
    ///   5. Hit Validate to confirm the level is playable, then Save.
    ///
    /// Everything writes straight into the LevelData asset, so the same asset
    /// you edit here is what HexBoard plays at runtime. Add new paint modes by
    /// extending the PaintMode enum and the ApplyPaint switch.
    /// </summary>
    public class HexLevelEditorWindow : EditorWindow
    {
        private LevelData level;

        private enum PaintMode
        {
            AddRemoveTile,
            SetRole,
            SetResource,
            SetModel,
            Barricade,
            Tutorial,
            BossTiles,
        }

        private PaintMode mode = PaintMode.AddRemoveTile;

        // paint parameters
        private TileRole paintRole = TileRole.Source;
        private ResourceType paintResource = ResourceType.Wood;
        private int paintResourceAmount = 3;
        private int paintModelIndex = -1;

        // view
        private Vector2 pan = new Vector2(320, 260);
        private float cellSize = 26f; // pixels, editor-space hex radius
        private Vector2 scroll;

        // Draw the grid the way the game camera sees the board, so left/right and
        // up/down here match the game. Without it the grid is drawn +X right, +Z
        // down, which is mirrored when the camera looks at the board from the +Z side.
        private bool matchGameCamera = true;
        private bool _flipX, _flipY;
        private readonly List<string> _problems = new();

        [MenuItem("Window/HexFluid/Level Editor")]
        public static void Open()
        {
            var w = GetWindow<HexLevelEditorWindow>("Hex Level Editor");
            w.minSize = new Vector2(640, 480);
        }

        void OnGUI()
        {
            DrawToolbar();
            if (level == null)
            {
                EditorGUILayout.HelpBox(
                    "Assign a LevelData asset to begin. " +
                    "Create one via Assets > Create > HexFluid > Level.",
                    MessageType.Info);
                return;
            }

            DrawBossControls();
            DrawPaintControls();
            UpdateViewFlip();
            DrawCanvas();
            HandleCanvasInput();
            DrawFooter();
        }

        // ---------------------------------------------------------------

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            EditorGUILayout.LabelField("Level:", GUILayout.Width(40));
            var newLevel = (LevelData)EditorGUILayout.ObjectField(level, typeof(LevelData), false);
            if (newLevel != level) { level = newLevel; if (level) level.BuildLookups(); }

            GUILayout.FlexibleSpace();

            if (GUILayout.Button("Validate", EditorStyles.toolbarButton, GUILayout.Width(70)))
                RunValidation();
            if (GUILayout.Button("Save", EditorStyles.toolbarButton, GUILayout.Width(50)))
                SaveLevel();
            if (GUILayout.Button("Clear Board", EditorStyles.toolbarButton, GUILayout.Width(90)))
                if (EditorUtility.DisplayDialog("Clear Board", "Remove all tiles and edges?", "Yes", "Cancel"))
                    ClearBoard();
            EditorGUILayout.EndHorizontal();
        }

        /// <summary>Boss level on/off and which boss prefab it spawns.</summary>
        private void DrawBossControls()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            EditorGUI.BeginChangeCheck();
            bool isBoss = EditorGUILayout.ToggleLeft(
                new GUIContent("Boss level", "This level is a boss puzzle: its boss is spawned when the level starts."),
                level.isBoss, EditorStyles.boldLabel, GUILayout.Width(100));
            BossBehaviour boss;
            using (new EditorGUI.DisabledScope(!isBoss))
                boss = (BossBehaviour)EditorGUILayout.ObjectField(
                    new GUIContent("Boss", "Prefab with a BossBehaviour (e.g. EmptyBoss) on its root."),
                    level.boss, typeof(BossBehaviour), false);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(level, "Edit Boss");
                level.isBoss = isBoss;
                level.boss = boss;
                EditorUtility.SetDirty(level);
            }
            EditorGUILayout.EndHorizontal();

            if (level.isBoss && level.boss == null)
                EditorGUILayout.HelpBox("Boss level without a boss: assign a boss prefab, or it plays like a normal level.", MessageType.Warning);
        }

        private void DrawPaintControls()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            mode = (PaintMode)GUILayout.Toolbar((int)mode, new[]
            {
                "Tile", "Role", "Resource", "Model", "Barricade", "Tutorial", "Boss"
            });

            switch (mode)
            {
                case PaintMode.AddRemoveTile:
                    EditorGUILayout.LabelField("Left-click empty = add tile. Left-click tile = remove.");
                    break;
                case PaintMode.SetRole:
                    paintRole = (TileRole)EditorGUILayout.EnumPopup("Role to paint", paintRole);
                    break;
                case PaintMode.SetResource:
                    DrawResourceButtons();
                    paintResourceAmount = EditorGUILayout.IntField("Amount", paintResourceAmount);
                    break;
                case PaintMode.SetModel:
                    EditorGUILayout.LabelField($"Model palette size: {level.tileModels.Count} (-1 = default)");
                    paintModelIndex = EditorGUILayout.IntSlider("Model index", paintModelIndex, -1,
                        Mathf.Max(0, level.tileModels.Count - 1));
                    break;
                case PaintMode.Barricade:
                    EditorGUILayout.LabelField("Click the line BETWEEN two tiles to toggle a barricade.");
                    break;
                case PaintMode.Tutorial:
                    DrawTutorialControls();
                    break;
                case PaintMode.BossTiles:
                    DrawBossTileControls();
                    break;
            }

            EditorGUILayout.BeginHorizontal();
            cellSize = EditorGUILayout.Slider("Zoom", cellSize, 14f, 50f);
            if (GUILayout.Button("Recenter", GUILayout.Width(80)))
                pan = new Vector2(position.width * 0.5f, position.height * 0.5f);
            EditorGUILayout.EndHorizontal();
            matchGameCamera = EditorGUILayout.ToggleLeft(
                new GUIContent("Match game camera", "Show the grid as the Main Camera sees the board, so what you paint on the left is on the left in the game."),
                matchGameCamera);
            EditorGUILayout.EndVertical();
        }

        // ---------------------------------------------------------------
        // Canvas drawing
        // ---------------------------------------------------------------

        private Rect _canvasRect;

        private void DrawCanvas()
        {
            _canvasRect = GUILayoutUtility.GetRect(100f, 100000f, 200f, 100000f,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUI.Box(_canvasRect, GUIContent.none);

            Handles.BeginGUI();

            // Draw existing tiles.
            foreach (var t in level.tiles)
            {
                Vector2 c = HexToScreen(t.coord);
                if (!_canvasRect.Contains(c)) continue;
                DrawHex(c, cellSize, RoleColor(t.role), true);

                // coord label (small)
                var st = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
                st.normal.textColor = Color.black;
                GUI.Label(new Rect(c.x - 20, c.y - 8, 40, 16), $"{t.coord.q},{t.coord.r}", st);

                // resource marker: a coloured square with its letter (W / S / M) and amount, under the coords
                if (t.resource != ResourceType.None)
                {
                    var r = new Rect(c.x - 9, c.y + 4, 18, 11);
                    EditorGUI.DrawRect(r, ResourceColor(t.resource));
                    var rs = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 8 };
                    rs.normal.textColor = Color.white;
                    GUI.Label(r, $"{ResourceLetter(t.resource)}{t.resourceAmount}", rs);
                }
            }

            // Draw barricades/walls on edges.
            foreach (var e in level.edges)
            {
                Vector2 ca = HexToScreen(e.a);
                Vector2 cb = HexToScreen(e.b);
                Vector2 mid = (ca + cb) * 0.5f;
                Handles.color = e.state == EdgeState.Wall ? Color.gray : new Color(0.55f, 0.27f, 0.07f);
                // draw a thick perpendicular bar at the shared edge
                Vector2 dir = (cb - ca).normalized;
                Vector2 perp = new Vector2(-dir.y, dir.x) * (cellSize * 0.5f);
                Handles.DrawAAPolyLine(5f, mid - perp, mid + perp);
            }

            if (mode == PaintMode.Tutorial) DrawTutorialOverlay();
            if (mode == PaintMode.BossTiles || (level.bossTiles != null && level.bossTiles.Count > 0 && level.isBoss)) DrawBossTileOverlay();

            Handles.EndGUI();
        }

        private void DrawHex(Vector2 center, float radius, Color fill, bool outline)
        {
            Vector3[] pts = new Vector3[7];
            for (int i = 0; i < 6; i++)
            {
                // flat-top: first corner at 0 deg (flat edges on top and bottom)
                float ang = Mathf.Deg2Rad * (60 * i);
                pts[i] = new Vector3(center.x + radius * Mathf.Cos(ang),
                                     center.y + radius * Mathf.Sin(ang), 0);
            }
            pts[6] = pts[0];

            Handles.color = fill;
            Handles.DrawAAConvexPolygon(pts);
            if (outline)
            {
                Handles.color = Color.black;
                Handles.DrawAAPolyLine(2f, pts);
            }
        }

        private Color RoleColor(TileRole role) => role switch
        {
            TileRole.Source => new Color(0.3f, 0.6f, 1f),
            TileRole.Goal => new Color(0.3f, 1f, 0.5f),
            TileRole.City => new Color(1f, 0.5f, 0.3f),
            TileRole.Resource => new Color(0.8f, 0.8f, 0.4f),
            _ => new Color(0.85f, 0.85f, 0.85f),
        };

        /// <summary>Marker colour per resource. Add a case when you add a resource.</summary>
        private static Color ResourceColor(ResourceType r) => r switch
        {
            ResourceType.Wood => new Color(0.45f, 0.3f, 0.12f),
            ResourceType.Stone => new Color(0.4f, 0.4f, 0.4f),
            ResourceType.Metal => new Color(0.2f, 0.45f, 0.65f),
            _ => new Color(0.75f, 0.65f, 0.1f),
        };

        private static string ResourceLetter(ResourceType r) =>
            r == ResourceType.None ? "" : r.ToString().Substring(0, 1);

        /// <summary>One button per resource (None = clear), drawn in its marker colour.</summary>
        private void DrawResourceButtons()
        {
            EditorGUILayout.BeginHorizontal();
            foreach (ResourceType r in System.Enum.GetValues(typeof(ResourceType)))
            {
                var old = GUI.backgroundColor;
                GUI.backgroundColor = r == ResourceType.None ? Color.white : ResourceColor(r) * 1.6f;
                bool on = GUILayout.Toggle(paintResource == r, r.ToString(), EditorStyles.miniButton);
                GUI.backgroundColor = old;
                if (on) paintResource = r;
            }
            EditorGUILayout.EndHorizontal();
        }

        // ---------------------------------------------------------------
        // Tutorial tab: the level's TutorialData, its steps, and picking
        // the tiles a step points at by clicking them in the grid.
        // ---------------------------------------------------------------

        private int _tutStep;
        private Vector2 _tutScroll;
        private SerializedObject _tutSO;

        private void DrawTutorialControls()
        {
            // Which tutorial this level plays.
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            var tut = (TutorialData)EditorGUILayout.ObjectField(
                new GUIContent("Tutorial", "Played when this level starts. Empty = no tutorial."),
                level.tutorial, typeof(TutorialData), false);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(level, "Set Tutorial");
                level.tutorial = tut;
                EditorUtility.SetDirty(level);
                _tutStep = 0;
            }
            if (level.tutorial == null && GUILayout.Button("New", GUILayout.Width(50)))
                CreateTutorialForLevel();
            EditorGUILayout.EndHorizontal();

            if (level.tutorial == null)
            {
                EditorGUILayout.HelpBox("This level has no tutorial. Press New to make one (it starts with the usual steps: cities, graveyard, a harvest, the Start button).", MessageType.Info);
                return;
            }

            if (_tutSO == null || _tutSO.targetObject != level.tutorial) _tutSO = new SerializedObject(level.tutorial);
            _tutSO.Update();

            EditorGUILayout.PropertyField(_tutSO.FindProperty("isFirstTutorial"),
                new GUIContent("Is First Tutorial", "Only the first tutorial shows the steps ticked 'Only In First Tutorial' (e.g. the Start button)."));

            EditorGUILayout.PropertyField(_tutSO.FindProperty("introduces"),
                new GUIContent("Introduces", "Resources this tutorial brings into the game. Items made only of introduced resources are on the table from this level on."), true);

            var steps = _tutSO.FindProperty("steps");
            _tutStep = Mathf.Clamp(_tutStep, 0, Mathf.Max(0, steps.arraySize - 1));

            _tutScroll = EditorGUILayout.BeginScrollView(_tutScroll, GUILayout.Height(Mathf.Clamp(position.height * 0.42f, 150f, 420f)));
            int remove = -1, moveUp = -1, moveDown = -1;
            bool first = level.tutorial.isFirstTutorial;
            for (int i = 0; i < steps.arraySize; i++)
            {
                var step = steps.GetArrayElementAtIndex(i);
                bool selected = i == _tutStep;
                bool skipped = !first && step.FindPropertyRelative("onlyInFirstTutorial").boolValue;

                var old = GUI.backgroundColor;
                if (selected) GUI.backgroundColor = new Color(1f, 0.85f, 0.4f);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                GUI.backgroundColor = old;

                EditorGUILayout.BeginHorizontal();
                var focus = step.FindPropertyRelative("focus");
                string title = $"{i + 1}. {(TutorialFocus)focus.enumValueIndex}" + (skipped ? "   (skipped: not the first tutorial)" : "");
                if (GUILayout.Toggle(selected, title, EditorStyles.boldLabel) && !selected) { _tutStep = i; GUI.FocusControl(null); }
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(i == 0))
                    if (GUILayout.Button("▲", EditorStyles.miniButtonLeft, GUILayout.Width(24))) moveUp = i;
                using (new EditorGUI.DisabledScope(i == steps.arraySize - 1))
                    if (GUILayout.Button("▼", EditorStyles.miniButtonMid, GUILayout.Width(24))) moveDown = i;
                if (GUILayout.Button("✕", EditorStyles.miniButtonRight, GUILayout.Width(24))) remove = i;
                EditorGUILayout.EndHorizontal();

                if (selected)
                {
                    EditorGUILayout.PropertyField(step.FindPropertyRelative("text"));
                    EditorGUILayout.PropertyField(focus);
                    var f = (TutorialFocus)focus.enumValueIndex;
                    if (f == TutorialFocus.Tiles)
                    {
                        var tiles = step.FindPropertyRelative("tiles");
                        EditorGUILayout.BeginHorizontal();
                        EditorGUILayout.LabelField("Tiles", TilesLabel(tiles), EditorStyles.wordWrappedLabel);
                        if (tiles.arraySize > 0 && GUILayout.Button("Clear", GUILayout.Width(50))) tiles.ClearArray();
                        EditorGUILayout.EndHorizontal();
                        EditorGUILayout.LabelField("Click tiles in the grid below to add / remove them.", EditorStyles.miniLabel);
                    }
                    else if (f == TutorialFocus.SceneObject)
                        EditorGUILayout.PropertyField(step.FindPropertyRelative("sceneObjectName"), new GUIContent("Object Name"));
                    else if (f == TutorialFocus.Item)
                    {
                        EditorGUILayout.PropertyField(step.FindPropertyRelative("item"));
                        EditorGUILayout.LabelField("Lights up this item's recipe paper. In the text: {item} = its name, {recipe} = its cost.", EditorStyles.wordWrappedMiniLabel);
                    }
                    else if (f == TutorialFocus.Resource)
                    {
                        EditorGUILayout.PropertyField(step.FindPropertyRelative("resource"));
                        EditorGUILayout.LabelField("Lights up every tile with this resource. In the text: {resource} = its name.", EditorStyles.wordWrappedMiniLabel);
                    }

                    EditorGUILayout.PropertyField(step.FindPropertyRelative("advance"));
                    EditorGUILayout.PropertyField(step.FindPropertyRelative("onlyInFirstTutorial"));
                    EditorGUILayout.PropertyField(step.FindPropertyRelative("cameraFocus"));

                    if ((TutorialAdvance)step.FindPropertyRelative("advance").enumValueIndex == TutorialAdvance.HarvestFocusedTile
                        && !(f == TutorialFocus.Tiles && HasResourceTile(step.FindPropertyRelative("tiles")))
                        && !(f == TutorialFocus.Resource && HasResource((ResourceType)step.FindPropertyRelative("resource").intValue)))
                        EditorGUILayout.HelpBox("'Harvest Focused Tile' needs Focus = Tiles with at least one resource tile in the list, or Focus = Resource with that resource on the board.", MessageType.Warning);
                    var adv = (TutorialAdvance)step.FindPropertyRelative("advance").enumValueIndex;
                    bool usesItem = adv == TutorialAdvance.TakeItem || adv == TutorialAdvance.PlaceItem;
                    if (usesItem && f != TutorialFocus.Item) EditorGUILayout.PropertyField(step.FindPropertyRelative("item"));
                    if ((f == TutorialFocus.Item || usesItem) && step.FindPropertyRelative("item").objectReferenceValue == null)
                        EditorGUILayout.HelpBox("Pick the item.", MessageType.Warning);
                    if (adv == TutorialAdvance.PlaceItem && (f != TutorialFocus.Tiles || step.FindPropertyRelative("tiles").arraySize < 2))
                        EditorGUILayout.HelpBox("'Place Item' needs Focus = Tiles with the two tiles on either side of the edge.", MessageType.Warning);
                }
                else
                {
                    string text = step.FindPropertyRelative("text").stringValue;
                    EditorGUILayout.LabelField(string.IsNullOrEmpty(text) ? "(no text)" : text, EditorStyles.wordWrappedMiniLabel);
                }
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndScrollView();

            if (remove >= 0) { steps.DeleteArrayElementAtIndex(remove); _tutStep = Mathf.Max(0, Mathf.Min(_tutStep, steps.arraySize - 1)); }
            if (moveUp > 0) { steps.MoveArrayElement(moveUp, moveUp - 1); if (_tutStep == moveUp) _tutStep--; }
            if (moveDown >= 0 && moveDown < steps.arraySize - 1) { steps.MoveArrayElement(moveDown, moveDown + 1); if (_tutStep == moveDown) _tutStep++; }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("+ Add Step"))
            {
                steps.arraySize++;
                var s = steps.GetArrayElementAtIndex(steps.arraySize - 1);
                s.FindPropertyRelative("text").stringValue = "";
                s.FindPropertyRelative("tiles").ClearArray();
                s.FindPropertyRelative("onlyInFirstTutorial").boolValue = false;
                _tutStep = steps.arraySize - 1;
            }
            if (GUILayout.Button("Reset To Default Steps", GUILayout.Width(170)) &&
                EditorUtility.DisplayDialog("Reset tutorial", "Replace every step with the default walkthrough (cities, graveyard, a harvest, the Start button)?", "Reset", "Cancel"))
            {
                _tutSO.ApplyModifiedProperties();
                Undo.RecordObject(level.tutorial, "Reset Tutorial");
                level.tutorial.FillWithDefaultSteps();
                EditorUtility.SetDirty(level.tutorial);
                _tutSO.Update();
                _tutStep = 0;
            }
            EditorGUILayout.EndHorizontal();

            _tutSO.ApplyModifiedProperties();
        }

        private static string TilesLabel(SerializedProperty tiles)
        {
            if (tiles.arraySize == 0) return "(none yet)";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < tiles.arraySize; i++)
            {
                var t = tiles.GetArrayElementAtIndex(i);
                if (i > 0) sb.Append("  ");
                sb.Append('(').Append(t.FindPropertyRelative("q").intValue).Append(',').Append(t.FindPropertyRelative("r").intValue).Append(')');
            }
            return sb.ToString();
        }

        private bool HasResourceTile(SerializedProperty tiles)
        {
            for (int i = 0; i < tiles.arraySize; i++)
            {
                var t = tiles.GetArrayElementAtIndex(i);
                var d = level.GetTile(new HexCoord(t.FindPropertyRelative("q").intValue, t.FindPropertyRelative("r").intValue));
                if (d != null && d.resource != ResourceType.None) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------
        // Boss tab: the tiles the boss works on, picked in order (the Jester
        // swaps them round: the 1st goes to the last one's spot, the 2nd to
        // the 1st's...).
        // ---------------------------------------------------------------

        /// <summary>Boss Tile colours: the level's Jester's own, else the built-in set.</summary>
        private Color BossTileColor(int i)
        {
            var jester = level.boss as JesterBoss;
            if (jester != null && jester.tileColors != null && jester.tileColors.Count > 0)
                return jester.tileColors[i % jester.tileColors.Count];
            return JesterBoss.DefaultTileColors[i % JesterBoss.DefaultTileColors.Length];
        }

        /// <summary>How many places round the swap goes after the previewed number of moves.</summary>
        private int BossPreviewShift()
        {
            var j = level.boss as JesterBoss;
            int start = j != null ? j.startShift : 0;
            int perMove = j != null ? j.shiftPerMove : 1;
            return start + _bossPreviewMoves * perMove;
        }

        private int _bossPreviewMoves = 1;

        /// <summary>The Watchmaker visits the Boss Tiles in order instead of swapping them.</summary>
        private bool IsWatchBoss => level.boss is WatchBoss;

        private void DrawBossTileControls()
        {
            var list = level.bossTiles;
            EditorGUILayout.LabelField("Click tiles in the order you want them. Click a picked tile again to take it out.", EditorStyles.wordWrappedLabel);
            if (IsWatchBoss)
                EditorGUILayout.LabelField("The Watchmaker goes round these tiles in this order, one step per move, then starts again at 1. If the target still has its resource when the player moves on, he smashes it. On Start he smashes the target whatever it is. Source, goal and city tiles are never smashed. The filled tile is the target after 'Preview after moves'.", EditorStyles.wordWrappedMiniLabel);
            else EditorGUILayout.LabelField("Outline = the tile's own colour. Filled middle = the colour of the Boss Tile that comes here ('←4': tile 4 lands here); in the game this is a column of light. At the start every tile stays put; every move turns the swap one more place round.", EditorStyles.wordWrappedMiniLabel);
            _bossPreviewMoves = EditorGUILayout.IntSlider(new GUIContent("Preview after moves", "Show the swap as it would be after this many moves."),
                                                          _bossPreviewMoves, 0, Mathf.Max(1, list.Count - 1));

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"Picked: {list.Count}", GUILayout.Width(80));
            for (int i = 0; i < list.Count; i++)
            {
                var old = GUI.backgroundColor;
                GUI.backgroundColor = BossTileColor(i);
                GUILayout.Label($"{i + 1}: {list[i].q},{list[i].r}", EditorStyles.miniButton, GUILayout.Width(62));
                GUI.backgroundColor = old;
            }
            GUILayout.FlexibleSpace();
            if (list.Count > 0 && GUILayout.Button("Clear", GUILayout.Width(50)))
            {
                Undo.RecordObject(level, "Clear Boss Tiles");
                list.Clear();
                EditorUtility.SetDirty(level);
            }
            EditorGUILayout.EndHorizontal();

            if (!level.isBoss) EditorGUILayout.HelpBox("Tick 'Boss level' above: these tiles only do something on a boss level.", MessageType.Info);
            else if (!(level.boss is JesterBoss) && !IsWatchBoss) EditorGUILayout.HelpBox("This level's boss isn't the Jester: it may not use these tiles.", MessageType.Info);
            if (list.Count == 1 && !IsWatchBoss) EditorGUILayout.HelpBox("Pick at least 2 tiles to have something to swap.", MessageType.Warning);
        }

        private void ApplyBossTileClick(HexCoord c)
        {
            if (!level.HasTile(c)) { ShowNotification(new GUIContent("No tile there.")); return; }
            Undo.RecordObject(level, "Pick Boss Tile");
            if (!level.bossTiles.Remove(c)) level.bossTiles.Add(c);
            EditorUtility.SetDirty(level);
        }

        /// <summary>
        /// Each Boss Tile, like in the game: an outline in its own colour, and the middle filled
        /// with the colour of the Boss Tile that comes here ("←4": tile 4 lands here), as it is after
        /// the 'Preview after moves' number of moves.
        /// </summary>
        private void DrawBossTileOverlay()
        {
            var list = level.bossTiles;
            int n = list.Count;
            if (n == 0) return;
            int shift = BossPreviewShift();
            bool full = mode == PaintMode.BossTiles;

            for (int i = 0; i < n; i++)
            {
                Vector2 p = HexToScreen(list[i]);
                if (!_canvasRect.Contains(p)) continue;
                int arriving = (((i + shift) % n) + n) % n;   // same as JesterBoss.ArrivingAt

                // The light column: the colour of the tile that comes here.
                Color c = BossTileColor(arriving);
                bool lit = true;
                if (IsWatchBoss)
                {
                    c = ((WatchBoss)level.boss).targetColor;
                    lit = i == _bossPreviewMoves % n;         // only the target is lit
                    arriving = i;                             // nothing swaps: just this tile's place in the order
                }
                Handles.color = new Color(c.r, c.g, c.b, !lit ? 0f : full ? 0.75f : 0.5f);
                var hex = new Vector3[6];
                for (int k = 0; k < 6; k++)
                {
                    float ang = Mathf.Deg2Rad * (60 * k);
                    hex[k] = new Vector3(p.x + cellSize * 0.55f * Mathf.Cos(ang), p.y + cellSize * 0.55f * Mathf.Sin(ang), 0f);
                }
                Handles.DrawAAConvexPolygon(hex);

                DrawHexOutline(p, cellSize * 0.92f, BossTileColor(i), full ? 4f : 3f);      // its own colour

                var st = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = full ? 12 : 10 };
                st.normal.textColor = Color.white;
                GUI.Label(new Rect(p.x - 24, p.y - 9, 48, 18), arriving == i ? $"{i + 1}" : $"{i + 1} ←{arriving + 1}", st);   // this tile, and who comes here
            }
        }

        private void DrawHexOutline(Vector2 center, float radius, Color color, float width)
        {
            var pts = new Vector3[7];
            for (int i = 0; i < 6; i++)
            {
                float ang = Mathf.Deg2Rad * (60 * i);
                pts[i] = new Vector3(center.x + radius * Mathf.Cos(ang), center.y + radius * Mathf.Sin(ang), 0f);
            }
            pts[6] = pts[0];
            Handles.color = color;
            Handles.DrawAAPolyLine(width, pts);
        }

        private bool HasResource(ResourceType type)
        {
            if (type == ResourceType.None || level.tiles == null) return false;
            foreach (var t in level.tiles) if (t != null && t.resource == type) return true;
            return false;
        }

        private void CreateTutorialForLevel()
        {
            string levelPath = AssetDatabase.GetAssetPath(level);
            string folder = string.IsNullOrEmpty(levelPath) ? "Assets" : System.IO.Path.GetDirectoryName(levelPath).Replace('\\', '/');
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{level.name}_Tutorial.asset");

            var tut = CreateInstance<TutorialData>();
            tut.FillWithDefaultSteps();
            AssetDatabase.CreateAsset(tut, path);

            Undo.RecordObject(level, "Create Tutorial");
            level.tutorial = tut;
            EditorUtility.SetDirty(level);
            AssetDatabase.SaveAssets();
            _tutStep = 0;
            ShowNotification(new GUIContent("Tutorial created"));
        }

        /// <summary>Clicking a tile adds it to / removes it from the selected step (Focus = Tiles).</summary>
        private void ApplyTutorialClick(HexCoord c)
        {
            var tut = level.tutorial;
            if (tut == null || tut.steps.Count == 0) return;
            if (!level.HasTile(c)) return;
            _tutStep = Mathf.Clamp(_tutStep, 0, tut.steps.Count - 1);
            var step = tut.steps[_tutStep];
            if (step.focus != TutorialFocus.Tiles)
            {
                ShowNotification(new GUIContent($"Step {_tutStep + 1} focuses on {step.focus}.\nSet its Focus to Tiles to pick tiles."));
                return;
            }

            Undo.RecordObject(tut, "Pick Tutorial Tile");
            if (!step.tiles.Remove(c)) step.tiles.Add(c);
            EditorUtility.SetDirty(tut);
            _tutSO?.Update();
        }

        /// <summary>Marks what the selected step points at: a gold ring on each of its tiles.</summary>
        private void DrawTutorialOverlay()
        {
            var tut = level.tutorial;
            if (tut == null || tut.steps.Count == 0) return;
            var step = tut.steps[Mathf.Clamp(_tutStep, 0, tut.steps.Count - 1)];

            var coords = new List<HexCoord>();
            switch (step.focus)
            {
                case TutorialFocus.Tiles: coords.AddRange(step.tiles); break;
                case TutorialFocus.Cities: foreach (var t in level.tiles) if (t.role == TileRole.City) coords.Add(t.coord); break;
                case TutorialFocus.Graveyards: foreach (var t in level.tiles) if (t.role == TileRole.Goal) coords.Add(t.coord); break;
                case TutorialFocus.Sources: foreach (var t in level.tiles) if (t.role == TileRole.Source) coords.Add(t.coord); break;
                case TutorialFocus.Resource: step.GetFocusTiles(level, coords); break;
            }

            var gold = new Color(1f, 0.78f, 0.1f);
            foreach (var c in coords)
            {
                Vector2 p = HexToScreen(c);
                if (!_canvasRect.Contains(p)) continue;
                var pts = new Vector3[7];
                for (int i = 0; i < 6; i++)
                {
                    float ang = Mathf.Deg2Rad * (60 * i);
                    pts[i] = new Vector3(p.x + cellSize * 0.86f * Mathf.Cos(ang), p.y + cellSize * 0.86f * Mathf.Sin(ang), 0f);
                }
                pts[6] = pts[0];
                Handles.color = gold;
                Handles.DrawAAPolyLine(5f, pts);
                if (!level.HasTile(c))
                {
                    Handles.color = Color.red;
                    Handles.DrawAAPolyLine(3f, pts[0], pts[3]);
                }
            }

            var st = new GUIStyle(EditorStyles.boldLabel);
            st.normal.textColor = gold;
            string where = step.focus switch
            {
                TutorialFocus.StartButton => " → the Start button (in the scene)",
                TutorialFocus.SceneObject => $" → scene object '{step.sceneObjectName}'",
                TutorialFocus.Item => step.item != null ? $" → the {step.item.DisplayName} recipe paper (in the scene)" : " → (no item picked)",
                TutorialFocus.Resource => $" → every {step.resource} tile",
                TutorialFocus.None => " → nothing highlighted",
                _ => "",
            };
            GUI.Label(new Rect(_canvasRect.x + 8, _canvasRect.y + 6, _canvasRect.width - 16, 20),
                $"Tutorial step {_tutStep + 1}: {step.focus}{where}", st);
        }

        // ---------------------------------------------------------------
        // Screen <-> hex mapping (editor-space, pixels)
        // ---------------------------------------------------------------

        /// <summary>
        /// Works out which way the game camera looks at the board: if the camera's
        /// right points along the board's -X, the grid is drawn mirrored left/right;
        /// if its up points along +Z, mirrored up/down. Uses the scene's Main Camera
        /// and HexBoard; draws unflipped if either is missing.
        /// </summary>
        private void UpdateViewFlip()
        {
            _flipX = _flipY = false;
            if (!matchGameCamera) return;

            Camera cam = Camera.main;
            if (cam == null) return;
            var board = Object.FindFirstObjectByType<HexBoard>();
            Transform space = board != null ? board.transform : null;

            Vector3 right = space != null ? space.InverseTransformDirection(cam.transform.right) : cam.transform.right;
            Vector3 up = space != null ? space.InverseTransformDirection(cam.transform.up) : cam.transform.up;
            _flipX = right.x < 0f;   // board +X shows on the left of the screen
            _flipY = up.z > 0f;      // board +Z shows towards the top (the canvas draws +Z downward)
        }

        private Vector2 HexToScreen(HexCoord c)
        {
            float x = cellSize * (1.5f * c.q);
            float y = cellSize * (Mathf.Sqrt(3f) / 2f * c.q + Mathf.Sqrt(3f) * c.r);
            if (_flipX) x = -x;
            if (_flipY) y = -y;
            return new Vector2(_canvasRect.x + pan.x + x, _canvasRect.y + pan.y + y);
        }

        private HexCoord ScreenToHex(Vector2 p)
        {
            float lx = p.x - _canvasRect.x - pan.x;
            float ly = p.y - _canvasRect.y - pan.y;
            if (_flipX) lx = -lx;
            if (_flipY) ly = -ly;
            float qf = (2f / 3f * lx) / cellSize;
            float rf = (-1f / 3f * lx + Mathf.Sqrt(3f) / 3f * ly) / cellSize;
            return RoundHex(qf, rf);
        }

        private HexCoord RoundHex(float qf, float rf)
        {
            float sf = -qf - rf;
            int rq = Mathf.RoundToInt(qf), rr = Mathf.RoundToInt(rf), rs = Mathf.RoundToInt(sf);
            float dq = Mathf.Abs(rq - qf), dr = Mathf.Abs(rr - rf), ds = Mathf.Abs(rs - sf);
            if (dq > dr && dq > ds) rq = -rr - rs;
            else if (dr > ds) rr = -rq - rs;
            return new HexCoord(rq, rr);
        }

        // ---------------------------------------------------------------
        // Input
        // ---------------------------------------------------------------

        private void HandleCanvasInput()
        {
            Event e = Event.current;
            if (!_canvasRect.Contains(e.mousePosition)) return;

            // Pan with middle mouse or alt+left.
            if (e.type == EventType.MouseDrag && (e.button == 2 || (e.button == 0 && e.alt)))
            {
                pan += e.delta; Repaint(); e.Use(); return;
            }

            // Zoom with scroll.
            if (e.type == EventType.ScrollWheel)
            {
                cellSize = Mathf.Clamp(cellSize - e.delta.y, 14f, 50f);
                Repaint(); e.Use(); return;
            }

            if (e.type == EventType.MouseDown && e.button == 0 && !e.alt)
            {
                if (mode == PaintMode.Barricade) ApplyEdgeClick(e.mousePosition);
                else if (mode == PaintMode.Tutorial) ApplyTutorialClick(ScreenToHex(e.mousePosition));
                else if (mode == PaintMode.BossTiles) ApplyBossTileClick(ScreenToHex(e.mousePosition));
                else ApplyTileClick(ScreenToHex(e.mousePosition));
                e.Use();
                Repaint();
            }
        }

        private void ApplyTileClick(HexCoord c)
        {
            Undo.RecordObject(level, "Edit Hex Level");
            var tile = level.GetTile(c);

            switch (mode)
            {
                case PaintMode.AddRemoveTile:
                    if (tile == null) level.tiles.Add(new HexTileData(c));
                    else RemoveTile(c);
                    break;

                case PaintMode.SetRole:
                    if (tile == null) { tile = new HexTileData(c); level.tiles.Add(tile); }
                    tile.role = paintRole;
                    break;

                case PaintMode.SetResource:
                    if (tile == null) { tile = new HexTileData(c); level.tiles.Add(tile); }
                    tile.resource = paintResource;
                    tile.resourceAmount = paintResourceAmount;
                    if (paintResource != ResourceType.None) tile.role = TileRole.Resource;
                    break;

                case PaintMode.SetModel:
                    if (tile == null) { tile = new HexTileData(c); level.tiles.Add(tile); }
                    tile.modelIndex = paintModelIndex;
                    break;
            }

            level.BuildLookups();
            EditorUtility.SetDirty(level);
        }

        private void RemoveTile(HexCoord c)
        {
            level.tiles.RemoveAll(t => t.coord == c);
            // also drop edges touching this tile
            level.edges.RemoveAll(e => e.a == c || e.b == c);
        }

        private void ApplyEdgeClick(Vector2 mouse)
        {
            // Find the closest tile, then the neighbor whose shared-edge midpoint
            // is nearest the click. Toggle a barricade there.
            HexCoord center = ScreenToHex(mouse);
            if (!level.HasTile(center)) return;

            float best = float.MaxValue;
            HexCoord bestNeighbor = center;
            bool found = false;

            for (int d = 0; d < 6; d++)
            {
                var n = center.Neighbor(d);
                if (!level.HasTile(n)) continue;
                Vector2 mid = (HexToScreen(center) + HexToScreen(n)) * 0.5f;
                float dist = Vector2.Distance(mid, mouse);
                if (dist < best) { best = dist; bestNeighbor = n; found = true; }
            }

            if (!found) return;
            Undo.RecordObject(level, "Toggle Barricade");
            var cur = level.GetEdge(center, bestNeighbor);
            level.SetEdge(center, bestNeighbor,
                cur == EdgeState.Barricade ? EdgeState.Open : EdgeState.Barricade);
            EditorUtility.SetDirty(level);
        }

        // ---------------------------------------------------------------

        private void DrawFooter()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField($"Tiles: {level.tiles.Count}   Edges: {level.edges.Count}",
                EditorStyles.miniLabel);
            if (_problems.Count > 0)
            {
                foreach (var p in _problems)
                    EditorGUILayout.HelpBox(p, MessageType.Warning);
            }
            EditorGUILayout.EndVertical();
        }

        private void RunValidation()
        {
            bool ok = level.Validate(_problems);
            if (ok) ShowNotification(new GUIContent("Level is playable ✔"));
            Repaint();
        }

        private void SaveLevel()
        {
            if (!level.Validate(_problems))
            {
                if (!EditorUtility.DisplayDialog("Level has problems",
                    "This level failed validation. Save anyway?", "Save", "Cancel"))
                    return;
            }
            EditorUtility.SetDirty(level);
            AssetDatabase.SaveAssets();
            ShowNotification(new GUIContent("Saved"));
        }

        private void ClearBoard()
        {
            Undo.RecordObject(level, "Clear Board");
            level.tiles.Clear();
            level.edges.Clear();
            level.BuildLookups();
            EditorUtility.SetDirty(level);
            Repaint();
        }
    }
}
#endif