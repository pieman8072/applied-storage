using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace AppliedStorage
{
    /// <summary>
    /// A smart cable (<c>smartcable-{normal|dense}-{conn}</c>): knows how many channels run through it and lights that
    /// many strands on each of its arms (a dense smart cable lights one strand per 4 channels). The strands are an
    /// extra glowing mesh from <c>shapes/block/smartcable-lights-{kind}.json</c>, elements <c>L{FACE}{i}</c>.
    /// </summary>
    public class BlockEntitySmartCable : BlockEntity, INetworkNode
    {
        public const int Strands = 8;

        /// <summary>Channels running through this cable.</summary>
        public int Channels { get; private set; }
        /// <summary>Most channels this cable can carry (0 = no limit).</summary>
        public int Capacity { get; private set; }
        /// <summary>Strands lit on each arm (0..8).</summary>
        public int Lit { get; private set; }

        public BlockPos NodePos => Pos;

        // Meshes by (block id, lit strands); shared by every smart cable on this client.
        private static readonly ConcurrentDictionary<(int, int), MeshData> meshes = new ConcurrentDictionary<(int, int), MeshData>();

        public static void ClearMeshCache() => meshes.Clear();

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            NodeHelper.Register(api, this);
        }

        /// <summary>
        /// Strands to light for <paramref name="channels"/>: a smart cable shows one per channel, a dense one one per 4
        /// (scaled by the channel multiplier, so a full cable always lights all 8).
        /// </summary>
        public static int StrandsFor(int channels, bool dense, int multiplier)
        {
            if (channels <= 0) return 0;
            int full = (dense ? 32 : 8) * Math.Max(1, multiplier);
            return Math.Min(Strands, (int)Math.Ceiling(channels * (double)Strands / full));
        }

        public void OnNetworkUpdated(StorageNetwork net)
        {
            bool dense = (Block as BlockCable)?.Dense ?? false;
            int ch = net?.ChannelsAt(Pos) ?? 0;
            int cap = net == null || net.Multiplier == 0 ? 0 : StorageNetwork.Capacity((INetworkBlock)Block, net.Multiplier);
            int lit = StrandsFor(ch, dense, net?.Multiplier ?? 1);
            if (ch == Channels && cap == Capacity && lit == Lit) return;
            Channels = ch;
            Capacity = cap;
            Lit = lit;
            MarkDirty(true);
        }

        public override void OnBlockRemoved()
        {
            NodeHelper.Unregister(Api, this);
            base.OnBlockRemoved();
        }

        public override void OnBlockUnloaded()
        {
            NodeHelper.Unregister(Api, this);
            base.OnBlockUnloaded();
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetInt("channels", Channels);
            tree.SetInt("capacity", Capacity);
            tree.SetInt("lit", Lit);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            int oldLit = Lit;
            Channels = tree.GetInt("channels");
            Capacity = tree.GetInt("capacity");
            Lit = Math.Max(0, Math.Min(Strands, tree.GetInt("lit")));
            if (worldForResolving?.Side == EnumAppSide.Client && oldLit != Lit && Api != null)
            {
                Api.World.BlockAccessor.MarkBlockDirty(Pos);
            }
        }

        /// <summary>The overlay element names for a connection code and number of lit strands.</summary>
        public static string[] LitElements(string conn, int lit)
        {
            var names = new List<string>();
            if (lit <= 0 || string.IsNullOrEmpty(conn) || conn == "none") return names.ToArray();
            foreach (char c in conn)
            {
                char face = char.ToUpperInvariant(c);
                for (int i = 0; i < Math.Min(lit, Strands); i++) names.Add($"L{face}{i}");
            }
            return names.ToArray();
        }

        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator)
        {
            Block block = Block;
            if (Lit > 0 && block is BlockCable cable && Api is ICoreClientAPI capi)
            {
                MeshData mesh = meshes.GetOrAdd((block.Id, Lit), _ => BuildMesh(capi, cable, Lit, tessThreadTesselator));
                if (mesh != null) mesher.AddMeshData(mesh);
            }
            return false; // the cable itself is drawn as usual
        }

        private static MeshData BuildMesh(ICoreClientAPI capi, BlockCable cable, int lit, ITesselatorAPI tess)
        {
            try
            {
                string kind = cable.Dense ? "dense" : "normal";
                Shape shape = Shape.TryGet(capi, new AssetLocation(AppliedStorageModSystem.ModId, $"shapes/block/smartcable-lights-{kind}.json"));
                if (shape == null) return null;
                string[] names = LitElements(cable.Variant["conn"], lit);
                if (names.Length == 0) return null;
                tess.TesselateShape("appliedstorage-smartcable", shape, out MeshData mesh, tess.GetTextureSource(cable),
                    null, 255, 0, 0, null, names);
                return mesh;
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[appliedstorage] Could not build smart cable lights: {0}", e.Message);
                return null;
            }
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            dsc.AppendLine(Capacity > 0
                ? Lang.Get("appliedstorage:info-cable-channels", Channels, Capacity)
                : Lang.Get("appliedstorage:info-cable-channels-nolimit", Channels));
        }
    }
}
