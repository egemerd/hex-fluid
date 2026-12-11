using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Chute (Oluk) - placed on one of a tile's three lower edges (lower-left,
    /// straight down or lower-right; the player picks which). ALL the water that
    /// reaches that tile goes out through it, in that one direction. Nothing is lost,
    /// only the direction changes. One chute per tile.
    ///
    /// It works one way only: from the tile it was placed on ('a') to the tile below
    /// ('b'). Seen from the tile below it's an ordinary open edge.
    /// Default recipe: 1 Stone.
    ///
    /// Create via: Assets > Create > HexFluid > Items > Chute.
    /// </summary>
    [CreateAssetMenu(fileName = "Chute", menuName = "HexFluid/Items/Chute", order = 14)]
    public class ChuteItem : ItemDefinition
    {
        public override EdgeFlow GetEdgeFlow(PlacedItem placed, HexCoord from, HexCoord to) =>
            placed != null && from == placed.a && to == placed.b ? EdgeFlow.Force : EdgeFlow.Default;

        private void Reset()
        {
            displayName = "Oluk";
            placement = ItemPlacement.Edge;
            color = new Color(0.55f, 0.75f, 0.95f);
            recipe = new List<ResourceCost> { new ResourceCost { resource = ResourceType.Stone, amount = 1 } };
        }
    }
}
