using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace AppliedStorage
{
    /// <summary>
    /// A storage cell (<c>storagecell-{1k|4k|16k|64k}</c>). Like Applied Energistics 2: a cell has 1024 bytes per k,
    /// holds at most 63 kinds of items, every kind costs k*8 bytes and every 8 items cost one byte. The contents live in
    /// the cell's own attributes (tree "cell"), so a cell keeps them when it is moved around.
    /// </summary>
    public class ItemStorageCell : Item
    {
        /// <summary>Size codes and their k. Keep in step with tools/gen_assets.py CELLS.</summary>
        public static readonly (string Code, int Kb)[] Sizes = { ("1k", 1), ("4k", 4), ("16k", 16), ("64k", 64) };

        public const int MaxTypes = 63;
        public const int ItemsPerByte = 8;

        public int Kilobytes { get; private set; } = 1;
        public long TotalBytes => Kilobytes * 1024L;
        public long BytesPerType => Kilobytes * 8L;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            Kilobytes = KilobytesFor(Variant["size"]);
        }

        public static int KilobytesFor(string size)
        {
            foreach (var (code, kb) in Sizes)
            {
                if (code == size) return kb;
            }
            return 1;
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            if (inSlot?.Itemstack == null) return;
            CellContents c = CellContents.Read(inSlot.Itemstack, world);
            if (c == null) return;
            dsc.AppendLine(Lang.Get("appliedstorage:info-cell-bytes", c.UsedBytes, c.Cell.TotalBytes));
            dsc.AppendLine(Lang.Get("appliedstorage:info-cell-types", c.Kinds, MaxTypes));
            dsc.AppendLine(Lang.Get("appliedstorage:info-cell-items", c.TotalItems));
            foreach (CellEntry e in c.Entries.OrderByDescending(e => e.Count).Take(5))
            {
                dsc.AppendLine("  " + e.Count + " x " + e.Proto.GetName());
            }
        }

        /// <summary>Whether a cell stack holds anything (such cells can't be stored inside the network).</summary>
        public static bool HasContents(ItemStack stack)
        {
            if (stack?.Collectible is not ItemStorageCell) return false;
            return (stack.Attributes.GetTreeAttribute("cell")?.GetInt("n") ?? 0) > 0;
        }
    }

    public class CellEntry
    {
        /// <summary>The kind of item, stack size 1.</summary>
        public ItemStack Proto;
        public long Count;
    }

    /// <summary>Helpers to decide whether two stacks are the same kind of item for the network.</summary>
    public static class StackKey
    {
        private static string[] ignored;

        /// <summary>
        /// Attributes that don't make stacks different: the game's own list (temperature etc.) plus the spoilage state,
        /// which is averaged when stacks are merged instead of making every food batch a separate kind.
        /// </summary>
        public static string[] Ignored => ignored ??= GlobalConstants.IgnoredStackAttributes.Append("transitionstate").Distinct().ToArray();

        public static bool Same(IWorldAccessor world, ItemStack a, ItemStack b)
        {
            if (a == null || b == null) return false;
            if (a.Id != b.Id || a.Class != b.Class) return false;
            return a.Equals(world, b, Ignored);
        }

        /// <summary>
        /// Averages what differs between two stacks of one kind, spoilage and temperature, by count. Call it before the
        /// counts are added up, wherever items are put together without the game's own stack merging.
        /// </summary>
        public static void Merge(IWorldAccessor world, ItemStack into, long a, ItemStack from, long b)
        {
            MergeTransitions(world, into, a, from, b);
            MergeTemperature(world, into, a, from, b);
        }

        /// <summary>Averages the temperature by count, like the game does when two stacks are merged.</summary>
        public static void MergeTemperature(IWorldAccessor world, ItemStack into, long a, ItemStack from, long b)
        {
            CollectibleObject c = into.Collectible;
            if (a < 0 || b <= 0 || (!c.HasTemperature(into) && !c.HasTemperature(from))) return;
            float ta = c.GetTemperature(world, into), tb = c.GetTemperature(world, from);
            c.SetTemperature(world, into, (float)((ta * (double)a + tb * (double)b) / (a + b)));
        }

        /// <summary>
        /// Averages the spoilage of <paramref name="into"/> (count a) with that of <paramref name="from"/> (count b).
        /// The game works out spoilage as "hours so far, plus the time since it was last looked at", so both parts are
        /// averaged: otherwise fresh food put in with an old batch would also get all the time that batch has waited.
        /// </summary>
        public static void MergeTransitions(IWorldAccessor world, ItemStack into, long a, ItemStack from, long b)
        {
            if (a < 0 || b <= 0 || a + b <= 0) return;
            try
            {
                var ta = into.Attributes["transitionstate"] as ITreeAttribute;
                var tb = from.Attributes["transitionstate"] as ITreeAttribute;
                double now = world.Calendar.TotalHours;
                if (!HasHours(ta) && !HasHours(tb)) return; // doesn't spoil, or neither was ever looked at
                if (!HasHours(ta))
                {
                    ta = NewState(tb, now);
                    into.Attributes["transitionstate"] = ta;
                }
                if (!HasHours(tb)) tb = NewState(ta, now);

                float[] ha = ((FloatArrayAttribute)ta["transitionedHours"]).value, hb = ((FloatArrayAttribute)tb["transitionedHours"]).value;
                if (ha.Length != hb.Length) return;
                double w = b / (double)(a + b);
                for (int i = 0; i < ha.Length; i++) ha[i] = (float)(ha[i] + (hb[i] - ha[i]) * w);
                double la = ta.GetDouble("lastUpdatedTotalHours", now), lb = tb.GetDouble("lastUpdatedTotalHours", now);
                ta.SetDouble("lastUpdatedTotalHours", la + (lb - la) * w);
            }
            catch (Exception)
            {
                // spoilage data in an unexpected shape: keep the stored one
            }
        }

        private static bool HasHours(ITreeAttribute t) => (t?["transitionedHours"] as FloatArrayAttribute)?.value != null;

        /// <summary>The state of a perfectly fresh item of the same kind as <paramref name="like"/>.</summary>
        private static ITreeAttribute NewState(ITreeAttribute like, double now)
        {
            ITreeAttribute t = like.Clone();
            t["transitionedHours"] = new FloatArrayAttribute(new float[((FloatArrayAttribute)like["transitionedHours"]).value.Length]);
            t.SetDouble("createdTotalHours", now);
            t.SetDouble("lastUpdatedTotalHours", now);
            return t;
        }
    }

    /// <summary>The decoded contents of one storage cell. Read it, change it, then <see cref="Write"/> it back.</summary>
    public class CellContents
    {
        public ItemStorageCell Cell;
        public List<CellEntry> Entries = new List<CellEntry>();
        /// <summary>Items the game doesn't know right now (their mod is missing). Kept as they are, so they come back with it.</summary>
        private readonly List<CellEntry> unknown = new List<CellEntry>();

        public long TotalItems
        {
            get
            {
                long n = 0;
                foreach (CellEntry e in Entries) n += e.Count;
                return n;
            }
        }

        /// <summary>Kinds and items that take up room: the ones from a missing mod too, although they aren't listed.</summary>
        public int Kinds => Entries.Count + unknown.Count;
        private long ItemsInside => TotalItems + unknown.Sum(e => e.Count);

        public long UsedBytes => Kinds * Cell.BytesPerType + (ItemsInside + ItemStorageCell.ItemsPerByte - 1) / ItemStorageCell.ItemsPerByte;

        /// <summary>Reads the contents of a cell stack; null if it isn't a storage cell.</summary>
        public static CellContents Read(ItemStack cellStack, IWorldAccessor world)
        {
            if (cellStack?.Collectible is not ItemStorageCell cell) return null;
            var c = new CellContents { Cell = cell };
            ITreeAttribute tree = cellStack.Attributes.GetTreeAttribute("cell");
            if (tree == null) return c;
            int n = tree.GetInt("n");
            for (int i = 0; i < n; i++)
            {
                ItemStack proto = tree.GetItemstack("s" + i);
                long count = tree.GetLong("c" + i);
                if (proto == null || count <= 0) continue;
                if (proto.Collectible == null && !proto.ResolveBlockOrItem(world)) 
                {
                    c.unknown.Add(new CellEntry { Proto = proto, Count = count });
                    continue;
                }
                proto.StackSize = 1;
                c.Entries.Add(new CellEntry { Proto = proto, Count = count });
            }
            return c;
        }

        public void Write(ItemStack cellStack)
        {
            var tree = new TreeAttribute();
            int i = 0;
            foreach (CellEntry e in Entries.Concat(unknown))
            {
                if (e.Count <= 0) continue;
                tree.SetItemstack("s" + i, e.Proto);
                tree.SetLong("c" + i, e.Count);
                i++;
            }
            tree.SetInt("n", i);
            if (i == 0) cellStack.Attributes.RemoveAttribute("cell");
            else cellStack.Attributes["cell"] = tree;
        }

        public CellEntry Find(IWorldAccessor world, ItemStack proto)
        {
            foreach (CellEntry e in Entries)
            {
                if (StackKey.Same(world, e.Proto, proto)) return e;
            }
            return null;
        }

        /// <summary>How many more of this kind fit (0 if none).</summary>
        public long Room(IWorldAccessor world, ItemStack proto)
        {
            if (!CanStore(proto)) return 0;
            long types = Kinds;
            if (Find(world, proto) == null)
            {
                if (types >= ItemStorageCell.MaxTypes) return 0;
                types++;
            }
            long itemBytes = Cell.TotalBytes - types * Cell.BytesPerType;
            if (itemBytes <= 0) return 0;
            return Math.Max(0, itemBytes * ItemStorageCell.ItemsPerByte - ItemsInside);
        }

        public static bool CanStore(ItemStack proto)
        {
            if (proto?.Collectible == null) return false;
            // A cell with things in it can't go into the network (AE2 refuses this too).
            return !ItemStorageCell.HasContents(proto);
        }

        /// <summary>Adds up to <paramref name="amount"/> items; returns how many were taken.</summary>
        public long Insert(IWorldAccessor world, ItemStack stack, long amount)
        {
            long n = Math.Min(amount, Room(world, stack));
            if (n <= 0) return 0;
            CellEntry e = Find(world, stack);
            if (e == null)
            {
                ItemStack proto = stack.Clone();
                proto.StackSize = 1;
                Entries.Add(new CellEntry { Proto = proto, Count = n });
            }
            else
            {
                StackKey.Merge(world, e.Proto, e.Count, stack, n);
                e.Count += n;
            }
            return n;
        }

        /// <summary>Removes up to <paramref name="amount"/> items of this kind; returns how many were removed.</summary>
        public long Extract(IWorldAccessor world, ItemStack proto, long amount)
        {
            CellEntry e = Find(world, proto);
            if (e == null || amount <= 0) return 0;
            long n = Math.Min(amount, e.Count);
            e.Count -= n;
            if (e.Count <= 0) Entries.Remove(e);
            return n;
        }
    }
}
