using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Bridge — placed on an edge, funnels the upper tile's water: ALL of it goes down
    /// across this edge, and the tile's other directions are cut off. It never carries
    /// water uphill (only a pipe does): the lower tile's water flows on as if the
    /// bridge weren't there. Default recipe: 2 Wood.
    ///
    /// Create via: Assets > Create > HexFluid > Items > Bridge.
    /// </summary>
    [CreateAssetMenu(fileName = "Bridge", menuName = "HexFluid/Items/Bridge", order = 11)]
    public class BridgeItem : ItemDefinition
    {
        public override EdgeFlow GetEdgeFlow(HexCoord from, HexCoord to) => EdgeFlow.ForceDown;

        private void Reset()
        {
            displayName = "Bridge";
            placement = ItemPlacement.Edge;
            color = new Color(0.75f, 0.6f, 0.35f);
            recipe = new List<ResourceCost> { new ResourceCost { resource = ResourceType.Wood, amount = 2 } };
        }
    }
}