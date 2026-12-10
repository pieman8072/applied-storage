using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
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
        private readonly InventoryGeneric inventory;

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
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            State.FromTree(tree);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            // not base: the container's own info would list every cell
            State.AppendInfo(dsc, false);
            long used = 0, total = 0;
            int cells = 0;
            foreach (ItemSlot slot in inventory)
            {
                CellContents c = CellContents.Read(slot.Itemstack, Api.World);
                if (c == null) continue;
                cells++;
                used += c.UsedBytes;
                total += c.Cell.TotalBytes;
            }
            if (cells > 0)
            {
                dsc.AppendLine(Lang.Get("appliedstorage:info-cell-bytes", used, total));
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
