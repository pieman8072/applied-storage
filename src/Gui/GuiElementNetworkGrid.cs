using System;
using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AppliedStorage
{
    /// <summary>
    /// A scrollable grid showing the network's items with their (possibly huge) counts. Clicks are reported to the
    /// dialog, which sends them to the server; nothing here moves items by itself.
    /// </summary>
    public class GuiElementNetworkGrid : GuiElement
    {
        public const double CellSize = 51; // slot (48) + padding (3), like the game's slot grids
        public const double SlotSize = 48;

        private readonly int cols, rows;
        private readonly Action<CellEntry, EnumMouseButton, bool> onClickItem;
        private readonly Action<EnumMouseButton> onClickEmpty;
        private readonly Action<MouseWheelEventArgs> onWheel;
        private readonly Dictionary<string, LoadedTexture> countTextures = new Dictionary<string, LoadedTexture>();
        private readonly CairoFont countFont;
        private readonly DummySlot renderSlot = new DummySlot();

        private List<CellEntry> items = new List<CellEntry>();
        private int firstRow;
        private int hoverIndex = -1;
        private DummySlot hoverSlot;

        public GuiElementNetworkGrid(ICoreClientAPI capi, ElementBounds bounds, int cols, int rows,
            Action<CellEntry, EnumMouseButton, bool> onClickItem, Action<EnumMouseButton> onClickEmpty, Action<MouseWheelEventArgs> onWheel)
            : base(capi, bounds)
        {
            this.cols = cols;
            this.rows = rows;
            this.onClickItem = onClickItem;
            this.onClickEmpty = onClickEmpty;
            this.onWheel = onWheel;
            countFont = CairoFont.WhiteDetailText().WithFontSize(13);
            countFont.StrokeWidth = 2;
            countFont.StrokeColor = new double[] { 0, 0, 0, 1 };
        }

        public int Columns => cols;
        public int VisibleRows => rows;
        public int TotalRows => (items.Count + cols - 1) / cols;

        public void SetItems(List<CellEntry> list)
        {
            items = list ?? new List<CellEntry>();
            firstRow = Math.Max(0, Math.Min(firstRow, TotalRows - rows));
            ClearHover();
        }

        public void SetFirstRow(int row)
        {
            firstRow = Math.Max(0, Math.Min(row, Math.Max(0, TotalRows - rows)));
            ClearHover();
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            Bounds.CalcWorldBounds();
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    double x = Bounds.drawX + scaled(c * CellSize);
                    double y = Bounds.drawY + scaled(r * CellSize);
                    ctx.SetSourceRGBA(0, 0, 0, 0.25);
                    RoundRectangle(ctx, x, y, scaled(SlotSize), scaled(SlotSize), GuiStyle.ElementBGRadius);
                    ctx.Fill();
                    EmbossRoundRectangleElement(ctx, x, y, scaled(SlotSize), scaled(SlotSize), true, 2, 1);
                }
            }
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            for (int i = 0; i < rows * cols; i++)
            {
                int index = firstRow * cols + i;
                if (index >= items.Count) break;
                CellEntry e = items[index];
                double x = Bounds.renderX + scaled((i % cols) * CellSize);
                double y = Bounds.renderY + scaled((i / cols) * CellSize);
                if (index == hoverIndex)
                {
                    api.Render.RenderRectangle((float)x, (float)y, 50, (float)scaled(SlotSize), (float)scaled(SlotSize), unchecked((int)0x30FFFFFF));
                }
                renderSlot.Itemstack = e.Proto;
                renderSlot.Itemstack.StackSize = 1;
                api.Render.RenderItemstackToGui(renderSlot, x + scaled(SlotSize / 2), y + scaled(SlotSize / 2), 100,
                    (float)scaled(GuiElementPassiveItemSlot.unscaledItemSize), ColorUtil.WhiteArgb, true, false, false);
                LoadedTexture tex = CountTexture(FormatCount(e.Count));
                api.Render.Render2DLoadedTexture(tex, (float)(x + scaled(SlotSize) - tex.Width - scaled(2)), (float)(y + scaled(SlotSize) - tex.Height), 300);
            }
            renderSlot.Itemstack = null;
        }

        /// <summary>1234 -&gt; "1234", 12345 -&gt; "12.3k", 1500000 -&gt; "1.5M".</summary>
        public static string FormatCount(long n)
        {
            if (n < 10000) return n.ToString();
            if (n < 1000000) return (n / 1000.0).ToString(n < 100000 ? "0.#" : "0") + "k";
            if (n < 1000000000) return (n / 1000000.0).ToString(n < 100000000 ? "0.#" : "0") + "M";
            return (n / 1000000000.0).ToString("0.#") + "G";
        }

        private LoadedTexture CountTexture(string text)
        {
            if (!countTextures.TryGetValue(text, out LoadedTexture tex))
            {
                tex = api.Gui.TextTexture.GenTextTexture(text, countFont);
                countTextures[text] = tex;
            }
            return tex;
        }

        private int IndexAt(int mouseX, int mouseY)
        {
            double dx = mouseX - Bounds.absX;
            double dy = mouseY - Bounds.absY;
            if (dx < 0 || dy < 0) return -1;
            int c = (int)(dx / scaled(CellSize));
            int r = (int)(dy / scaled(CellSize));
            if (c >= cols || r >= rows) return -1;
            // in the padding between slots
            if (dx - c * scaled(CellSize) > scaled(SlotSize) || dy - r * scaled(CellSize) > scaled(SlotSize)) return -1;
            int index = (firstRow + r) * cols + c;
            return index < items.Count ? index : -1;
        }

        public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
        {
            int index = Bounds.PointInside(args.X, args.Y) ? IndexAt(args.X, args.Y) : -1;
            if (index == hoverIndex) return;
            ClearHover();
            if (index < 0) return;
            hoverIndex = index;
            ItemStack shown = items[index].Proto.Clone();
            shown.StackSize = (int)Math.Min(items[index].Count, int.MaxValue);
            hoverSlot = new DummySlot(shown);
            api.Input.TriggerOnMouseEnterSlot(hoverSlot);
        }

        public void ClearHover()
        {
            if (hoverSlot != null) api.Input.TriggerOnMouseLeaveSlot(hoverSlot);
            hoverSlot = null;
            hoverIndex = -1;
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            base.OnMouseDownOnElement(api, args);
            bool shift = api.Input.KeyboardKeyStateRaw[(int)GlKeys.ShiftLeft] || api.Input.KeyboardKeyStateRaw[(int)GlKeys.ShiftRight];
            ItemSlot mouse = api.World.Player.InventoryManager.MouseItemSlot;
            if (mouse != null && !mouse.Empty)
            {
                onClickEmpty?.Invoke(args.Button);
            }
            else
            {
                int index = IndexAt(args.X, args.Y);
                if (index >= 0) onClickItem?.Invoke(items[index], args.Button, shift);
            }
            args.Handled = true;
        }

        public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
        {
            if (!Bounds.PointInside(api.Input.MouseX, api.Input.MouseY)) return;
            onWheel?.Invoke(args);
        }

        public override void Dispose()
        {
            base.Dispose();
            ClearHover();
            foreach (LoadedTexture t in countTextures.Values) t.Dispose();
            countTextures.Clear();
        }
    }
}
