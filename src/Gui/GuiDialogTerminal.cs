using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace AppliedStorage
{
    /// <summary>
    /// The terminal dialog: search box, sort button, the network grid with a scrollbar, a status line, the "store" slot
    /// and (crafting terminal) a 3x3 crafting grid with its result and a clear button.
    /// </summary>
    public class GuiDialogTerminal : GuiDialogBlockEntity
    {
        private const int Cols = 9, Rows = 6;
        private readonly BlockEntityTerminal terminal;
        private readonly InventoryTerminal inv;
        private GuiElementNetworkGrid grid;
        private string search = "";
        private static bool sortByCount = true; // remembered while the game runs

        protected override double FloatyDialogPosition => 0.6;

        public GuiDialogTerminal(string title, InventoryBase inventory, BlockPos pos, ICoreClientAPI capi, BlockEntityTerminal terminal)
            : base(title, inventory, pos, capi)
        {
            if (IsDuplicate) return;
            this.terminal = terminal;
            inv = (InventoryTerminal)inventory;
            capi.World.Player.InventoryManager.OpenInventory(Inventory);
            Compose();
        }

        private void Compose()
        {
            double cell = GuiElementNetworkGrid.CellSize;
            double gridW = Cols * cell, gridH = Rows * cell;
            double top = 30;

            ElementBounds searchB = ElementBounds.Fixed(0, top, gridW - 160, 30);
            ElementBounds sortB = ElementBounds.Fixed(gridW - 150, top, 150 + 25, 30);
            ElementBounds gridB = ElementBounds.Fixed(0, top + 40, gridW, gridH);
            ElementBounds scrollB = ElementBounds.Fixed(gridW + 5, top + 40, 20, gridH);
            ElementBounds statusB = ElementBounds.Fixed(0, top + 45 + gridH, gridW + 25, 20);
            double lower = top + 75 + gridH;
            ElementBounds depositLabel = ElementBounds.Fixed(0, lower, 100, 20);
            ElementBounds depositB = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, lower + 22, 1, 1);
            double height = lower + 22 + cell;

            ElementBounds bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            bg.WithChildren(searchB, sortB, gridB, scrollB, statusB, depositLabel, depositB);

            ElementBounds craftLabel = null, craftB = null, outB = null, clearB = null, arrowB = null;
            if (inv.Crafting)
            {
                double cx = 140;
                craftLabel = ElementBounds.Fixed(cx, lower, 200, 20);
                craftB = ElementStdBounds.SlotGrid(EnumDialogArea.None, cx, lower + 22, 3, 3);
                arrowB = ElementBounds.Fixed(cx + 3 * cell + 12, lower + 22 + cell + 12, 40, 30);
                outB = ElementStdBounds.SlotGrid(EnumDialogArea.None, cx + 3 * cell + 60, lower + 22 + cell, 1, 1);
                clearB = ElementBounds.Fixed(cx + 3 * cell + 40, lower + 22 + 2 * cell + 10, 110, 25);
                bg.WithChildren(craftLabel, craftB, arrowB, outB, clearB);
                height = Math.Max(height, lower + 22 + 3 * cell);
            }
            ElementBounds spacer = ElementBounds.Fixed(0, 0, gridW + 25, height);
            bg.WithChildren(spacer);

            ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

            ClearComposers();
            CairoFont small = CairoFont.WhiteSmallText();
            GuiComposer c = capi.Gui.CreateCompo("appliedstorage-terminal-" + BlockEntityPosition, dialog)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar(DialogTitle, () => TryClose())
                .BeginChildElements(bg)
                .AddTextInput(searchB, OnSearchChanged, CairoFont.WhiteSmallishText(), "search")
                .AddSmallButton(SortLabel(), OnSortClicked, sortB, EnumButtonStyle.Small, "sort")
                .AddInteractiveElement(new GuiElementNetworkGrid(capi, gridB, Cols, Rows, OnClickItem, OnClickWithCursor, OnGridWheel), "grid")
                .AddVerticalScrollbar(OnScroll, scrollB, "scroll")
                .AddDynamicText("", small, statusB, "status")
                .AddStaticText(Lang.Get("appliedstorage:slot-deposit"), small, depositLabel)
                .AddItemSlotGrid(Inventory, SendInvPacket, 1, new[] { inv.DepositIndex }, depositB, "deposit");
            if (inv.Crafting)
            {
                c.AddStaticText(Lang.Get("appliedstorage:dialog-craft"), small, craftLabel)
                 .AddItemSlotGrid(Inventory, SendInvPacket, 3, Enumerable.Range(0, 9).ToArray(), craftB, "craftgrid")
                 .AddStaticText("»", CairoFont.WhiteMediumText(), arrowB)
                 .AddItemSlotGrid(Inventory, SendInvPacket, 1, new[] { inv.OutputIndex }, outB, "craftout")
                 .AddSmallButton(Lang.Get("appliedstorage:dialog-clear"), OnClearClicked, clearB, EnumButtonStyle.Small, "clear");
            }
            c.EndChildElements();
            SingleComposer = c.Compose();
            grid = (GuiElementNetworkGrid)SingleComposer.GetElement("grid");
            SingleComposer.GetTextInput("search").SetPlaceHolderText(Lang.Get("appliedstorage:dialog-search"));
            SingleComposer.GetTextInput("search").SetValue(search, false);
            OnContentsChanged();
        }

        private static string SortLabel() => Lang.Get(sortByCount ? "appliedstorage:dialog-sort-count" : "appliedstorage:dialog-sort-name");

        /// <summary>New contents or status from the server: refilter and redraw.</summary>
        public void OnContentsChanged()
        {
            if (SingleComposer == null || grid == null) return;
            TerminalSnapshot snap = terminal.ClientSnapshot;
            List<CellEntry> items = snap?.Items ?? new List<CellEntry>();
            string q = (search ?? "").Trim().ToLowerInvariant();
            if (q.Length > 0)
            {
                items = items.Where(e => Matches(e.Proto, q)).ToList();
            }
            items = sortByCount
                ? items.OrderByDescending(e => e.Count).ThenBy(e => e.Proto.GetName()).ToList()
                : items.OrderBy(e => e.Proto.GetName()).ThenByDescending(e => e.Count).ToList();
            grid.SetItems(items);
            var scroll = SingleComposer.GetScrollbar("scroll");
            scroll?.SetHeights((float)(Rows * GuiElementNetworkGrid.CellSize), (float)(Math.Max(Rows, grid.TotalRows) * GuiElementNetworkGrid.CellSize));
            SingleComposer.GetDynamicText("status")?.SetNewText(StatusText(snap));
        }

        private static bool Matches(ItemStack stack, string q)
        {
            if (q.StartsWith("@")) return stack.Collectible.Code.Domain.ToLowerInvariant().Contains(q.Substring(1));
            return stack.GetName().ToLowerInvariant().Contains(q) || stack.Collectible.Code.Path.Contains(q);
        }

        private static string StatusText(TerminalSnapshot snap)
        {
            if (snap == null) return "";
            return snap.Status switch
            {
                NetStatus.NoNetwork => Lang.Get("appliedstorage:status-nonetwork"),
                NetStatus.NoChannel => Lang.Get("appliedstorage:status-offline"),
                _ => snap.Stats.Cells == 0
                    ? Lang.Get("appliedstorage:status-nocells")
                    : Lang.Get("appliedstorage:status-online", snap.Items.Count, snap.Items.Sum(e => e.Count), snap.Stats.UsedBytes, snap.Stats.TotalBytes),
            };
        }

        private void OnSearchChanged(string text)
        {
            search = text ?? "";
            OnContentsChanged();
        }

        private bool OnSortClicked()
        {
            sortByCount = !sortByCount;
            Compose();
            return true;
        }

        private void OnScroll(float value)
        {
            grid?.SetFirstRow((int)Math.Round(value / GuiElementNetworkGrid.CellSize));
        }

        private void OnGridWheel(MouseWheelEventArgs args)
        {
            SingleComposer.GetScrollbar("scroll")?.OnMouseWheel(capi, args);
        }

        private void OnClickItem(CellEntry entry, EnumMouseButton button, bool shift)
        {
            int mode = shift ? BlockEntityTerminal.TakeToInventory
                : button == EnumMouseButton.Right ? BlockEntityTerminal.TakeHalf : BlockEntityTerminal.TakeStack;
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            ItemStack proto = entry.Proto.Clone();
            proto.StackSize = 1;
            proto.ToBytes(w);
            w.Write(mode);
            w.Flush();
            capi.Network.SendBlockEntityPacket(BlockEntityPosition, BlockEntityTerminal.PacketExtract, ms.ToArray());
        }

        private void OnClickWithCursor(EnumMouseButton button)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(button == EnumMouseButton.Right ? 1 : 0);
            w.Flush();
            capi.Network.SendBlockEntityPacket(BlockEntityPosition, BlockEntityTerminal.PacketInsertCursor, ms.ToArray());
        }

        private bool OnClearClicked()
        {
            capi.Network.SendBlockEntityPacket(BlockEntityPosition, BlockEntityTerminal.PacketClearGrid, Array.Empty<byte>());
            return true;
        }

        private void SendInvPacket(object p)
        {
            capi.Network.SendBlockEntityPacket(BlockEntityPosition.X, BlockEntityPosition.Y, BlockEntityPosition.Z, p);
        }

        public override void OnGuiClosed()
        {
            grid?.ClearHover();
            foreach (string key in new[] { "deposit", "craftgrid", "craftout" })
            {
                SingleComposer?.GetSlotGrid(key)?.OnGuiClosed(capi);
            }
            base.OnGuiClosed();
        }
    }
}
