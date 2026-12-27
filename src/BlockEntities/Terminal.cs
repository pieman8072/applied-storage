using System;
using System.Collections.Generic;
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
    /// <summary>
    /// The terminal's own slots. Plain terminal: [0] = "store" slot. Crafting terminal: [0..8] crafting grid,
    /// [9] output, [10] store slot. Anything shift-clicked from the player's inventory goes to the store slot, which
    /// empties itself into the network straight away.
    /// </summary>
    public class InventoryTerminal : InventoryGeneric
    {
        public const int GridSize = 3;
        public readonly bool Crafting;
        public int DepositIndex => Crafting ? 10 : 0;
        public int OutputIndex => Crafting ? 9 : -1;
        public BlockEntityTerminal Owner;

        public InventoryTerminal(bool crafting) : base(crafting ? 11 : 1, null, null, SlotFactory(crafting))
        {
            Crafting = crafting;
        }

        private static NewSlotDelegate SlotFactory(bool crafting)
        {
            return (id, self) => crafting && id == 9 ? new ItemSlotTerminalOutput(self) : new ItemSlot(self);
        }

        public ItemSlot[] GridSlots
        {
            get
            {
                var a = new ItemSlot[GridSize * GridSize];
                for (int i = 0; i < a.Length; i++) a[i] = this[i];
                return a;
            }
        }

        public ItemSlot DepositSlot => this[DepositIndex];
        public ItemSlot OutputSlot => Crafting ? this[OutputIndex] : null;

        /// <summary>
        /// Set while a chute puts something in the store slot. It goes on using the stack right after the move, so the slot
        /// mustn't empty itself before the chute marks it as changed.
        /// </summary>
        public bool ChuteFeeding;

        public override ItemSlot GetAutoPushIntoSlot(BlockFacing atBlockFace, ItemSlot fromSlot)
        {
            ItemSlot slot = base.GetAutoPushIntoSlot(atBlockFace, fromSlot);
            ChuteFeeding = slot != null;
            return slot;
        }

        public override WeightedSlot GetBestSuitedSlot(ItemSlot sourceSlot, ItemStackMoveOperation op, List<ItemSlot> skipSlots = null)
        {
            // Shift-click from the player's inventory: always into the network.
            ChuteFeeding = false;
            ItemSlot dep = DepositSlot;
            if (sourceSlot?.Inventory != this && dep.Empty && (skipSlots == null || !skipSlots.Contains(dep))
                && CellContents.CanStore(sourceSlot?.Itemstack))
            {
                return new WeightedSlot { slot = dep, weight = 4f };
            }
            return new WeightedSlot { slot = null, weight = 0 };
        }
    }

    /// <summary>
    /// The crafting terminal's result slot. Taking the result crafts it (checked against the grid at that moment),
    /// then the grid refills from the network. Shift-click crafts as many as fit. Everything happens on the server.
    /// </summary>
    public class ItemSlotTerminalOutput : ItemSlot
    {
        public ItemSlotTerminalOutput(InventoryBase inventory) : base(inventory) { }

        public override bool CanHold(ItemSlot sourceSlot) => false;
        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge) => false;
        public override ItemStack TakeOut(int quantity) => null;
        public override ItemStack TakeOutWhole() => null;

        // Number keys swap a slot with the hotbar by exchanging the stacks, which would hand out the result without using
        // the ingredients. Both are needed: the game calls the one or the other depending on which slot is the target.
        public override bool TryFlipWith(ItemSlot itemSlot) => false;
        protected override void FlipWith(ItemSlot withSlot) { }

        public override void ActivateSlot(ItemSlot sourceSlot, ref ItemStackMoveOperation op)
        {
            TryPutInto(sourceSlot, ref op);
        }

        public override int TryPutInto(ItemSlot sinkSlot, ref ItemStackMoveOperation op)
        {
            if (Empty || sinkSlot == null || Inventory?.Api?.Side != EnumAppSide.Server) return 0;
            if ((Inventory as InventoryTerminal)?.Owner is not BlockEntityCraftingTerminal owner) return 0;
            IPlayer player = op.ActingPlayer;
            if (player == null) return 0;
            int moved = owner.CraftInto(sinkSlot, player, op.ShiftDown ? 64 : 1);
            op.MovedQuantity = moved;
            return moved;
        }
    }

    /// <summary>What the server tells a terminal's viewers: status, storage totals and every stored item.</summary>
    public class TerminalSnapshot
    {
        public NetStatus Status;
        public StorageStats Stats = new StorageStats();
        public List<CellEntry> Items = new List<CellEntry>();

        public byte[] ToBytes()
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write((int)Status);
            w.Write(Stats.Cells);
            w.Write(Stats.UsedBytes);
            w.Write(Stats.TotalBytes);
            w.Write(Stats.UsedTypes);
            w.Write(Stats.TotalTypes);
            w.Write(Items.Count);
            foreach (CellEntry e in Items)
            {
                e.Proto.ToBytes(w);
                w.Write(e.Count);
            }
            w.Flush();
            return ms.ToArray();
        }

        public static TerminalSnapshot FromBytes(byte[] data, IWorldAccessor world)
        {
            var s = new TerminalSnapshot();
            using var ms = new MemoryStream(data);
            using var r = new BinaryReader(ms);
            s.Status = (NetStatus)r.ReadInt32();
            s.Stats.Cells = r.ReadInt32();
            s.Stats.UsedBytes = r.ReadInt64();
            s.Stats.TotalBytes = r.ReadInt64();
            s.Stats.UsedTypes = r.ReadInt32();
            s.Stats.TotalTypes = r.ReadInt32();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var stack = new ItemStack(r);
                long count = r.ReadInt64();
                if (!stack.ResolveBlockOrItem(world)) continue;
                s.Items.Add(new CellEntry { Proto = stack, Count = count });
            }
            return s;
        }

        /// <summary>A cheap fingerprint to tell whether anything changed since the last send.</summary>
        public int Fingerprint()
        {
            var h = new HashCode();
            h.Add(Status);
            h.Add(Stats.Cells);
            h.Add(Stats.UsedBytes);
            h.Add(Stats.TotalBytes);
            foreach (CellEntry e in Items)
            {
                h.Add(e.Proto.Id);
                h.Add(e.Proto.Class);
                h.Add(e.Count);
                h.Add(e.Proto.Attributes?.GetHashCode() ?? 0);
            }
            return h.ToHashCode();
        }
    }

    /// <summary>The ME terminal: shows the network's items and lets players take and store them.</summary>
    public class BlockEntityTerminal : BlockEntityOpenableContainer, INetworkNode, IOpenableNetworkBlock
    {
        public const int PacketExtract = 7001, PacketInsertCursor = 7002, PacketClearGrid = 7003, PacketRefresh = 7004;
        public const int PacketContents = 7100;
        /// <summary>Extract modes.</summary>
        public const int TakeStack = 0, TakeHalf = 1, TakeToInventory = 2;

        protected readonly InventoryTerminal inventory;
        /// <summary>Players with the terminal open, and what was last sent to each.</summary>
        private readonly Dictionary<string, Viewer> viewers = new Dictionary<string, Viewer>();
        private class Viewer { public int Fingerprint; public long SentMs; }
        private bool depositing;
        /// <summary>Set while the grid is changed in bulk, so the recipe is looked up once at the end.</summary>
        protected bool batching;
        protected string lastUserUid;

        public NodeState State { get; private set; } = new NodeState();
        public BlockPos NodePos => Pos;
        public virtual bool HasCraftingGrid => false;
        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => HasCraftingGrid ? "appliedstorage-craftingterminal" : "appliedstorage-terminal";
        public InventoryTerminal TerminalInventory => inventory;

        /// <summary>Last contents received (client).</summary>
        public TerminalSnapshot ClientSnapshot { get; private set; }

        public BlockEntityTerminal()
        {
            inventory = new InventoryTerminal(HasCraftingGrid);
            inventory.Owner = this;
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            inventory.Owner = this;
            NodeHelper.Register(api, this);
            if (api.Side == EnumAppSide.Server)
            {
                inventory.SlotModified += OnSlotModifiedServer;
                inventory.OnInventoryOpened += OnOpenedServer;
                inventory.OnInventoryClosed += OnClosedServer;
                RegisterGameTickListener(_ => Tick(), 500);
            }
        }

        /// <summary>Every 500 ms (server).</summary>
        internal void Tick()
        {
            // left over because the network was full or down
            if (!inventory.DepositSlot.Empty) DepositNow();
            SendContents(false);
        }

        // ------------------------------------------------------------------ land claims

        /// <summary>
        /// Which drives a player may use, by the same rule as opening a chest: a network can reach into somebody else's
        /// land claim. Null (all of them) if no player is known, like the game's own chutes. TestAccess and not
        /// TryAccess: that one sends the player an error for every drive.
        /// With <paramref name="claimsOnly"/> a player who is dead or a spectator still counts: only claims say no.
        /// </summary>
        protected System.Func<BlockPos, bool> DrivesFor(IPlayer player, bool claimsOnly = false)
        {
            if (player?.Entity == null) return null;
            var known = new Dictionary<BlockPos, bool>();
            return pos =>
            {
                if (!known.TryGetValue(pos, out bool ok))
                {
                    EnumWorldAccessResponse r = Api.World.Claims.TestAccess(player, pos, EnumBlockAccessFlags.Use);
                    ok = r == EnumWorldAccessResponse.Granted
                        || (claimsOnly && r != EnumWorldAccessResponse.LandClaimed && r != EnumWorldAccessResponse.DeniedByMod);
                    known[pos] = ok;
                }
                return ok;
            };
        }

        /// <summary>
        /// The drives the store slot may fill. The slot doesn't know who put something in it, so one player with the
        /// terminal open and the right to use the drive is enough; if nobody has it open, the last user counts.
        /// </summary>
        private System.Func<BlockPos, bool> DrivesForStoreSlot()
        {
            var rules = new List<System.Func<BlockPos, bool>>();
            foreach (string uid in viewers.Keys)
            {
                if (Api.World.PlayerByUid(uid) is IPlayer p && p.Entity != null) rules.Add(DrivesFor(p, true));
            }
            if (rules.Count == 0) return DrivesFor(lastUserUid == null ? null : Api.World.PlayerByUid(lastUserUid), true);
            return pos => rules.Exists(r => r(pos));
        }

        /// <summary>The network, if this terminal has a channel on it.</summary>
        public StorageNetwork OnlineNetwork
        {
            get
            {
                StorageNetwork net = NodeHelper.NetworkAt(Api, Pos);
                return net != null && net.IsOnline(Pos) ? net : null;
            }
        }

        public void OnNetworkUpdated(StorageNetwork net)
        {
            NodeState s = NodeState.From(net, Pos, true);
            foreach (Viewer v in viewers.Values) v.Fingerprint = 0; // resend contents
            if (Api?.Side == EnumAppSide.Server) DepositNow(); // something may have been left waiting while the network was down
            if (s.SameAs(State)) return;
            State = s;
            MarkDirty();
        }

        public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
        {
            if (Api.Side == EnumAppSide.Client)
            {
                toggleInventoryDialogClient(byPlayer, () => new GuiDialogTerminal(Block.GetPlacedBlockName(Api.World, Pos), inventory, Pos, Api as ICoreClientAPI, this));
            }
            return true;
        }

        private void OnOpenedServer(IPlayer player)
        {
            viewers[player.PlayerUID] = new Viewer();
            lastUserUid = player.PlayerUID;
            SendContents(true);
            OnUserChanged(player);
            SlotSync.Send(Api, player, Pos, inventory);
        }

        private void OnClosedServer(IPlayer player)
        {
            viewers.Remove(player.PlayerUID);
        }

        protected virtual void OnUserChanged(IPlayer player) { }

        // ------------------------------------------------------------------ contents sync

        public TerminalSnapshot BuildSnapshot(System.Func<BlockPos, bool> mayUse = null)
        {
            var snap = new TerminalSnapshot();
            StorageNetwork net = NodeHelper.NetworkAt(Api, Pos);
            if (net == null) { snap.Status = NetStatus.NoNetwork; return snap; }
            if (!net.IsOnline(Pos)) { snap.Status = NetStatus.NoChannel; return snap; }
            snap.Status = NetStatus.Online;
            snap.Items = net.ListContents(Api.World, out snap.Stats, mayUse);
            return snap;
        }

        /// <summary>Sends the contents to everyone with the terminal open, if they changed (or <paramref name="force"/>).</summary>
        public void SendContents(bool force)
        {
            if (viewers.Count == 0 || Api is not ICoreServerAPI sapi) return;
            long now = sapi.World.ElapsedMilliseconds;
            StorageNetwork net = NodeHelper.NetworkAt(Api, Pos);
            // One list for everybody, unless land claims keep them out of different drives.
            var lists = new Dictionary<string, (int Fingerprint, Lazy<byte[]> Data)>();
            foreach (string uid in new List<string>(viewers.Keys))
            {
                if (sapi.World.PlayerByUid(uid) is not IServerPlayer sp || sp.ConnectionState != EnumClientState.Playing)
                {
                    viewers.Remove(uid);
                    continue;
                }
                System.Func<BlockPos, bool> mayUse = DrivesFor(sp);
                string closed = net == null ? "" : string.Join(";", net.Drives.FindAll(d => !mayUse(d)));
                if (!lists.TryGetValue(closed, out var list))
                {
                    TerminalSnapshot snap = BuildSnapshot(mayUse);
                    lists[closed] = list = (snap.Fingerprint(), new Lazy<byte[]>(snap.ToBytes));
                }
                Viewer v = viewers[uid];
                if (!force && list.Fingerprint == v.Fingerprint && now - v.SentMs < 10000) continue;
                v.Fingerprint = list.Fingerprint;
                v.SentMs = now;
                sapi.Network.SendBlockEntityPacket(sp, Pos, PacketContents, list.Data.Value);
            }
        }

        public override void OnReceivedServerPacket(int packetid, byte[] data)
        {
            if (packetid == PacketContents)
            {
                ClientSnapshot = TerminalSnapshot.FromBytes(data, Api.World);
                (invDialog as GuiDialogTerminal)?.OnContentsChanged();
                return;
            }
            if (packetid == SlotSync.PacketSlots)
            {
                SlotSync.Read(inventory, data);
                return;
            }
            base.OnReceivedServerPacket(packetid, data);
        }

        public override void OnReceivedClientPacket(IPlayer fromPlayer, int packetid, byte[] data)
        {
            if (packetid < PacketExtract || packetid > PacketRefresh)
            {
                base.OnReceivedClientPacket(fromPlayer, packetid, data);
                return;
            }
            if (fromPlayer is not IServerPlayer player || !viewers.ContainsKey(player.PlayerUID)) return;
            if (player.Entity.Pos.SquareDistanceTo(Pos.ToVec3d().Add(0.5, 0.5, 0.5)) > 10 * 10) return;
            lastUserUid = player.PlayerUID;
            try
            {
                using var r = new BinaryReader(new MemoryStream(data ?? Array.Empty<byte>()));
                switch (packetid)
                {
                    case PacketExtract:
                    {
                        var proto = new ItemStack(r);
                        int mode = r.ReadInt32();
                        if (proto.ResolveBlockOrItem(Api.World)) ExtractFor(player, proto, mode);
                        break;
                    }
                    case PacketInsertCursor:
                        InsertCursor(player, r.ReadInt32());
                        break;
                    case PacketClearGrid:
                        ClearGrid(player);
                        break;
                }
            }
            catch (Exception e)
            {
                Api.Logger.Warning("[appliedstorage] Bad terminal packet {0} from {1}: {2}", packetid, player.PlayerName, e.Message);
            }
            SendContents(true);
        }

        /// <summary>Takes items out for a player: a stack or half a stack onto the mouse cursor, or a stack into the inventory.</summary>
        public void ExtractFor(IServerPlayer player, ItemStack proto, int mode)
        {
            StorageNetwork net = OnlineNetwork;
            if (net == null) return;
            IWorldAccessor world = Api.World;
            System.Func<BlockPos, bool> mayUse = DrivesFor(player);
            int max = Math.Max(1, proto.Collectible.MaxStackSize);
            long available = net.CountOf(world, proto, mayUse);
            if (available <= 0) return;
            if (mode == TakeToInventory)
            {
                ItemStack got = net.Extract(world, proto, Math.Min(max, available), mayUse);
                if (got == null) return;
                int before = got.StackSize;
                player.InventoryManager.TryGiveItemstack(got, true);
                if (got.StackSize > 0)
                {
                    long back = net.Insert(world, got, got.StackSize, mayUse);
                    got.StackSize -= (int)back;
                    if (got.StackSize > 0) world.SpawnItemEntity(got, player.Entity.Pos.XYZ);
                }
                return;
            }
            ItemSlot mouse = player.InventoryManager.MouseItemSlot;
            if (!mouse.Empty && !StackKey.Same(world, mouse.Itemstack, proto)) return;
            int room = mouse.Empty ? max : max - mouse.StackSize;
            if (room <= 0) return;
            int want = room;
            if (mode == TakeHalf)
            {
                want = (int)Math.Min(room, Math.Max(1, (Math.Min(available, max) + 1) / 2));
            }
            ItemStack taken = net.Extract(world, proto, want, mayUse);
            if (taken == null) return;
            if (mouse.Empty) mouse.Itemstack = taken;
            else
            {
                StackKey.Merge(world, mouse.Itemstack, mouse.StackSize, taken, taken.StackSize);
                mouse.Itemstack.StackSize += taken.StackSize;
            }
            mouse.MarkDirty();
        }

        /// <summary>Stores what the player holds on the mouse cursor: all of it (mode 0) or one (mode 1).</summary>
        public void InsertCursor(IServerPlayer player, int mode)
        {
            StorageNetwork net = OnlineNetwork;
            ItemSlot mouse = player.InventoryManager.MouseItemSlot;
            if (net == null || mouse.Empty) return;
            int amount = mode == 1 ? 1 : mouse.StackSize;
            long n = net.Insert(Api.World, mouse.Itemstack, amount, DrivesFor(player));
            if (n <= 0) return;
            mouse.Itemstack.StackSize -= (int)n;
            if (mouse.Itemstack.StackSize <= 0) mouse.Itemstack = null;
            mouse.MarkDirty();
        }

        /// <summary>Puts everything in the crafting grid back into the network (or the player's inventory if full).</summary>
        public void ClearGrid(IServerPlayer player)
        {
            if (!inventory.Crafting) return;
            StorageNetwork net = OnlineNetwork;
            System.Func<BlockPos, bool> mayUse = DrivesFor(player);
            batching = true;
            try
            {
            foreach (ItemSlot slot in inventory.GridSlots)
            {
                if (slot.Empty) continue;
                if (net != null)
                {
                    long n = net.Insert(Api.World, slot.Itemstack, slot.StackSize, mayUse);
                    slot.Itemstack.StackSize -= (int)n;
                    if (slot.Itemstack.StackSize <= 0) slot.Itemstack = null;
                }
                if (!slot.Empty && player != null)
                {
                    player.InventoryManager.TryGiveItemstack(slot.Itemstack, true);
                    if (slot.Itemstack.StackSize <= 0) slot.Itemstack = null;
                }
                slot.MarkDirty();
            }
            }
            finally
            {
                batching = false;
            }
            OnGridChanged();
        }

        private void OnSlotModifiedServer(int slotId)
        {
            if (slotId == inventory.DepositIndex)
            {
                if (inventory.ChuteFeeding) inventory.ChuteFeeding = false; // stored when the chute is done with the stack
                else DepositNow();
            }
            else if (!batching && inventory.Crafting && slotId < InventoryTerminal.GridSize * InventoryTerminal.GridSize)
            {
                OnGridChanged();
            }
        }

        protected virtual void OnGridChanged() { }

        /// <summary>Moves whatever is in the store slot into the network.</summary>
        public void DepositNow()
        {
            if (depositing) return;
            ItemSlot slot = inventory.DepositSlot;
            if (slot.Empty) return;
            StorageNetwork net = OnlineNetwork;
            if (net == null) return;
            depositing = true;
            try
            {
                long n = net.Insert(Api.World, slot.Itemstack, slot.StackSize, DrivesForStoreSlot());
                if (n > 0)
                {
                    slot.Itemstack.StackSize -= (int)n;
                    if (slot.Itemstack.StackSize <= 0) slot.Itemstack = null;
                    slot.MarkDirty();
                }
            }
            finally
            {
                depositing = false;
            }
        }

        public override void OnBlockBroken(IPlayer byPlayer = null)
        {
            // the crafting result is only a preview: never drop it
            if (inventory.OutputSlot != null) inventory.OutputSlot.Itemstack = null;
            base.OnBlockBroken(byPlayer);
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
            if (worldForResolving.Side == EnumAppSide.Client) (invDialog as GuiDialogTerminal)?.OnContentsChanged();
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            State.AppendInfo(dsc, false);
        }
    }

    /// <summary>The ME crafting terminal: a terminal with a 3x3 grid that refills from the network.</summary>
    public class BlockEntityCraftingTerminal : BlockEntityTerminal
    {
        public override bool HasCraftingGrid => true;

        /// <summary>The recipe the grid matches right now (server).</summary>
        public GridRecipe MatchingRecipe { get; private set; }

        /// <summary>Self-test only: recipes to look through instead of the game's, which only match for a real player.</summary>
        internal List<GridRecipe> TestRecipes;

        protected override void OnUserChanged(IPlayer player) => FindRecipe(player);

        protected override void OnGridChanged()
        {
            FindRecipe(lastUserUid == null ? null : Api.World.PlayerByUid(lastUserUid));
        }

        /// <summary>Looks for a recipe matching the grid (shaped recipes first, like the game's own grid) and shows its result.</summary>
        public void FindRecipe(IPlayer player)
        {
            ItemSlot output = inventory.OutputSlot;
            MatchingRecipe = null;
            ItemSlot[] grid = inventory.GridSlots;
            bool any = false;
            foreach (ItemSlot s in grid) any |= !s.Empty;
            if ((player != null || TestRecipes != null) && any)
            {
                List<GridRecipe> candidates = TestRecipes ?? Candidates(grid);
                for (int pass = 0; pass < 2 && MatchingRecipe == null; pass++)
                {
                    foreach (GridRecipe r in candidates)
                    {
                        if (r.Shapeless != (pass == 1)) continue;
                        bool match;
                        try { match = r.Matches(player, Api.World, grid, InventoryTerminal.GridSize); }
                        catch (Exception) { match = false; }
                        if (match)
                        {
                            MatchingRecipe = r;
                            break;
                        }
                    }
                }
            }
            if (MatchingRecipe != null)
            {
                MatchingRecipe.GenerateOutputStack(grid, output);
            }
            else
            {
                output.Itemstack = null;
            }
            output.MarkDirty();
        }

        /// <summary>Recipes that use at least one of the grid's items, using the game's own ingredient index when there is one.</summary>
        private List<GridRecipe> Candidates(ItemSlot[] grid)
        {
            var list = new List<GridRecipe>();
            var seen = new HashSet<GridRecipe>();
            var index = Api.World.FastSearchRecipesByIngredient;
            if (index == null || index.Count == 0)
            {
                foreach (GridRecipe r in Api.World.GridRecipes)
                {
                    if (r.Enabled) list.Add(r);
                }
                return list;
            }
            foreach (ItemSlot s in grid)
            {
                if (s.Empty) continue;
                foreach (var kv in index)
                {
                    if (!kv.Key.SatisfiesAsIngredient(s.Itemstack, false)) continue;
                    foreach (IRecipeBase rb in kv.Value)
                    {
                        if (rb is GridRecipe gr && gr.Enabled && seen.Add(gr)) list.Add(gr);
                    }
                }
            }
            return list;
        }

        /// <summary>Crafts the current result up to <paramref name="crafts"/> times into a slot; returns how many items went in.</summary>
        public int CraftInto(ItemSlot sink, IPlayer player, int crafts)
        {
            ItemSlot output = inventory.OutputSlot;
            if (sink.Inventory == inventory) return 0; // never into its own grid: that would change what is being used up
            System.Func<BlockPos, bool> mayUse = DrivesFor(player);
            int moved = 0;
            for (int i = 0; i < crafts && !output.Empty; i++)
            {
                ItemStack result = output.Itemstack.Clone();
                if (!sink.CanTakeFrom(output)) break;
                if (!sink.Empty && sink.Itemstack.Collectible.GetMergableQuantity(sink.Itemstack, result, EnumMergePriority.AutoMerge) < result.StackSize) break;
                int space = Math.Min(sink.MaxSlotStackSize, result.Collectible.MaxStackSize) - sink.StackSize;
                if (space < result.StackSize || !StillMatches(player)) break;

                // The result goes in first: the recipe may give something back (an empty container), and the game puts
                // that in the first free slot, which is this one as long as it is empty.
                if (sink.Empty) sink.Itemstack = result;
                else
                {
                    StackKey.Merge(Api.World, sink.Itemstack, sink.StackSize, result, result.StackSize);
                    sink.Itemstack.StackSize += result.StackSize;
                }
                int made = result.StackSize;
                UseIngredients(player, mayUse);
                sink.MarkDirty();
                moved += made;
            }
            return moved;
        }

        /// <summary>Whether the grid still makes the result that is shown; looks for another recipe if not.</summary>
        private bool StillMatches(IPlayer player)
        {
            if (MatchingRecipe == null) return false;
            bool still;
            try { still = MatchingRecipe.Matches(player, Api.World, inventory.GridSlots, InventoryTerminal.GridSize); }
            catch (Exception) { still = false; }
            if (!still) FindRecipe(player);
            return still;
        }

        /// <summary>Uses up the grid for one craft of the current result, then tops it up again from the network.</summary>
        private void UseIngredients(IPlayer player, System.Func<BlockPos, bool> mayUse)
        {
            ItemSlot[] grid = inventory.GridSlots;
            ItemSlot output = inventory.OutputSlot;
            var before = new ItemStack[grid.Length];
            for (int i = 0; i < grid.Length; i++)
            {
                if (grid[i].Empty) continue;
                before[i] = grid[i].Itemstack.Clone(); // with its count: some recipes use several from one slot
            }
            batching = true;
            try
            {
                if (!output.Itemstack.Collectible.ConsumeCraftingIngredients(grid, output, MatchingRecipe))
                {
                    MatchingRecipe.ConsumeInput(player, grid, InventoryTerminal.GridSize);
                }
                Refill(grid, before, mayUse);
                foreach (ItemSlot s in grid) s.MarkDirty();
            }
            finally
            {
                batching = false;
            }
            FindRecipe(player);
        }

        /// <summary>Tops up every grid slot from the network to what it held before the craft.</summary>
        public void Refill(ItemSlot[] grid, ItemStack[] before, System.Func<BlockPos, bool> mayUse = null)
        {
            StorageNetwork net = OnlineNetwork;
            if (net == null) return;
            for (int i = 0; i < grid.Length; i++)
            {
                if (before[i] == null) continue;
                ItemStack left = grid[i].Itemstack;
                if (left != null && !StackKey.Same(Api.World, left, before[i])) continue; // an emptied bucket, a worn tool
                int missing = before[i].StackSize - (left?.StackSize ?? 0);
                if (missing <= 0) continue;
                ItemStack got = net.Extract(Api.World, before[i], missing, mayUse);
                if (got == null) continue;
                if (left == null)
                {
                    grid[i].Itemstack = got;
                    continue;
                }
                StackKey.Merge(Api.World, left, left.StackSize, got, got.StackSize);
                left.StackSize += got.StackSize;
            }
        }
    }
}
