using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Divider (Bolucu) - placed on one of a tile's lower edges. The tile's water
    /// doesn't cross it: it's shared EQUALLY between the two edges beside it (on the
    /// bottom edge: lower-left and lower-right), so each side gets half the debi.
    /// Use it to weaken the water. If one side is closed, the other gets it all.
    /// From the tile below, the divider is just a closed edge.
    /// Default recipe: 1 Wood + 1 Stone.
    ///
    /// Create via: Assets > Create > HexFluid > Items > Divider.
    /// </summary>
    [CreateAssetMenu(fileName = "Divider", menuName = "HexFluid/Items/Divider", order = 13)]
    public class SplitterItem : ItemDefinition
    {
        public override EdgeFlow GetEdgeFlow(HexCoord from, HexCoord to) => EdgeFlow.Split;

        private void Reset()
        {
            displayName = "Divider";
            placement = ItemPlacement.Edge;
            color = new Color(0.45f, 0.6f, 0.75f);
            recipe = new List<ResourceCost>
            {
                new ResourceCost { resource = ResourceType.Wood, amount = 1 },
                new ResourceCost { resource = ResourceType.Stone, amount = 1 },
            };
        }
    }
}
