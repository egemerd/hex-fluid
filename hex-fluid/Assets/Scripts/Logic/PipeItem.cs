using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Pipe - placed on one of a tile's 3 upper edges (towards the neighbours up the
    /// board, against the flow). It lifts that tile's water one tile up, into the
    /// neighbour across the edge, even though that's uphill:
    ///
    ///     [B]  upper tile: gets water from A through the pipe
    ///      |   pipe
    ///     [A]  lower tile
    ///
    /// Unlike a bridge it is NOT a funnel (Lift, not Force): A's water still flows
    /// downhill as normal too; the pipe only adds the one uphill step. That's all it
    /// does. Every edge is an upper edge of the tile below it, so wherever you click,
    /// the pipe is turned to run from the lower tile up to the upper one
    /// (EdgeItemPlacer does that, like it turns a tunnel).
    /// Default recipe: 1 Metal.
    ///
    /// Create via: Assets > Create > HexFluid > Items > Pipe.
    /// </summary>
    [CreateAssetMenu(fileName = "Pipe", menuName = "HexFluid/Items/Pipe", order = 13)]
    public class PipeItem : ItemDefinition
    {
        /// <summary>From the lower tile (where it was placed) up to the upper one: Lift. Anything else: no effect.</summary>
        public override EdgeFlow GetEdgeFlow(PlacedItem placed, HexCoord from, HexCoord to) =>
            from == placed.a && to == placed.b ? EdgeFlow.Lift : EdgeFlow.Default;

        private void Reset()
        {
            displayName = "Pipe";
            placement = ItemPlacement.Edge;
            color = new Color(0.55f, 0.58f, 0.62f);
            recipe = new List<ResourceCost> { new ResourceCost { resource = ResourceType.Metal, amount = 1 } };
        }
    }
}
