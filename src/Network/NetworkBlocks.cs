using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace AppliedStorage
{
    public enum NetRole { Cable, Controller, Drive, Terminal }

    /// <summary>Any block that joins a storage network.</summary>
    public interface INetworkBlock
    {
        NetRole Role { get; }
        /// <summary>Dense cable (carries more channels).</summary>
        bool Dense { get; }
    }

    internal static class NetBlockUtil
    {
        public static NetRole ReadRole(Block block)
        {
            string role = block.Attributes?["appliedstorage"]?["role"]?.AsString("cable") ?? "cable";
            return role switch
            {
                "controller" => NetRole.Controller,
                "drive" => NetRole.Drive,
                "terminal" => NetRole.Terminal,
                _ => NetRole.Cable,
            };
        }

        public static void NetworkChanged()
        {
            AppliedStorageModSystem.Networks?.MarkDirty();
        }
    }

    /// <summary>
    /// ME cable: <c>cable-{normal|dense}-{conn}</c> where conn lists the connected faces in the order n e s w u d
    /// ("none" when unconnected). The variant follows the neighbours, like vanilla fences.
    /// </summary>
    public class BlockCable : Block, INetworkBlock
    {
        /// <summary>Face letters in code order. Keep in step with tools/gen_assets.py FACES.</summary>
        public static readonly (char Letter, BlockFacing Face)[] Faces =
        {
            ('n', BlockFacing.NORTH), ('e', BlockFacing.EAST), ('s', BlockFacing.SOUTH),
            ('w', BlockFacing.WEST), ('u', BlockFacing.UP), ('d', BlockFacing.DOWN),
        };

        public NetRole Role => NetRole.Cable;
        public bool Dense { get; private set; }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            Dense = Attributes?["appliedstorage"]?["dense"]?.AsBool(false) ?? false;
        }

        /// <summary>The connection code for a cable at <paramref name="pos"/>, from its neighbours.</summary>
        public static string ConnCode(IBlockAccessor ba, BlockPos pos)
        {
            var sb = new StringBuilder();
            foreach (var (letter, face) in Faces)
            {
                if (ba.GetBlock(pos.AddCopy(face)) is INetworkBlock) sb.Append(letter);
            }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

        /// <summary>
        /// The code of this cable kind with another connection state. Built by hand: the base code "cable-normal" has
        /// a hyphen of its own, which <c>CodeWithVariant</c> miscounts.
        /// </summary>
        public AssetLocation CodeWithConn(string conn)
        {
            string path = Code.Path;
            return new AssetLocation(Code.Domain, path.Substring(0, path.LastIndexOf('-') + 1) + conn);
        }

        public Block VariantFor(IWorldAccessor world, BlockPos pos)
        {
            return world.GetBlock(CodeWithConn(ConnCode(world.BlockAccessor, pos))) ?? this;
        }

        /// <summary>Swaps the block for the variant matching its neighbours; returns true if it changed.</summary>
        public bool UpdateConnections(IWorldAccessor world, BlockPos pos)
        {
            Block want = VariantFor(world, pos);
            if (want.Id == Id) return false;
            world.BlockAccessor.ExchangeBlock(want.Id, pos);
            return true;
        }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;
            Block variant = VariantFor(world, blockSel.Position);
            variant.DoPlaceBlock(world, byPlayer, blockSel, itemstack);
            return true;
        }

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            if (world.Side == EnumAppSide.Server && UpdateConnections(world, pos))
            {
                NetBlockUtil.NetworkChanged();
                return;
            }
            base.OnNeighbourBlockChange(world, pos, neibpos);
        }

        public override void OnBlockPlaced(IWorldAccessor world, BlockPos blockPos, ItemStack byItemStack = null)
        {
            base.OnBlockPlaced(world, blockPos, byItemStack);
            if (world.Side == EnumAppSide.Server) NetBlockUtil.NetworkChanged();
        }

        public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos)
        {
            base.OnBlockRemoved(world, pos);
            if (world.Side == EnumAppSide.Server) NetBlockUtil.NetworkChanged();
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            Block plain = world.GetBlock(CodeWithConn("none"));
            return new ItemStack(plain ?? this);
        }
    }

    /// <summary>Controller, drive and terminals: full blocks that join the network on every side.</summary>
    public class BlockNetworkDevice : Block, INetworkBlock
    {
        public NetRole Role { get; private set; }
        public bool Dense => false;

        private WorldInteraction[] help;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            Role = NetBlockUtil.ReadRole(this);
            help = Role == NetRole.Controller ? new WorldInteraction[0] : new[]
            {
                new WorldInteraction { ActionLangCode = "appliedstorage:blockhelp-open", MouseButton = EnumMouseButton.Right }
            };
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (blockSel != null && world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)
                && world.BlockAccessor.GetBlockEntity(blockSel.Position) is IOpenableNetworkBlock be)
            {
                return be.OnPlayerRightClick(byPlayer, blockSel);
            }
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public override void OnBlockPlaced(IWorldAccessor world, BlockPos blockPos, ItemStack byItemStack = null)
        {
            base.OnBlockPlaced(world, blockPos, byItemStack);
            if (world.Side == EnumAppSide.Server) NetBlockUtil.NetworkChanged();
        }

        public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos)
        {
            base.OnBlockRemoved(world, pos);
            if (world.Side == EnumAppSide.Server) NetBlockUtil.NetworkChanged();
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return help.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }
    }

    /// <summary>Block entities that open a dialog on right-click.</summary>
    public interface IOpenableNetworkBlock
    {
        bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel);
    }
}
