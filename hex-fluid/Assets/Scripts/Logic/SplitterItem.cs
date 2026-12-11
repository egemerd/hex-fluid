using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Divider (Bolucu) - placed ON a tile. Straight down is shut: the water that
    /// reaches the tile is halved and sent lower-left and lower-right at once
    /// (8 in -> 4 + 4). Use it to weaken the water and spread it over two branches.
    /// If one side is closed (off the board, a wall, standing stone) the other side
    /// gets it all; both closed = it pools on the tile.
    /// Default recipe: 1 Wood + 1 Stone.
    ///
    /// Create via: Assets > Create > HexFluid > Items > Divider.
    /// </summary>
    [CreateAssetMenu(fileName = "Divider", menuName = "HexFluid/Items/Divider", order = 13)]
    public class SplitterItem : ItemDefinition
    {
        public override TileFlow GetTileFlow(PlacedItem placed) => TileFlow.Split;

        private void Reset()
        {
            displayName = "Bölücü";
            placement = ItemPlacement.Tile;
            color = new Color(0.45f, 0.6f, 0.75f);
            recipe = new List<ResourceCost>
            {
                new ResourceCost { resource = ResourceType.Wood, amount = 1 },
                new ResourceCost { resource = ResourceType.Stone, amount = 1 },
            };
        }
    }
}
