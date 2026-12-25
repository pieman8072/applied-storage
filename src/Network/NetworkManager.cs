using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AppliedStorage
{
    /// <summary>Block entities that show their network status (controller, drive, terminals).</summary>
    public interface INetworkNode
    {
        BlockPos NodePos { get; }
        /// <summary>Called on the server after the network around the block may have changed (net may be null).</summary>
        void OnNetworkUpdated(StorageNetwork net);
    }

    /// <summary>
    /// Server-side cache of networks. Any change to a network block marks everything dirty; networks are then rebuilt
    /// the next time they are asked for, and every loaded device hears about its (new) network within half a second.
    /// </summary>
    public class NetworkManager
    {
        private readonly ICoreServerAPI sapi;
        private readonly Dictionary<BlockPos, StorageNetwork> byPos = new Dictionary<BlockPos, StorageNetwork>();
        private readonly HashSet<INetworkNode> nodes = new HashSet<INetworkNode>();
        private bool cacheDirty = true;
        private bool nodesDirty = true;

        /// <summary>Counts rebuilds (self-test).</summary>
        public int Version { get; private set; }

        public NetworkManager(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
            sapi.Event.RegisterGameTickListener(_ => UpdateNodesIfDirty(), 500);
            sapi.Event.ChunkColumnLoaded += (coord, _) => OnColumnLoaded(coord.X, coord.Y);
        }

        /// <summary>
        /// Plain cables have no block entity, so a chunk with nothing but cables says nothing when it loads. If a network
        /// stopped at that chunk's edge, it has to be walked again.
        /// </summary>
        public void OnColumnLoaded(int chunkX, int chunkZ)
        {
            if (cacheDirty) return;
            foreach (StorageNetwork net in byPos.Values)
            {
                if (net.UnloadedColumns.Count > 0 && net.UnloadedColumns.Contains((chunkX, chunkZ)))
                {
                    MarkDirty();
                    return;
                }
            }
        }

        public void MarkDirty()
        {
            cacheDirty = true;
            nodesDirty = true;
        }

        public void Register(INetworkNode node)
        {
            nodes.Add(node);
            MarkDirty();
        }

        public void Unregister(INetworkNode node)
        {
            nodes.Remove(node);
            MarkDirty();
        }

        /// <summary>The network containing <paramref name="pos"/>, or null.</summary>
        public StorageNetwork GetNetwork(BlockPos pos)
        {
            if (cacheDirty)
            {
                byPos.Clear();
                cacheDirty = false;
                Version++;
            }
            if (byPos.TryGetValue(pos, out StorageNetwork net)) return net;
            net = StorageNetwork.Build(sapi.World.BlockAccessor, pos, AppliedStorageModSystem.Config);
            if (net == null) return null;
            foreach (BlockPos p in net.Members) byPos[p] = net;
            return net;
        }

        /// <summary>Rebuilds now and tells every device (normally done by the tick).</summary>
        public void UpdateNodesIfDirty()
        {
            if (!nodesDirty) return;
            nodesDirty = false;
            foreach (INetworkNode node in new List<INetworkNode>(nodes))
            {
                node.OnNetworkUpdated(GetNetwork(node.NodePos));
            }
        }
    }
}
