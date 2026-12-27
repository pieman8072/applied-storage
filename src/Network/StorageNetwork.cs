using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace AppliedStorage
{
    /// <summary>
    /// One connected group of network blocks, found by walking from a block through its neighbours. Works out which
    /// devices get a channel (like Applied Energistics 2) and gives access to the items in its drives' cells.
    /// </summary>
    public class StorageNetwork
    {
        public readonly List<BlockPos> Members = new List<BlockPos>();
        public readonly List<BlockPos> Controllers = new List<BlockPos>();
        public readonly List<BlockPos> Drives = new List<BlockPos>();
        public readonly List<BlockPos> Terminals = new List<BlockPos>();
        /// <summary>Devices (drives and terminals) that have a channel.</summary>
        public readonly HashSet<BlockPos> Online = new HashSet<BlockPos>();
        /// <summary>How many channels run through each block (shown by smart cables).</summary>
        public readonly Dictionary<BlockPos, int> ChannelsThrough = new Dictionary<BlockPos, int>();
        /// <summary>The channel multiplier this network was built with (0 = no limits).</summary>
        public int Multiplier;
        public int ChannelsUsed;
        public int DeviceCount => Drives.Count + Terminals.Count;
        public int OfflineCount => DeviceCount - Online.Count;
        public bool TooBig;
        /// <summary>Chunk columns next to this network that weren't loaded when it was walked (it may go on in there).</summary>
        public readonly HashSet<(int X, int Z)> UnloadedColumns = new HashSet<(int X, int Z)>();
        public ChannelMode Mode;

        private readonly Dictionary<BlockPos, INetworkBlock> blocks = new Dictionary<BlockPos, INetworkBlock>();

        public bool Contains(BlockPos pos) => blocks.ContainsKey(pos);
        public bool IsOnline(BlockPos pos) => Online.Contains(pos);

        /// <summary>Walks the network that contains <paramref name="start"/>. Null if there is no network block there.</summary>
        public static StorageNetwork Build(IBlockAccessor ba, BlockPos start, ModConfig cfg)
        {
            if (ba.GetBlock(start) is not INetworkBlock) return null;
            var net = new StorageNetwork { Mode = cfg.GetMode() };
            var queue = new Queue<BlockPos>();
            BlockPos s = start.Copy();
            queue.Enqueue(s);
            net.blocks[s] = (INetworkBlock)ba.GetBlock(s);
            int max = Math.Max(16, cfg.MaxNetworkSize);
            while (queue.Count > 0)
            {
                BlockPos p = queue.Dequeue();
                INetworkBlock nb = net.blocks[p];
                net.Members.Add(p);
                switch (nb.Role)
                {
                    case NetRole.Controller: net.Controllers.Add(p); break;
                    case NetRole.Drive: net.Drives.Add(p); break;
                    case NetRole.Terminal: net.Terminals.Add(p); break;
                }
                foreach (BlockFacing f in BlockFacing.ALLFACES)
                {
                    BlockPos q = p.AddCopy(f);
                    if (net.blocks.ContainsKey(q)) continue;
                    if (ba.GetBlock(q) is INetworkBlock qb)
                    {
                        if (net.blocks.Count >= max)
                        {
                            net.TooBig = true;
                            continue;
                        }
                        net.blocks[q] = qb;
                        queue.Enqueue(q);
                    }
                    else if (ba.GetChunkAtBlockPos(q) == null)
                    {
                        net.UnloadedColumns.Add((q.X / GlobalConstants.ChunkSize, q.Z / GlobalConstants.ChunkSize));
                    }
                }
            }
            net.Multiplier = cfg.ChannelMultiplier();
            net.AssignChannels(net.Multiplier);
            return net;
        }

        /// <summary>
        /// AE2-style channels. With a multiplier m: cables carry 8m channels, dense cables 32m, devices pass 8m on, each
        /// controller side sends out 32m. Without a controller the whole network may run at most 8m devices.
        /// Devices nearest a controller get their channels first. m = 0 means no limits.
        /// </summary>
        private void AssignChannels(int m)
        {
            Online.Clear();
            ChannelsThrough.Clear();
            List<BlockPos> devices = Drives.Concat(Terminals).ToList();
            if (TooBig)
            {
                ChannelsUsed = 0;
                return; // an oversized network does nothing (and says so)
            }
            if (Controllers.Count == 0)
            {
                // Ad-hoc network: all devices share it, so every block carries all of their channels.
                if (m == 0 || devices.Count <= 8 * m)
                {
                    foreach (BlockPos d in devices) Online.Add(d);
                }
                ChannelsUsed = Online.Count;
                if (ChannelsUsed > 0)
                {
                    foreach (BlockPos p in Members) ChannelsThrough[p] = ChannelsUsed;
                }
                return;
            }

            // Breadth-first from every controller; parent links make a tree of shortest paths.
            var parent = new Dictionary<BlockPos, BlockPos>();
            var rootFace = new Dictionary<BlockPos, (BlockPos ctrl, int face)>();
            var order = new List<BlockPos>();
            var queue = new Queue<BlockPos>();
            var controllers = new HashSet<BlockPos>(Controllers);
            foreach (BlockPos c in Controllers)
            {
                foreach (BlockFacing f in BlockFacing.ALLFACES)
                {
                    BlockPos q = c.AddCopy(f);
                    if (!blocks.ContainsKey(q) || controllers.Contains(q) || rootFace.ContainsKey(q)) continue;
                    rootFace[q] = (c, f.Index);
                    queue.Enqueue(q);
                }
            }
            var dist = new Dictionary<BlockPos, int>();
            foreach (BlockPos r in rootFace.Keys) dist[r] = 0;
            while (queue.Count > 0)
            {
                BlockPos p = queue.Dequeue();
                order.Add(p);
                bool pIsCable = blocks[p].Role == NetRole.Cable;
                foreach (BlockFacing f in BlockFacing.ALLFACES)
                {
                    BlockPos q = p.AddCopy(f);
                    if (!blocks.ContainsKey(q) || controllers.Contains(q)) continue;
                    if (dist.TryGetValue(q, out int dq))
                    {
                        // Equally short: route through a cable rather than through another device.
                        if (dq == dist[p] + 1 && pIsCable && parent.TryGetValue(q, out BlockPos cur) && blocks[cur].Role != NetRole.Cable)
                        {
                            parent[q] = p;
                        }
                        continue;
                    }
                    dist[q] = dist[p] + 1;
                    parent[q] = p;
                    queue.Enqueue(q);
                }
            }

            var faceUsed = new Dictionary<(BlockPos, int), int>();
            var path = new List<BlockPos>();
            foreach (BlockPos d in order)
            {
                INetworkBlock nb = blocks[d];
                if (nb.Role != NetRole.Drive && nb.Role != NetRole.Terminal) continue;
                path.Clear();
                BlockPos cur = d;
                while (true)
                {
                    path.Add(cur);
                    if (!parent.TryGetValue(cur, out BlockPos up)) break;
                    cur = up;
                }
                var root = rootFace[path[path.Count - 1]];
                if (m > 0)
                {
                    bool fits = faceUsed.GetValueOrDefault((root.ctrl, root.face)) < 32 * m;
                    foreach (BlockPos p in path)
                    {
                        if (ChannelsThrough.GetValueOrDefault(p) >= Capacity(blocks[p], m)) { fits = false; break; }
                    }
                    if (!fits) continue;
                }
                foreach (BlockPos p in path) ChannelsThrough[p] = ChannelsThrough.GetValueOrDefault(p) + 1;
                faceUsed[(root.ctrl, root.face)] = faceUsed.GetValueOrDefault((root.ctrl, root.face)) + 1;
                Online.Add(d);
            }
            ChannelsUsed = Online.Count;
        }

        /// <summary>Channels running through <paramref name="pos"/>.</summary>
        public int ChannelsAt(BlockPos pos) => ChannelsThrough.GetValueOrDefault(pos);

        public static int Capacity(INetworkBlock b, int m) => b.Role == NetRole.Cable && b.Dense ? 32 * m : 8 * m;

        // ------------------------------------------------------------------ storage

        // mayUse: which drives the player behind this may use (land claims); null = all of them.

        /// <summary>The storage cell slots of every drive with a channel.</summary>
        public List<ItemSlot> CellSlots(IWorldAccessor world, System.Func<BlockPos, bool> mayUse = null)
        {
            var list = new List<ItemSlot>();
            foreach (BlockPos d in Drives)
            {
                if (!Online.Contains(d) || mayUse?.Invoke(d) == false) continue;
                if (world.BlockAccessor.GetBlockEntity(d) is BlockEntityDrive drive)
                {
                    foreach (ItemSlot slot in drive.Inventory)
                    {
                        if (slot.Itemstack?.Collectible is ItemStorageCell) list.Add(slot);
                    }
                }
            }
            return list;
        }

        /// <summary>Everything stored, merged across cells.</summary>
        public List<CellEntry> ListContents(IWorldAccessor world, out StorageStats stats, System.Func<BlockPos, bool> mayUse = null)
        {
            stats = new StorageStats();
            var all = new List<CellEntry>();
            var byItem = new Dictionary<(EnumItemClass, int), List<CellEntry>>(); // so only variants of one item are compared
            foreach (ItemSlot slot in CellSlots(world, mayUse))
            {
                CellContents c = CellContents.Read(slot.Itemstack, world);
                stats.Cells++;
                stats.UsedBytes += c.UsedBytes;
                stats.TotalBytes += c.Cell.TotalBytes;
                stats.UsedTypes += c.Kinds;
                stats.TotalTypes += ItemStorageCell.MaxTypes;
                foreach (CellEntry e in c.Entries)
                {
                    CellEntry same = null;
                    var key = (e.Proto.Class, e.Proto.Id);
                    if (!byItem.TryGetValue(key, out List<CellEntry> kinds)) byItem[key] = kinds = new List<CellEntry>();
                    foreach (CellEntry a in kinds)
                    {
                        if (StackKey.Same(world, a.Proto, e.Proto)) { same = a; break; }
                    }
                    if (same != null)
                    {
                        same.Count += e.Count;
                        continue;
                    }
                    var entry = new CellEntry { Proto = e.Proto, Count = e.Count };
                    kinds.Add(entry);
                    all.Add(entry);
                }
            }
            return all;
        }

        public long CountOf(IWorldAccessor world, ItemStack proto, System.Func<BlockPos, bool> mayUse = null)
        {
            long n = 0;
            foreach (ItemSlot slot in CellSlots(world, mayUse))
            {
                n += CellContents.Read(slot.Itemstack, world).Find(world, proto)?.Count ?? 0;
            }
            return n;
        }

        /// <summary>Stores up to <paramref name="amount"/> of <paramref name="stack"/>'s kind; returns how many went in.</summary>
        public long Insert(IWorldAccessor world, ItemStack stack, long amount, System.Func<BlockPos, bool> mayUse = null)
        {
            if (stack == null || amount <= 0 || !CellContents.CanStore(stack)) return 0;
            long left = amount;
            List<ItemSlot> slots = CellSlots(world, mayUse);
            // Cells that already hold this kind first, then any cell with room for a new kind.
            for (int pass = 0; pass < 2 && left > 0; pass++)
            {
                foreach (ItemSlot slot in slots)
                {
                    CellContents c = CellContents.Read(slot.Itemstack, world);
                    bool has = c.Find(world, stack) != null;
                    if (has != (pass == 0)) continue;
                    long n = c.Insert(world, stack, left);
                    if (n <= 0) continue;
                    c.Write(slot.Itemstack);
                    slot.MarkDirty();
                    left -= n;
                    if (left <= 0) break;
                }
            }
            return amount - left;
        }

        /// <summary>Takes up to <paramref name="amount"/> items of this kind out; returns a stack of them, or null.</summary>
        public ItemStack Extract(IWorldAccessor world, ItemStack proto, long amount, System.Func<BlockPos, bool> mayUse = null)
        {
            if (proto == null || amount <= 0) return null;
            long got = 0;
            ItemStack result = null;
            foreach (ItemSlot slot in CellSlots(world, mayUse))
            {
                CellContents c = CellContents.Read(slot.Itemstack, world);
                CellEntry e = c.Find(world, proto);
                if (e == null) continue;
                ItemStack kind = e.Proto;
                long n = c.Extract(world, proto, amount - got);
                if (n <= 0) continue;
                if (result == null) result = kind.Clone();
                else StackKey.Merge(world, result, got, kind, n);
                c.Write(slot.Itemstack);
                slot.MarkDirty();
                got += n;
                if (got >= amount) break;
            }
            if (result == null || got <= 0) return null;
            result.StackSize = (int)Math.Min(got, int.MaxValue);
            return result;
        }
    }

    public class StorageStats
    {
        public int Cells;
        public long UsedBytes, TotalBytes;
        public int UsedTypes, TotalTypes;
    }
}
