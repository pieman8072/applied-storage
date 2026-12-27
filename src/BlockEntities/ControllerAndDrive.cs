using System.IO;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace AppliedStorage
{
    /// <summary>The ME controller: no inventory, it only shows how its network is doing.</summary>
    public class BlockEntityController : BlockEntity, INetworkNode
    {
        public NodeState State { get; private set; } = new NodeState();
        public BlockPos NodePos => Pos;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            NodeHelper.Register(api, this);
        }

        public void OnNetworkUpdated(StorageNetwork net)
        {
            NodeState s = NodeState.From(net, Pos, false);
            if (s.SameAs(State)) return;
            State = s;
            MarkDirty();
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
            State.ToTree(tree);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            State.FromTree(tree);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            State.AppendInfo(dsc, true);
        }
    }

    /// <summary>A slot that only takes storage cells.</summary>
    public class ItemSlotCell : ItemSlot
    {
        public ItemSlotCell(InventoryBase inventory) : base(inventory)
        {
            MaxSlotStackSize = 1;
        }

        public override bool CanHold(ItemSlot sourceSlot) => sourceSlot?.Itemstack?.Collectible is ItemStorageCell && base.CanHold(sourceSlot);

        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
            => sourceSlot?.Itemstack?.Collectible is ItemStorageCell && base.CanTakeFrom(sourceSlot, priority);
    }

    /// <summary>The ME drive: 10 storage cell slots.</summary>
    public class BlockEntityDrive : BlockEntityOpenableContainer, INetworkNode, IOpenableNetworkBlock
    {
        public const int SlotCount = 10;
        public const int PacketUsage = 7200;
        private readonly InventoryGeneric inventory;

        // What looking at the drive shows. Worked out on the server and sent on its own: the cells themselves can be big.
        public int Cells { get; private set; }
        public long UsedBytes { get; private set; }
        public long TotalBytes { get; private set; }
        private bool slotsChanged;

        public NodeState State { get; private set; } = new NodeState();
        public BlockPos NodePos => Pos;
        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "appliedstorage-drive";

        public BlockEntityDrive()
        {
            inventory = new InventoryGeneric(SlotCount, null, null, (id, self) => new ItemSlotCell(self));
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            NodeHelper.Register(api, this);
            if (api.Side == EnumAppSide.Server)
            {
                MeasureCells();
                inventory.SlotModified += _ => slotsChanged = true;
                inventory.OnInventoryOpened += player => SlotSync.Send(Api, player, Pos, inventory);
                RegisterGameTickListener(_ => SendUsage(), 500);
            }
        }

        /// <summary>Works out the numbers shown when looking at the drive; true if they changed.</summary>
        private bool MeasureCells()
        {
            var old = (Cells, UsedBytes, TotalBytes);
            Cells = 0;
            UsedBytes = TotalBytes = 0;
            foreach (ItemSlot slot in inventory)
            {
                CellContents c = CellContents.Read(slot.Itemstack, Api.World);
                if (c == null) continue;
                Cells++;
                UsedBytes += c.UsedBytes;
                TotalBytes += c.Cell.TotalBytes;
            }
            return old != (Cells, UsedBytes, TotalBytes);
        }

        /// <summary>Tells everyone nearby the new numbers if the cells changed (at most twice a second).</summary>
        public void SendUsage()
        {
            if (!slotsChanged) return;
            slotsChanged = false;
            if (!MeasureCells() || Api is not ICoreServerAPI sapi) return;
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(Cells);
            w.Write(UsedBytes);
            w.Write(TotalBytes);
            w.Flush();
            sapi.Network.BroadcastBlockEntityPacket(Pos, PacketUsage, ms.ToArray());
        }

        public override void OnReceivedServerPacket(int packetid, byte[] data)
        {
            if (packetid == PacketUsage)
            {
                using var r = new BinaryReader(new MemoryStream(data));
                Cells = r.ReadInt32();
                UsedBytes = r.ReadInt64();
                TotalBytes = r.ReadInt64();
                return;
            }
            if (packetid == SlotSync.PacketSlots)
            {
                SlotSync.Read(inventory, data);
                return;
            }
            base.OnReceivedServerPacket(packetid, data);
        }

        public void OnNetworkUpdated(StorageNetwork net)
        {
            NodeState s = NodeState.From(net, Pos, true);
            if (s.SameAs(State)) return;
            State = s;
            MarkDirty();
        }

        public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
        {
            if (Api.Side == EnumAppSide.Client)
            {
                toggleInventoryDialogClient(byPlayer, () => new GuiDialogDrive(Block.GetPlacedBlockName(Api.World, Pos), Inventory, Pos, Api as ICoreClientAPI));
            }
            return true;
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
            State.ToTree(tree);
            tree.SetInt("cells", Cells);
            tree.SetLong("cellsUsed", UsedBytes);
            tree.SetLong("cellsTotal", TotalBytes);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            State.FromTree(tree);
            Cells = tree.GetInt("cells");
            UsedBytes = tree.GetLong("cellsUsed");
            TotalBytes = tree.GetLong("cellsTotal");
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            // not base: the container's own info would list every cell
            State.AppendInfo(dsc, false);
            if (Cells > 0)
            {
                dsc.AppendLine(Lang.Get("appliedstorage:info-cell-bytes", UsedBytes, TotalBytes));
            }
        }
    }

    /// <summary>The drive's dialog: its 10 cell slots in two rows.</summary>
    public class GuiDialogDrive : GuiDialogBlockEntity
    {
        public GuiDialogDrive(string title, InventoryBase inventory, Vintagestory.API.MathTools.BlockPos pos, ICoreClientAPI capi)
            : base(title, inventory, pos, capi)
        {
            if (IsDuplicate) return;
            capi.World.Player.InventoryManager.OpenInventory(Inventory);
            Compose();
        }

        private void Compose()
        {
            ElementBounds grid = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, 30, 5, 2);
            ElementBounds bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            bg.WithChildren(grid);
            ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle)
                .WithFixedAlignmentOffset(-GuiStyle.DialogToScreenPadding, 0);
            SingleComposer = capi.Gui.CreateCompo("appliedstorage-drive-" + BlockEntityPosition, dialog)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar(DialogTitle, () => TryClose())
                .BeginChildElements(bg)
                .AddStaticText(Lang.Get("appliedstorage:slot-cells"), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0, 8, 250, 20))
                .AddItemSlotGrid(Inventory, SendInvPacket, 5, grid, "cells")
                .EndChildElements()
                .Compose();
        }

        private void SendInvPacket(object p)
        {
            capi.Network.SendBlockEntityPacket(BlockEntityPosition.X, BlockEntityPosition.Y, BlockEntityPosition.Z, p);
        }

        public override void OnGuiClosed()
        {
            SingleComposer?.GetSlotGrid("cells")?.OnGuiClosed(capi);
            base.OnGuiClosed();
        }
    }
}
