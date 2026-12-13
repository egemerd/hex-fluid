using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Tile Mover - picks up a Blank tile and puts it down somewhere else:
    ///
    ///     1. Click a blank tile (no role, no resource, nothing built on its edges):
    ///        it lifts off the board.
    ///     2. Click an empty spot that touches at least one other tile: it flies over
    ///        and lands there. Right-click (or clicking its old spot) puts it back
    ///        without using the item.
    ///
    /// It never touches the water rules itself: the board simply has a tile in a new
    /// place, and the water flows over the new layout when the Start button is pressed.
    /// Only usable before the water starts. TileMoveTool does the clicking and the
    /// preview (EdgeItemPlacer leaves this item to it).
    /// Default recipe: 1 Metal + 1 Wood.
    ///
    /// Create via: Assets > Create > HexFluid > Items > Tile Mover.
    /// </summary>
    [CreateAssetMenu(fileName = "TileMover", menuName = "HexFluid/Items/Tile Mover", order = 14)]
    public class TileMoverItem : ItemDefinition
    {
        /// <summary>A tile this item may pick up: a plain Blank tile with no resource on it.</summary>
        public static bool IsMovableKind(HexTileData t) =>
            t != null && t.role == TileRole.Blank && t.resource == ResourceType.None;

        private void Reset()
        {
            displayName = "Tile Mover";
            placement = ItemPlacement.Tile;
            color = new Color(0.62f, 0.55f, 0.45f);
            recipe = new List<ResourceCost>
            {
                new ResourceCost { resource = ResourceType.Metal, amount = 1 },
                new ResourceCost { resource = ResourceType.Wood, amount = 1 },
            };
        }
    }
}
