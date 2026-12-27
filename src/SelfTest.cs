using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AppliedStorage
{
    /// <summary>
    /// Checks the mod against the live game on a real server. Enabled by "SelfTestOnStart" in ModConfig/appliedstorage.json
    /// (CI writes it). Writes ModData/appliedstorage/selftest.txt with one PASS/FAIL/INFO line per check and a final DONE line.
    /// Dialogs and clicks need a real player, so the terminal is driven through the methods its packets call.
    /// </summary>
    public class SelfTest
    {
        private const string M = AppliedStorageModSystem.ModId;
        private readonly ICoreServerAPI sapi;
        private readonly ILogger log;
        private readonly List<string> lines = new List<string>();
        private int passed, failed;
        private bool finished;

        public SelfTest(ICoreServerAPI sapi, ILogger log)
        {
            this.sapi = sapi;
            this.log = log;
        }

        public void Schedule()
        {
            sapi.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
            {
                Guard("registry checks", RunRegistryTests);
                Guard("cell checks", RunCellTests);
                Guard("misc checks", RunMiscTests);
                StartWorldTests();
                sapi.Event.RegisterCallback(_ =>
                {
                    if (!finished)
                    {
                        Fail("world tests", "did not finish within 120 s");
                        Finish();
                    }
                }, 120000);
            });
        }

        private IWorldAccessor World => sapi.World;
        private Item GetItem(string path) => World.GetItem(new AssetLocation(M, path));
        private Block GetBlock(string path) => World.GetBlock(new AssetLocation(M, path));

        // ---------------------------------------------------------------- registries

        private void RunRegistryTests()
        {
            Check("controller is a network device (controller role)", GetBlock("controller") is BlockNetworkDevice c && c.Role == NetRole.Controller, "wrong class/role");
            CheckEntity(GetBlock("controller"), typeof(BlockEntityController));
            foreach (string side in new[] { "north", "east", "south", "west" })
            {
                Check($"drive-{side} is a drive", GetBlock("drive-" + side) is BlockNetworkDevice d && d.Role == NetRole.Drive, "wrong class/role");
                Check($"terminal-{side} is a terminal", GetBlock("terminal-" + side) is BlockNetworkDevice t && t.Role == NetRole.Terminal, "wrong class/role");
                Check($"craftingterminal-{side} is a terminal", GetBlock("craftingterminal-" + side) is BlockNetworkDevice t2 && t2.Role == NetRole.Terminal, "wrong class/role");
                Check($"drive-{side} turns to face the player", GetBlock("drive-" + side)?.BlockBehaviors?.Any(b => b.GetType().Name.Contains("HorizontalOrientable")) == true, "no HorizontalOrientable");
            }
            CheckEntity(GetBlock("drive-north"), typeof(BlockEntityDrive));
            CheckEntity(GetBlock("terminal-north"), typeof(BlockEntityTerminal));
            CheckEntity(GetBlock("craftingterminal-north"), typeof(BlockEntityCraftingTerminal));

            foreach (string kind in new[] { "normal", "dense" })
            {
                int n = World.Blocks.Count(b => b?.Code != null && b.Code.Domain == M && b.Code.Path.StartsWith($"cable-{kind}-") && b is BlockCable);
                Check($"all 64 {kind} cable variants are BlockCable", n == 64, $"{n}");
                var plain = GetBlock($"cable-{kind}-none") as BlockCable;
                Check($"{kind} cable code with arms", plain?.CodeWithConn("nsu")?.Path == $"cable-{kind}-nsu" && World.GetBlock(plain.CodeWithConn("nsu")) is BlockCable, plain?.CodeWithConn("nsu")?.Path ?? "missing");
                Check($"{kind} cable dense flag", (GetBlock($"cable-{kind}-none") as BlockCable)?.Dense == (kind == "dense"), "wrong");
            }

            foreach (string kind in new[] { "normal", "dense" })
            {
                var smart = World.Blocks.Where(b => b?.Code != null && b.Code.Domain == M && b.Code.Path.StartsWith($"smartcable-{kind}-")).ToList();
                Check($"all 64 smart {kind} cable variants are BlockCable", smart.Count == 64 && smart.All(b => b is BlockCable), $"{smart.Count}");
                Check($"every smart {kind} cable variant has the SmartCable block entity",
                    smart.All(b => b.EntityClass != null && World.ClassRegistry.GetBlockEntity(b.EntityClass) == typeof(BlockEntitySmartCable)), "missing");
                Check($"smart {kind} cable dense flag", (GetBlock($"smartcable-{kind}-none") as BlockCable)?.Dense == (kind == "dense"), "wrong");
                Check($"smart {kind} cable code with arms", (GetBlock($"smartcable-{kind}-none") as BlockCable)?.CodeWithConn("ew")?.Path == $"smartcable-{kind}-ew", "wrong");
                // the server drops block textures, so read the blocktype file the client builds them from
                var bt = sapi.Assets.TryGet(new AssetLocation(M, $"blocktypes/smartcable-{kind}.json"))?.ToObject<Newtonsoft.Json.Linq.JObject>();
                var tex = bt?["textures"] as Newtonsoft.Json.Linq.JObject;
                Check($"smart {kind} cable lists all 8 strand textures", tex != null && Enumerable.Range(0, 8).All(i => tex["s" + i] != null), tex == null ? "no textures" : "missing");
                Shape lights = Shape.TryGet(sapi, new AssetLocation(M, $"shapes/block/smartcable-lights-{kind}.json"));
                var names = new HashSet<string>(lights?.Elements?.Select(e => e.Name) ?? Enumerable.Empty<string>());
                string[] want = BlockEntitySmartCable.LitElements("neswud", 8);
                Check($"smart {kind} light shape has every strand element ({want.Length})", lights != null && want.All(names.Contains),
                    lights == null ? "shape missing" : string.Join(",", want.Where(n => !names.Contains(n)).Take(5)));
            }

            foreach (var (code, kb) in ItemStorageCell.Sizes)
            {
                Item cell = GetItem("storagecell-" + code);
                Check($"storagecell-{code} is a {kb}k cell", cell is ItemStorageCell sc && sc.Kilobytes == kb && sc.TotalBytes == kb * 1024L, cell?.GetType().Name ?? "missing");
                Check($"storagecomponent-{code} registered", GetItem("storagecomponent-" + code) != null, "missing");
            }
            Check("cellhousing registered", GetItem("cellhousing") != null, "missing");
            Check("logicprocessor registered", GetItem("logicprocessor") != null, "missing");

            int recipes = World.GridRecipes.Count(r => r.Output?.Code?.Domain == M);
            Check("grid recipes for the mod loaded (at least 16)", recipes >= 16, $"{recipes}");
            var outputs = new HashSet<string>(World.GridRecipes.Where(r => r.Output?.Code?.Domain == M).Select(r => r.Output.Code.Path));
            foreach (string o in new[] { "smartcable-normal-none", "smartcable-dense-none", "controller", "drive-north", "terminal-north", "craftingterminal-north", "cable-normal-none", "cable-dense-none",
                                         "storagecell-1k", "storagecell-64k", "storagecomponent-1k", "cellhousing", "logicprocessor" })
            {
                Check($"a recipe makes {o}", outputs.Contains(o), "none");
            }
            int resolved = World.GridRecipes.Count(r => r.Output?.Code?.Domain == M && r.Output.ResolvedItemStack != null);
            Info($"{resolved} of {recipes} mod recipes have a resolved output stack");

            foreach (string key in new[] { "info-online", "info-nochannel", "info-nonetwork", "info-channels", "info-channelmode",
                                           "status-online", "status-offline", "status-nonetwork", "status-nocells", "dialog-search",
                                           "dialog-sort-name", "dialog-sort-count", "dialog-clear", "slot-deposit", "slot-cells",
                                           "info-cell-bytes", "info-cell-types", "info-cell-items", "info-cable-channels", "info-cable-channels-nolimit", "blockhelp-open", "handbook-guide-text" })
            {
                CheckLang($"{M}:{key}", "lang");
            }
        }

        private void CheckEntity(Block b, Type expected)
        {
            if (b == null) { Fail($"block for {expected.Name}", "missing"); return; }
            Type t = b.EntityClass == null ? null : World.ClassRegistry.GetBlockEntity(b.EntityClass);
            Check($"{b.Code.Path} block entity is {expected.Name}", t == expected, t?.FullName ?? "none");
        }

        private void CheckLang(string key, string what)
        {
            string v = Lang.Get(key, "x", "y", "z", "w");
            string bare = key.Contains(':') ? key.Substring(key.IndexOf(':') + 1) : key;
            Check($"{what} '{key}' translated", v != key && v != bare && !string.IsNullOrWhiteSpace(v), $"got '{v}'");
        }

        // ---------------------------------------------------------------- cells (no world)

        private ItemStack Cell(string size) => new ItemStack(GetItem("storagecell-" + size));
        private ItemStack Stack(string code, int n = 1)
        {
            CollectibleObject c = (CollectibleObject)World.GetItem(new AssetLocation(code)) ?? World.GetBlock(new AssetLocation(code));
            return c == null ? null : new ItemStack(c, n);
        }

        private void RunCellTests()
        {
            ItemStack quartz = Stack("game:clearquartz");
            Check("vanilla clear quartz exists for tests", quartz != null, "missing");
            if (quartz == null) return;

            ItemStack cell = Cell("1k");
            CellContents c = CellContents.Read(cell, World);
            Check("empty 1k cell reads as empty", c != null && c.Entries.Count == 0 && c.UsedBytes == 0, "not empty");
            long n = c.Insert(World, quartz, 100000);
            Check("1k cell holds 8128 of one item ((1024 - 8) bytes x 8)", n == 8128, $"{n}");
            Check("1k cell is then full", c.UsedBytes == 1024 && c.Room(World, quartz) == 0, $"used {c.UsedBytes}");
            ItemStack flint = Stack("game:flint");
            Check("full cell has no room for a second kind", flint != null && c.Room(World, flint) == 0, flint == null ? "no flint" : $"{c.Room(World, flint)}");
            c.Write(cell);
            CellContents c2 = CellContents.Read(cell, World);
            Check("cell contents survive write/read", c2.Entries.Count == 1 && c2.TotalItems == 8128 && StackKey.Same(World, c2.Entries[0].Proto, quartz), $"{c2.Entries.Count} kinds, {c2.TotalItems}");
            long x = c2.Extract(World, quartz, 128);
            Check("extract takes 128", x == 128 && c2.TotalItems == 8000, $"{x}, left {c2.TotalItems}");
            Check("after taking 128 there is room for 64 of a second kind", c2.Room(World, flint) == 64, $"{c2.Room(World, flint)}");
            Check("ItemStorageCell.HasContents sees a filled cell", ItemStorageCell.HasContents(cell), "no");
            Check("a filled cell can't be stored in the network", !CellContents.CanStore(cell), "allowed");
            Check("an empty cell can be stored in the network", CellContents.CanStore(Cell("4k")), "refused");

            // 63 kinds max
            ItemStack big = Cell("64k");
            CellContents cb = CellContents.Read(big, World);
            List<ItemStack> kinds = World.Items.Where(i => i?.Code != null && i.Code.Domain == "game" && !(i is ItemStorageCell))
                .Take(64).Select(i => new ItemStack(i)).ToList();
            int stored = 0;
            foreach (ItemStack k in kinds.Take(63))
            {
                if (cb.Insert(World, k, 1) == 1) stored++;
            }
            Check("a cell takes 63 kinds of items", stored == 63, $"{stored}");
            Check("the 64th kind is refused", kinds.Count == 64 && cb.Insert(World, kinds[63], 1) == 0, "accepted");
            Check("64k cell bytes: 63 kinds x 512 + 8 items", cb.UsedBytes == 63 * 512 + 8, $"{cb.UsedBytes}");
            cb.Write(big);
            Check("63 kinds survive write/read", CellContents.Read(big, World).Entries.Count == 63, "lost some");

            // temperature doesn't split kinds
            ItemStack hot = quartz.Clone();
            hot.Attributes.SetFloat("temperatureTest", 1); // not ignored: a different kind
            Check("different attributes make a different kind", !StackKey.Same(World, hot, quartz), "same");
            ItemStack warm = quartz.Clone();
            var t = new Vintagestory.API.Datastructures.TreeAttribute();
            t.SetFloat("temperature", 500);
            warm.Attributes["temperature"] = t;
            Check("temperature does not make a different kind", StackKey.Same(World, warm, quartz), "different");
            ItemStack aged = quartz.Clone();
            var ts = new Vintagestory.API.Datastructures.TreeAttribute();
            ts["transitionedHours"] = new Vintagestory.API.Datastructures.FloatArrayAttribute(new float[] { 10f });
            aged.Attributes["transitionstate"] = ts;
            ItemStack fresh = quartz.Clone();
            var tf = new Vintagestory.API.Datastructures.TreeAttribute();
            tf["transitionedHours"] = new Vintagestory.API.Datastructures.FloatArrayAttribute(new float[] { 0f });
            fresh.Attributes["transitionstate"] = tf;
            Check("spoilage state does not make a different kind", StackKey.Same(World, aged, fresh), "different");
            StackKey.MergeTransitions(World, aged, 1, fresh, 3);
            float merged = ((Vintagestory.API.Datastructures.FloatArrayAttribute)((Vintagestory.API.Datastructures.ITreeAttribute)aged.Attributes["transitionstate"])["transitionedHours"]).value[0];
            Check("merging averages spoilage by count (10 x 1 + 0 x 3) / 4 = 2.5", Math.Abs(merged - 2.5f) < 0.001f, $"{merged}");

            // real food: an old batch last looked at 100 hours ago, plus the same amount of fresh food
            double now = World.Calendar.TotalHours;
            ItemStack oldBatch = SpoilingStack(4f, now - 100), freshBatch = SpoilingStack(0f, now);
            ItemStack foodCell = Cell("1k");
            CellContents fc = CellContents.Read(foodCell, World);
            fc.Insert(World, oldBatch, 10);
            fc.Insert(World, freshBatch, 10);
            Check("fresh food put in with an old batch gets half its age (4 + 100 hours), not all its waiting time",
                fc.Entries.Count == 1 && Math.Abs(AgeAt(fc.Entries[0].Proto, now) - 52) < 0.1, $"{fc.Entries.Count} kinds, {AgeAt(fc.Entries[0].Proto, now)} h");
            fc = CellContents.Read(Cell("1k"), World);
            fc.Insert(World, SpoilingStack(0f, now), 10);
            fc.Insert(World, SpoilingStack(4f, now - 100), 10);
            Check("the same the other way round", Math.Abs(AgeAt(fc.Entries[0].Proto, now) - 52) < 0.1, $"{AgeAt(fc.Entries[0].Proto, now)} h");
            ItemStack untouched = quartz.Clone();
            fc = CellContents.Read(Cell("1k"), World);
            fc.Insert(World, SpoilingStack(4f, now - 100), 10);
            fc.Insert(World, untouched, 10);
            Check("food nobody has looked at yet counts as fresh", Math.Abs(AgeAt(fc.Entries[0].Proto, now) - 52) < 0.1, $"{AgeAt(fc.Entries[0].Proto, now)} h");

            // items whose mod is missing stay in the cell when it is written again
            ItemStack modCell = Cell("1k");
            CellContents mc = CellContents.Read(modCell, World);
            mc.Insert(World, quartz, 5);
            mc.Write(modCell);
            var raw = (Vintagestory.API.Datastructures.ITreeAttribute)modCell.Attributes["cell"];
            var gone = new ItemStack(9999999, EnumItemClass.Item, 1, new Vintagestory.API.Datastructures.TreeAttribute(), World);
            raw.SetItemstack("s1", gone);
            raw.SetLong("c1", 7);
            raw.SetInt("n", 2);
            mc = CellContents.Read(modCell, World);
            Check("an item from a missing mod is not listed", mc.Entries.Count == 1 && mc.TotalItems == 5, $"{mc.Entries.Count} kinds");
            mc.Insert(World, quartz, 1);
            mc.Write(modCell);
            raw = (Vintagestory.API.Datastructures.ITreeAttribute)modCell.Attributes["cell"];
            Check("but it is kept when the cell changes", raw.GetInt("n") == 2 && raw.GetLong("c1") == 7 && raw.GetItemstack("s1")?.Id == 9999999, $"n = {raw.GetInt("n")}, count {raw.GetLong("c1")}");
            Check("and it takes up its room: 2 kinds x 8 + 13 items = 18 bytes", mc.UsedBytes == 18, $"{mc.UsedBytes}");
            Check("so the cell can't be filled past its size", mc.Room(World, quartz) == (1024 - 16) * 8 - 13, $"{mc.Room(World, quartz)}");

            // temperature is averaged by count, in both directions
            ItemStack cold = Stack("game:ingot-copper");
            if (cold == null) { Info("no copper ingot: temperature not tested"); return; }
            ItemStack glowing = cold.Clone();
            glowing.Collectible.SetTemperature(World, glowing, 1000);
            foreach (var (first, n1, second, n2, want) in new[] { (glowing, 1, cold, 63, 35.3f), (cold, 1, glowing, 63, 984.7f) })
            {
                CellContents tc = CellContents.Read(Cell("1k"), World);
                tc.Insert(World, first.Clone(), n1);
                tc.Insert(World, second.Clone(), n2);
                float temp = cold.Collectible.GetTemperature(World, tc.Entries[0].Proto);
                Check($"{n1} ingot at {first.Collectible.GetTemperature(World, first):0} degrees and {n2} at {second.Collectible.GetTemperature(World, second):0} average to about {want}",
                    tc.Entries.Count == 1 && tc.TotalItems == 64 && Math.Abs(temp - want) < 2, $"{tc.TotalItems} at {temp}");
            }
        }

        /// <summary>Quartz pretending to be food that had spoiled for some hours when it was last looked at.</summary>
        private ItemStack SpoilingStack(float hours, double lastUpdated)
        {
            ItemStack st = Stack("game:clearquartz");
            var t = new Vintagestory.API.Datastructures.TreeAttribute();
            t.SetDouble("createdTotalHours", lastUpdated);
            t.SetDouble("lastUpdatedTotalHours", lastUpdated);
            t["freshHours"] = new Vintagestory.API.Datastructures.FloatArrayAttribute(new float[] { 200f });
            t["transitionHours"] = new Vintagestory.API.Datastructures.FloatArrayAttribute(new float[] { 50f });
            t["transitionedHours"] = new Vintagestory.API.Datastructures.FloatArrayAttribute(new float[] { hours });
            st.Attributes["transitionstate"] = t;
            return st;
        }

        /// <summary>How far a stack will have spoiled when the game next looks at it.</summary>
        private static double AgeAt(ItemStack st, double now)
        {
            var t = (Vintagestory.API.Datastructures.ITreeAttribute)st.Attributes["transitionstate"];
            return ((Vintagestory.API.Datastructures.FloatArrayAttribute)t["transitionedHours"]).value[0] + now - t.GetDouble("lastUpdatedTotalHours");
        }

        private void RunMiscTests()
        {
            Check("count 999 shows as 999", GuiElementNetworkGrid.FormatCount(999) == "999", GuiElementNetworkGrid.FormatCount(999));
            Check("count 12345 shows as 12.3k", GuiElementNetworkGrid.FormatCount(12345) == "12.3k", GuiElementNetworkGrid.FormatCount(12345));
            Check("count 2500000 shows as 2.5M", GuiElementNetworkGrid.FormatCount(2500000) == "2.5M", GuiElementNetworkGrid.FormatCount(2500000));
            var cfg = new ModConfig();
            Check("default channel mode", cfg.GetMode() == ChannelMode.Default && cfg.ChannelMultiplier() == 1, cfg.GetMode().ToString());
            cfg.ChannelMode = "x3";
            Check("channel mode x3 (any case)", cfg.ChannelMultiplier() == 3, cfg.GetMode().ToString());
            cfg.ChannelMode = "None";
            Check("channel mode None = no limits", cfg.GetMode() == ChannelMode.Infinite && cfg.ChannelMultiplier() == 0, cfg.GetMode().ToString());
            Check("smart cable: 0 channels light nothing", BlockEntitySmartCable.StrandsFor(0, false, 1) == 0, "lit");
            Check("smart cable: 3 channels light 3 strands", BlockEntitySmartCable.StrandsFor(3, false, 1) == 3, $"{BlockEntitySmartCable.StrandsFor(3, false, 1)}");
            Check("smart cable: 8 channels light all 8", BlockEntitySmartCable.StrandsFor(8, false, 1) == 8, $"{BlockEntitySmartCable.StrandsFor(8, false, 1)}");
            Check("dense smart cable: 1 channel lights 1 strand", BlockEntitySmartCable.StrandsFor(1, true, 1) == 1, $"{BlockEntitySmartCable.StrandsFor(1, true, 1)}");
            Check("dense smart cable: 9 channels light 3 strands", BlockEntitySmartCable.StrandsFor(9, true, 1) == 3, $"{BlockEntitySmartCable.StrandsFor(9, true, 1)}");
            Check("dense smart cable: 32 channels light all 8", BlockEntitySmartCable.StrandsFor(32, true, 1) == 8, $"{BlockEntitySmartCable.StrandsFor(32, true, 1)}");
            Check("X2 mode: 8 channels on a smart cable light 4", BlockEntitySmartCable.StrandsFor(8, false, 2) == 4, $"{BlockEntitySmartCable.StrandsFor(8, false, 2)}");
            Check("lit strands only on connected arms", string.Join(",", BlockEntitySmartCable.LitElements("eu", 2)) == "LE0,LE1,LU0,LU1", string.Join(",", BlockEntitySmartCable.LitElements("eu", 2)));
            Check("no arms, no strands", BlockEntitySmartCable.LitElements("none", 5).Length == 0, "some");
            Info("Channel mode on this server: " + AppliedStorageModSystem.Config.GetMode());
        }

        // ---------------------------------------------------------------- world

        private void StartWorldTests()
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int cs = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(spawn.X / cs, spawn.Z / cs, new ChunkLoadOptions
            {
                OnLoaded = () => sapi.Event.EnqueueMainThreadTask(() =>
                {
                    if (!finished) Guard("world tests", RunWorldTests, true);
                    Finish();
                }, "appliedstorage-selftest")
            });
        }

        private BlockPos origin;
        private readonly List<BlockPos> placed = new List<BlockPos>();
        private BlockPos At(int dx, int dy, int dz) => origin.AddCopy(dx, dy, dz);
        private NetworkManager Nets => AppliedStorageModSystem.Networks;

        private void Put(string code, BlockPos p)
        {
            Block b = GetBlock(code);
            World.BlockAccessor.SetBlock(b.Id, p);
            placed.Add(p.Copy());
        }

        private void Clear(BlockPos p)
        {
            World.BlockAccessor.SetBlock(0, p);
        }

        /// <summary>Sets every cable's variant from its neighbours, the way placing them by hand would.</summary>
        private void Connect()
        {
            foreach (BlockPos p in placed)
            {
                if (World.BlockAccessor.GetBlock(p) is BlockCable c) c.UpdateConnections(World, p);
            }
            Nets.MarkDirty();
        }

        private void ClearAll()
        {
            foreach (BlockPos p in placed) Clear(p);
            placed.Clear();
            Nets.MarkDirty();
        }

        private void RunWorldTests()
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int y = Math.Min(sapi.WorldManager.MapSizeY - 20, sapi.World.SeaLevel + 90);
            origin = new BlockPos(spawn.X, y, spawn.Z, 0);
            for (int dx = -2; dx < 16; dx++)
                for (int dy = -1; dy < 4; dy++)
                    for (int dz = -2; dz < 3; dz++)
                        Clear(At(dx, dy, dz));

            RunBasicNetworkTest();
            ClearAll();
            RunUseTests();
            ClearAll();
            RunChannelTests();
            ClearAll();
            RunSmartCableTests();
            ClearAll();
        }

        private void RunSmartCableTests()
        {
            ModConfig cfg = AppliedStorageModSystem.Config;
            string oldMode = cfg.ChannelMode;
            try
            {
                cfg.ChannelMode = "Default";
                // controller - smart cables x1..x4 (x4 dense smart); terminal above x1, drives above x2 and x3
                Put("controller", At(0, 0, 0));
                Put("smartcable-normal-none", At(1, 0, 0));
                Put("smartcable-normal-none", At(2, 0, 0));
                Put("smartcable-normal-none", At(3, 0, 0));
                Put("terminal-north", At(1, 1, 0));
                Put("drive-north", At(2, 1, 0));
                Put("drive-north", At(3, 1, 0));
                Connect();
                Nets.UpdateNodesIfDirty();
                var s1 = World.BlockAccessor.GetBlockEntity(At(1, 0, 0)) as BlockEntitySmartCable;
                var s2 = World.BlockAccessor.GetBlockEntity(At(2, 0, 0)) as BlockEntitySmartCable;
                var s3 = World.BlockAccessor.GetBlockEntity(At(3, 0, 0)) as BlockEntitySmartCable;
                Check("placed smart cables have their block entity", s1 != null && s2 != null && s3 != null, "missing");
                if (s1 == null || s2 == null || s3 == null) return;
                Check("smart cable next to the controller carries all 3 channels", s1.Channels == 3 && s1.Lit == 3 && s1.Capacity == 8, $"{s1.Channels} ch, {s1.Lit} lit, cap {s1.Capacity}");
                Check("next smart cable carries 2", s2.Channels == 2 && s2.Lit == 2, $"{s2.Channels} ch, {s2.Lit} lit");
                Check("last smart cable carries 1", s3.Channels == 1 && s3.Lit == 1, $"{s3.Channels} ch, {s3.Lit} lit");
                Check("smart cable keeps its block entity when its arms change", World.BlockAccessor.GetBlock(At(3, 0, 0)).Code.Path == "smartcable-normal-wu"
                    && World.BlockAccessor.GetBlockEntity(At(3, 0, 0)) == s3, World.BlockAccessor.GetBlock(At(3, 0, 0)).Code.Path);

                // add a 4th device at the end: the counts follow
                Put("smartcable-normal-none", At(4, 0, 0));
                Put("drive-north", At(4, 1, 0));
                Connect();
                Nets.UpdateNodesIfDirty();
                Check("adding a drive raises the counts", s1.Channels == 4 && s3.Channels == 2, $"{s1.Channels}/{s3.Channels}");
                Check("the exchanged cable still reports", World.BlockAccessor.GetBlockEntity(At(3, 0, 0)) == s3 && s3.Lit == 2, $"{s3.Lit}");

                // remove the controller: ad-hoc network, every cable carries all 4
                Clear(At(0, 0, 0));
                Nets.MarkDirty();
                Nets.UpdateNodesIfDirty();
                Check("without a controller every smart cable shows all 4 channels", s1.Channels == 4 && s3.Channels == 4, $"{s1.Channels}/{s3.Channels}");

                // dense smart cable: 9 devices through it light 3 strands
                ClearAll();
                Put("controller", At(0, 0, 0));
                Put("smartcable-dense-none", At(1, 0, 0));
                for (int i = 2; i <= 4; i++) Put("cable-dense-none", At(i, 0, 0));
                int n = 0;
                for (int i = 2; i <= 4; i++)
                    foreach (var (dy, dz) in new[] { (1, 0), (0, 1), (0, -1) })
                    {
                        Put("drive-north", At(i, dy, dz));
                        n++;
                    }
                Connect();
                Nets.UpdateNodesIfDirty();
                var sd = World.BlockAccessor.GetBlockEntity(At(1, 0, 0)) as BlockEntitySmartCable;
                Check("dense smart cable carrying 9 channels lights 3 strands", sd != null && sd.Channels == 9 && sd.Lit == 3 && sd.Capacity == 32,
                    sd == null ? "missing" : $"{sd.Channels} ch, {sd.Lit} lit, cap {sd.Capacity}");

                cfg.ChannelMode = "Infinite";
                Nets.MarkDirty();
                Nets.UpdateNodesIfDirty();
                Check("Infinite mode: smart cable still counts channels, no limit shown", sd != null && sd.Channels == 9 && sd.Capacity == 0 && sd.Lit == 3,
                    sd == null ? "missing" : $"{sd.Channels} ch, {sd.Lit} lit, cap {sd.Capacity}");
                Info("Smart cable lights are drawn on the client (OnTesselation); check how they look in game.");
            }
            finally
            {
                cfg.ChannelMode = oldMode;
                Nets.MarkDirty();
            }
        }

        private void RunBasicNetworkTest()
        {
            // controller - cable - cable - drive - terminal - crafting terminal, in a row along +X
            Put("controller", At(0, 0, 0));
            Put("cable-normal-none", At(1, 0, 0));
            Put("cable-dense-none", At(2, 0, 0));
            Put("drive-north", At(3, 0, 0));
            Put("terminal-north", At(4, 0, 0));
            Put("craftingterminal-north", At(5, 0, 0));
            Put("cable-normal-none", At(7, 0, 0)); // not connected to anything
            Connect();

            Check("cable between two devices connects east-west", World.BlockAccessor.GetBlock(At(1, 0, 0)).Code.Path == "cable-normal-ew", World.BlockAccessor.GetBlock(At(1, 0, 0)).Code.Path);
            Check("dense cable connects east-west", World.BlockAccessor.GetBlock(At(2, 0, 0)).Code.Path == "cable-dense-ew", World.BlockAccessor.GetBlock(At(2, 0, 0)).Code.Path);
            Check("lonely cable has no arms", World.BlockAccessor.GetBlock(At(7, 0, 0)).Code.Path == "cable-normal-none", World.BlockAccessor.GetBlock(At(7, 0, 0)).Code.Path);
            Put("cable-normal-none", At(6, 0, 0));
            Connect();
            Check("placing a cable next to another connects both", World.BlockAccessor.GetBlock(At(7, 0, 0)).Code.Path == "cable-normal-w", World.BlockAccessor.GetBlock(At(7, 0, 0)).Code.Path);
            Put("cable-normal-none", At(6, 1, 0));
            Connect();
            Check("cable with neighbours west, east and up", World.BlockAccessor.GetBlock(At(6, 0, 0)).Code.Path == "cable-normal-ewu", World.BlockAccessor.GetBlock(At(6, 0, 0)).Code.Path);
            Check("the cable above connects down", World.BlockAccessor.GetBlock(At(6, 1, 0)).Code.Path == "cable-normal-d", World.BlockAccessor.GetBlock(At(6, 1, 0)).Code.Path);

            StorageNetwork net = Nets.GetNetwork(At(0, 0, 0));
            Check("network found from the controller", net != null, "null");
            if (net == null) return;
            Check("network has all 9 blocks", net.Members.Count == 9, $"{net.Members.Count}");
            Check("network has 1 controller, 1 drive, 2 terminals", net.Controllers.Count == 1 && net.Drives.Count == 1 && net.Terminals.Count == 2,
                $"{net.Controllers.Count}/{net.Drives.Count}/{net.Terminals.Count}");
            Check("all 3 devices have a channel", net.Online.Count == 3 && net.ChannelsUsed == 3, $"{net.Online.Count}");
            Check("same network object from the far cable", Nets.GetNetwork(At(7, 0, 0)) == net, "different");

            var drive = World.BlockAccessor.GetBlockEntity(At(3, 0, 0)) as BlockEntityDrive;
            var term = World.BlockAccessor.GetBlockEntity(At(4, 0, 0)) as BlockEntityTerminal;
            var craft = World.BlockAccessor.GetBlockEntity(At(5, 0, 0)) as BlockEntityCraftingTerminal;
            var ctrl = World.BlockAccessor.GetBlockEntity(At(0, 0, 0)) as BlockEntityController;
            Check("drive block entity", drive != null, "missing");
            Check("terminal block entity", term != null && !term.HasCraftingGrid, "missing");
            Check("crafting terminal block entity", craft != null && craft.HasCraftingGrid && craft.TerminalInventory.Count == 11, "missing");
            Check("controller block entity", ctrl != null, "missing");
            if (drive == null || term == null || craft == null || ctrl == null) return;

            Nets.UpdateNodesIfDirty();
            Check("drive hears it is online", drive.State.Status == NetStatus.Online, drive.State.Status.ToString());
            Check("controller counts 3 channels", ctrl.State.Channels == 3 && ctrl.State.Devices == 3, $"{ctrl.State.Channels}/{ctrl.State.Devices}");

            TerminalSnapshot empty = term.BuildSnapshot();
            Check("terminal with no cells: online, nothing stored", empty.Status == NetStatus.Online && empty.Items.Count == 0 && empty.Stats.Cells == 0, $"{empty.Status} {empty.Items.Count}");

            ItemStack quartz = Stack("game:clearquartz");
            ItemStack flint = Stack("game:flint");
            Check("nothing can be stored without cells", net.Insert(World, quartz, 10) == 0, "stored");

            drive.Inventory[0].Itemstack = Cell("1k");
            drive.Inventory[0].MarkDirty();
            drive.Inventory[1].Itemstack = Cell("4k");
            drive.Inventory[1].MarkDirty();
            Check("drive slot refuses non-cells", !drive.Inventory[2].CanHold(new DummySlot(quartz.Clone())), "accepted quartz");
            Check("drive slot takes cells", drive.Inventory[2].CanHold(new DummySlot(Cell("16k"))), "refused");

            long ins = net.Insert(World, quartz, 100);
            Check("network stores 100 quartz", ins == 100 && net.CountOf(World, quartz) == 100, $"{ins}");
            long ins2 = net.Insert(World, flint, 20000);
            Check("network spreads 20000 flint over two cells", ins2 == 20000 && net.CountOf(World, flint) == 20000, $"{ins2}");
            var stats = new StorageStats();
            var list = net.ListContents(World, out stats);
            Check("contents list 2 kinds, merged across cells", list.Count == 2 && list.Sum(e => e.Count) == 20100, $"{list.Count} kinds, {list.Sum(e => e.Count)}");
            Check("stats count 2 cells, 5k bytes", stats.Cells == 2 && stats.TotalBytes == 5 * 1024, $"{stats.Cells} cells, {stats.TotalBytes}");

            ItemStack got = net.Extract(World, quartz, 30);
            Check("extract 30 quartz", got != null && got.StackSize == 30 && StackKey.Same(World, got, quartz) && net.CountOf(World, quartz) == 70, got?.StackSize.ToString() ?? "null");
            ItemStack many = net.Extract(World, flint, 15000);
            Check("extract 15000 flint from two cells", many != null && many.StackSize == 15000 && net.CountOf(World, flint) == 5000, many?.StackSize.ToString() ?? "null");
            net.Insert(World, many, many.StackSize);

            TerminalSnapshot snap = term.BuildSnapshot();
            Check("terminal snapshot shows 2 kinds", snap.Status == NetStatus.Online && snap.Items.Count == 2, $"{snap.Status} {snap.Items.Count}");
            TerminalSnapshot back = TerminalSnapshot.FromBytes(snap.ToBytes(), World);
            Check("snapshot survives the network packet", back.Items.Count == 2 && back.Items.Sum(e => e.Count) == 20070 && back.Stats.Cells == 2,
                $"{back.Items.Count} kinds {back.Items.Sum(e => e.Count)}");
            int fp1 = snap.Fingerprint();
            net.Insert(World, quartz, 1);
            Check("fingerprint changes when contents change", term.BuildSnapshot().Fingerprint() != fp1, "same");

            // store slot
            long before = net.CountOf(World, quartz);
            term.TerminalInventory.DepositSlot.Itemstack = quartz.Clone();
            term.TerminalInventory.DepositSlot.Itemstack.StackSize = 5;
            term.TerminalInventory.DepositSlot.MarkDirty();
            Check("store slot empties into the network", term.TerminalInventory.DepositSlot.Empty && net.CountOf(World, quartz) == before + 5,
                $"slot {(term.TerminalInventory.DepositSlot.Empty ? "empty" : "full")}, {net.CountOf(World, quartz) - before}");
            var ws = term.TerminalInventory.GetBestSuitedSlot(new DummySlot(flint.Clone()), new ItemStackMoveOperation(World, EnumMouseButton.Left, EnumModifierKey.SHIFT, EnumMergePriority.AutoMerge, 1), null);
            Check("shift-click goes to the store slot", ws.slot == term.TerminalInventory.DepositSlot && ws.weight > 0, $"{ws.slot?.GetType().Name} {ws.weight}");
            var wsCell = term.TerminalInventory.GetBestSuitedSlot(new DummySlot(drive.Inventory[0].Itemstack.Clone()), new ItemStackMoveOperation(World, EnumMouseButton.Left, EnumModifierKey.SHIFT, EnumMergePriority.AutoMerge, 1), null);
            Check("a filled cell is not shift-clicked into the network", wsCell.slot == null, "accepted");

            // crafting terminal refill and clear
            ItemSlot[] grid = craft.TerminalInventory.GridSlots;
            var protos = new ItemStack[9];
            protos[0] = quartz.Clone();
            protos[4] = flint.Clone();
            long q0 = net.CountOf(World, quartz), f0 = net.CountOf(World, flint);
            craft.Refill(grid, protos);
            Check("crafting grid refills emptied slots from the network", !grid[0].Empty && !grid[4].Empty && grid[1].Empty
                && net.CountOf(World, quartz) == q0 - 1 && net.CountOf(World, flint) == f0 - 1, "not refilled");
            craft.ClearGrid(null);
            protos[0].StackSize = 4; // a recipe that used 4 from one slot
            craft.Refill(grid, protos);
            Check("a slot that held 4 is refilled with 4", grid[0].StackSize == 4 && grid[4].StackSize == 1, $"{grid[0].StackSize}, {grid[4].StackSize}");
            craft.ClearGrid(null);
            Check("clear grid puts everything back", grid.All(s => s.Empty) && net.CountOf(World, quartz) == q0 && net.CountOf(World, flint) == f0, "items left");
            Check("crafting output is empty with an empty grid", craft.TerminalInventory.OutputSlot.Empty, "has output");
            Check("crafting output slot refuses items", !craft.TerminalInventory.OutputSlot.CanHold(new DummySlot(quartz.Clone())), "accepted");
            Info("Recipe matching in the crafting terminal needs a real player (GridRecipe.Matches); check it in game.");

            // a cell pulled out keeps its contents and the network forgets them
            ItemStack cell0 = drive.Inventory[0].Itemstack;
            drive.Inventory[0].Itemstack = null;
            drive.Inventory[0].MarkDirty();
            Check("taking a cell out removes its items from the network", net.CountOf(World, quartz) < q0, $"{net.CountOf(World, quartz)}");
            Check("the cell keeps its items", CellContents.Read(cell0, World).TotalItems > 0, "empty");
            drive.Inventory[0].Itemstack = cell0;
            drive.Inventory[0].MarkDirty();
            Check("putting it back restores them", net.CountOf(World, quartz) == q0, $"{net.CountOf(World, quartz)}");

            // food taken from two cells at once is averaged too
            double now = World.Calendar.TotalHours;
            foreach (var (slotNo, hours) in new[] { (5, 10f), (6, 30f) })
            {
                ItemStack fcell = Cell("1k");
                CellContents fcc = CellContents.Read(fcell, World);
                fcc.Insert(World, SpoilingStack(hours, now), 20);
                fcc.Write(fcell);
                drive.Inventory[slotNo].Itemstack = fcell;
            }
            ItemStack mixed = net.Extract(World, SpoilingStack(0, now), net.CountOf(World, quartz));
            Check("taking the same food from several cells averages its age", mixed != null && AgeAt(mixed, now) > 5 && AgeAt(mixed, now) < 30, mixed == null ? "null" : $"{mixed.StackSize} at {AgeAt(mixed, now)} h");
            net.Insert(World, mixed, mixed.StackSize);
            drive.Inventory[5].Itemstack = drive.Inventory[6].Itemstack = null;

            // something left in the store slot while the network was down goes in when it is back
            ItemSlot store = term.TerminalInventory.DepositSlot;
            store.Itemstack = flint.Clone();
            store.Itemstack.StackSize = 3;
            long flintBefore = net.CountOf(World, flint);
            Nets.MarkDirty();
            Nets.UpdateNodesIfDirty();
            Check("a full store slot is emptied when the network comes back", store.Empty && net.CountOf(World, flint) == flintBefore + 3, $"{store.StackSize} left");

            // a cable-only chunk loading at the edge of a network
            net = Nets.GetNetwork(At(3, 0, 0));
            Check("no unloaded chunks around the test network", net.UnloadedColumns.Count == 0, $"{net.UnloadedColumns.Count}");
            int ver = Nets.Version;
            Nets.OnColumnLoaded(5, 5);
            Nets.GetNetwork(At(3, 0, 0));
            Check("a chunk loading elsewhere doesn't rebuild networks", Nets.Version == ver, "rebuilt");
            net.UnloadedColumns.Add((5, 5));
            Nets.OnColumnLoaded(5, 5);
            Nets.GetNetwork(At(3, 0, 0));
            Check("a chunk loading at a network's edge rebuilds it", Nets.Version == ver + 1, "not rebuilt");

            // breaking the link
            Clear(At(2, 0, 0));
            Nets.MarkDirty();
            StorageNetwork split = Nets.GetNetwork(At(3, 0, 0));
            Check("removing the dense cable splits the network", split != null && split.Controllers.Count == 0 && split.Drives.Count == 1, split == null ? "null" : $"{split.Controllers.Count} controllers");
            Check("without a controller 3 devices still work (ad-hoc)", split != null && split.Online.Count == 3, $"{split?.Online.Count}");
            Nets.UpdateNodesIfDirty();
            Check("controller now sees no devices", ctrl.State.Devices == 0, $"{ctrl.State.Devices}");

            // drop rule: the crafting preview never drops
            craft.TerminalInventory.OutputSlot.Itemstack = quartz.Clone();
            craft.OnBlockBroken(null);
            Check("breaking a crafting terminal doesn't drop the result preview", craft.TerminalInventory.OutputSlot.Empty, "kept");
        }

        /// <summary>Crafting, storing and what players see, on a small network of its own.</summary>
        private void RunUseTests()
        {
            Put("controller", At(0, 0, 0));
            Put("drive-north", At(1, 0, 0));
            Put("terminal-north", At(2, 0, 0));
            Put("craftingterminal-north", At(3, 0, 0));
            Connect();
            Nets.UpdateNodesIfDirty();
            StorageNetwork net = Nets.GetNetwork(At(0, 0, 0));
            var drive = World.BlockAccessor.GetBlockEntity(At(1, 0, 0)) as BlockEntityDrive;
            var term = World.BlockAccessor.GetBlockEntity(At(2, 0, 0)) as BlockEntityTerminal;
            var craft = World.BlockAccessor.GetBlockEntity(At(3, 0, 0)) as BlockEntityCraftingTerminal;
            if (net == null || drive == null || term == null || craft == null) { Fail("network for the crafting tests", "missing"); return; }
            drive.Inventory[0].Itemstack = Cell("1k");
            drive.Inventory[1].Itemstack = Cell("4k");
            drive.Inventory[0].MarkDirty();
            net.Insert(World, Stack("game:clearquartz"), 1000);
            net.Insert(World, Stack("game:flint"), 100);
            RunCraftingTest(net, craft);
            RunStoreSlotTest(net, term, drive);
        }

        /// <summary>
        /// A recipe that matches without a player (the game's own check asks the player's events first). Using up the
        /// ingredients is the game's code. It can give something back the way the game does: to the first free slot.
        /// </summary>
        private class TestRecipe : GridRecipe
        {
            public InventoryBase Pockets;
            public ItemStack GivesBack;

            public TestRecipe(IWorldAccessor world, ItemStack from, int amount, ItemStack to)
            {
                Name = new AssetLocation(M, "selftest");
                Width = Height = 1;
                ResolvedIngredients = new[] { Part(world, from, amount) };
                Output = Part(world, to, 1);
            }

            private static CraftingRecipeIngredient Part(IWorldAccessor world, ItemStack stack, int amount)
            {
                var part = new CraftingRecipeIngredient { Type = stack.Class, Code = stack.Collectible.Code, Quantity = amount, Id = "A" };
                part.Resolve(world, "Applied Storage self-test");
                return part;
            }

            public override bool Matches(IPlayer forPlayer, IWorldAccessor world, ItemSlot[] slots, int gridWidth)
                => MatchesAtPosition(0, 0, slots, gridWidth, Width, ResolvedIngredients);

            public override bool ConsumeInput(IPlayer byPlayer, ItemSlot[] slots, int gridWidth)
            {
                bool ok = base.ConsumeInput(byPlayer, slots, gridWidth);
                if (GivesBack != null)
                {
                    var from = new DummySlot(GivesBack.Clone());
                    from.TryPutInto(Pockets.Api.World, Pockets.GetBestSuitedSlot(from).slot, from.StackSize);
                }
                return ok;
            }
        }

        /// <summary>Crafting: whatever way the result is taken, the items before and after have to add up.</summary>
        private void RunCraftingTest(StorageNetwork net, BlockEntityCraftingTerminal craft)
        {
            ItemStack quartz = Stack("game:clearquartz"), stick = Stack("game:stick"), bone = Stack("game:bone");
            if (stick == null || bone == null) { Fail("crafting test items", "no stick or bone"); return; }
            InventoryTerminal inv = craft.TerminalInventory;
            ItemSlot[] grid = inv.GridSlots;
            var pockets = new InventoryGeneric(10, "appliedstorageselftest", "1", sapi);
            int InPockets(ItemStack kind) => pockets.Where(s => StackKey.Same(World, s.Itemstack, kind)).Sum(s => s.StackSize);
            long Quartz() => net.CountOf(World, quartz) + grid.Sum(s => s.StackSize) + InPockets(quartz);
            void Fill(int n)
            {
                grid[0].Itemstack = quartz.Clone();
                grid[0].Itemstack.StackSize = n;
                grid[0].MarkDirty();
            }
            void Reset()
            {
                craft.ClearGrid(null);
                foreach (ItemSlot s in pockets) s.Itemstack = null;
            }

            try
            {
                var one = new TestRecipe(World, quartz, 1, stick) { Pockets = pockets };
                craft.TestRecipes = new List<GridRecipe> { one };

                // number keys: the game swaps two slots, and either of them can be the target
                Fill(1);
                Check("the grid shows the recipe's result", inv.OutputSlot.StackSize == 1 && StackKey.Same(World, inv.OutputSlot.Itemstack, stick), $"{inv.OutputSlot.StackSize}");
                long q = Quartz();
                for (int i = 0; i < 4; i++)
                {
                    inv.TryFlipItems(inv.OutputIndex, pockets[i]);
                    pockets.TryFlipItems(i, inv.OutputSlot);
                    grid[0].MarkDirty(); // shows the result again, like reopening the terminal
                }
                Check("number keys don't hand out the result for free", InPockets(stick) == 0 && Quartz() == q && inv.OutputSlot.StackSize == 1, $"{InPockets(stick)} results for {q - Quartz()} ingredients");
                pockets[0].Itemstack = quartz.Clone();
                inv.TryFlipItems(inv.OutputIndex, pockets[0]);
                pockets.TryFlipItems(0, inv.OutputSlot);
                Check("number keys don't put anything in the result slot", InPockets(quartz) == 1 && StackKey.Same(World, inv.OutputSlot.Itemstack, stick), $"{InPockets(quartz)} left");
                Reset();

                // one click: onto an empty cursor, onto the same item, onto something else
                Fill(1);
                q = Quartz();
                var cursor = new DummySlot();
                int n = craft.CraftInto(cursor, null, 1);
                Check("one click makes one result from one ingredient", n == 1 && cursor.StackSize == 1 && Quartz() == q - 1, $"{cursor.StackSize} results for {q - Quartz()} ingredients");
                n = craft.CraftInto(cursor, null, 1);
                Check("a second click adds one to the cursor", n == 1 && cursor.StackSize == 2 && Quartz() == q - 2, $"{cursor.StackSize} results for {q - Quartz()} ingredients");
                cursor.Itemstack = bone.Clone();
                n = craft.CraftInto(cursor, null, 1);
                Check("with something else on the cursor nothing is made or used", n == 0 && cursor.StackSize == 1 && Quartz() == q - 2, $"{n} made, {q - Quartz()} used");
                cursor.Itemstack = stick.Clone();
                cursor.Itemstack.StackSize = stick.Collectible.MaxStackSize;
                n = craft.CraftInto(cursor, null, 1);
                Check("with a full stack on the cursor nothing is made or used", n == 0 && cursor.StackSize == stick.Collectible.MaxStackSize && Quartz() == q - 2, $"{n} made, {q - Quartz()} used");
                Check("the result can't be crafted into the terminal's own slots", craft.CraftInto(grid[1], null, 1) == 0 && grid[1].Empty && Quartz() == q - 2, "accepted");
                Reset();

                // shift-click: the slot is topped up after every craft
                Fill(1);
                q = Quartz();
                n = craft.CraftInto(pockets.GetBestSuitedSlot(inv.OutputSlot).slot, null, 64);
                Check("shift-click makes a stack and uses as many ingredients", n == Math.Min(64, stick.Collectible.MaxStackSize) && InPockets(stick) == n && Quartz() == q - n && grid[0].StackSize == 1,
                    $"{InPockets(stick)} results for {q - Quartz()} ingredients, {grid[0].StackSize} in the grid");
                Reset();
                craft.TestRecipes[0] = new TestRecipe(World, quartz, 4, stick);
                foreach (int start in new[] { 4, 6 })
                {
                    Fill(start);
                    q = Quartz();
                    n = craft.CraftInto(pockets.GetBestSuitedSlot(inv.OutputSlot).slot, null, 10);
                    Check($"4 per craft, {start} in the slot: 10 crafts use 40 and the slot is full again", n == 10 && InPockets(stick) == 10 && Quartz() == q - 40 && grid[0].StackSize == start,
                        $"{InPockets(stick)} results for {q - Quartz()} ingredients, {grid[0].StackSize} in the slot");
                    Reset();
                }

                // a drive the player has no rights to (land claim) is not used for refilling
                Fill(4);
                var before = new[] { grid[0].Itemstack.Clone(), null, null, null, null, null, null, null, null };
                grid[0].Itemstack.StackSize = 1;
                q = Quartz();
                craft.Refill(grid, before, _ => false);
                Check("the grid isn't refilled from drives the player may not use", grid[0].StackSize == 1 && Quartz() == q, $"{grid[0].StackSize}");
                Reset();

                // a recipe that gives something back (an empty bucket...): it wants the first free slot too
                craft.TestRecipes[0] = new TestRecipe(World, quartz, 1, stick) { Pockets = pockets, GivesBack = bone };
                foreach (int crafts in new[] { 1, 5 })
                {
                    Fill(1);
                    q = Quartz();
                    n = craft.CraftInto(pockets.GetBestSuitedSlot(inv.OutputSlot).slot, null, crafts);
                    Check($"{crafts} x a recipe that gives something back: every result and everything given back arrives",
                        n == crafts && InPockets(stick) == crafts && InPockets(bone) == crafts && Quartz() == q - crafts, $"{InPockets(stick)} results, {InPockets(bone)} given back, {q - Quartz()} ingredients");
                    Reset();
                }
            }
            finally
            {
                craft.TestRecipes = null;
                Reset();
            }
        }

        /// <summary>The store slot (left-overs, chutes), land claims, and what other players get to see.</summary>
        private void RunStoreSlotTest(StorageNetwork net, BlockEntityTerminal term, BlockEntityDrive drive)
        {
            ItemStack flint = Stack("game:flint");
            ItemSlot store = term.TerminalInventory.DepositSlot;
            long f0 = net.CountOf(World, flint);

            // no room, then room again: nothing about the network changed, so only the tick can do it
            ItemStack[] cells = { drive.Inventory[0].Itemstack, drive.Inventory[1].Itemstack };
            drive.Inventory[0].Itemstack = drive.Inventory[1].Itemstack = null;
            store.Itemstack = flint.Clone();
            store.Itemstack.StackSize = 3;
            store.MarkDirty();
            term.Tick();
            Check("without room the items wait in the store slot", store.StackSize == 3, $"{store.StackSize}");
            drive.Inventory[0].Itemstack = cells[0];
            drive.Inventory[1].Itemstack = cells[1];
            drive.Inventory[0].MarkDirty();
            term.Tick();
            Check("they go in by themselves once there is room", store.Empty && net.CountOf(World, flint) == f0 + 3, $"{store.StackSize} left, {net.CountOf(World, flint) - f0} stored");

            // a real hopper on top of the terminal, run by hand
            Block hopper = World.GetBlock(new AssetLocation("game:hopper"));
            BlockPos above = term.Pos.UpCopy();
            if (hopper != null) World.BlockAccessor.SetBlock(hopper.Id, above);
            if (World.BlockAccessor.GetBlockEntity(above) is Vintagestory.GameContent.BlockEntityItemFlow flow)
            {
                placed.Add(above);
                flow.Inventory[0].Itemstack = flint.Clone();
                flow.Inventory[0].Itemstack.StackSize = 5;
                string error = null;
                try { for (int i = 0; i < 200 && !flow.Inventory[0].Empty; i++) flow.MoveItem(0.2f); }
                catch (Exception e) { error = e.GetType().Name; }
                term.Tick();
                Check("a hopper feeds the terminal without errors", error == null && flow.Inventory.Empty && store.Empty && net.CountOf(World, flint) == f0 + 8,
                    $"{error ?? "no error"}, {flow.Inventory[0].StackSize} left, {net.CountOf(World, flint) - f0 - 3} of 5 stored");
                flow.Inventory[0].Itemstack = null;
                Clear(above);
            }
            else Info("no game:hopper: chutes not tested");

            // land claims: a closed drive is not listed, not taken from and not filled
            System.Func<BlockPos, bool> closed = p => !p.Equals(drive.Pos);
            long f1 = net.CountOf(World, flint);
            var stats = new StorageStats();
            Check("a drive the player may not use isn't listed", net.ListContents(World, out stats, closed).Count == 0 && stats.Cells == 0 && net.CountOf(World, flint, closed) == 0, "listed");
            Check("nothing can be taken from it", net.Extract(World, flint, 10, closed) == null && net.CountOf(World, flint) == f1, "taken");
            Check("nothing can be put in it", net.Insert(World, flint, 10, closed) == 0 && net.CountOf(World, flint) == f1, "stored");
            Check("a drive the player may use works as always", net.Insert(World, flint, 10, _ => true) == 10 && net.Extract(World, flint, 10, _ => true)?.StackSize == 10 && net.CountOf(World, flint) == f1, "refused");

            // what others see: the numbers on the drive, and the slots when they open it
            drive.SendUsage();
            long used = 0;
            foreach (ItemSlot s in drive.Inventory) used += CellContents.Read(s.Itemstack, World)?.UsedBytes ?? 0;
            Check("the drive shows its bytes after the terminal was used", drive.Cells == 2 && drive.UsedBytes == used && used > 0 && drive.TotalBytes == 5 * 1024, $"{drive.Cells} cells, {drive.UsedBytes} of {drive.TotalBytes}, should be {used}");
            var seen = new InventoryGeneric(BlockEntityDrive.SlotCount, "appliedstorageselftest", "2", sapi);
            SlotSync.Read(seen, SlotSync.ToBytes(drive.Inventory));
            long seenUsed = 0;
            foreach (ItemSlot s in seen) seenUsed += CellContents.Read(s.Itemstack, World)?.UsedBytes ?? 0;
            Check("a player who opens the drive is sent all its slots", seenUsed == used && seen.DirtySlots.Count == BlockEntityDrive.SlotCount, $"{seenUsed} of {used} bytes, {seen.DirtySlots.Count} slots redrawn");
        }

        private void RunChannelTests()
        {
            ModConfig cfg = AppliedStorageModSystem.Config;
            string oldMode = cfg.ChannelMode;
            try
            {
                // controller, then a spine of 9 cables; a drive above each of the last 9 cables
                Put("controller", At(0, 0, 0));
                for (int i = 1; i <= 10; i++) Put("cable-normal-none", At(i, 0, 0));
                for (int i = 2; i <= 10; i++) Put("drive-north", At(i, 1, 0));
                Connect();

                cfg.ChannelMode = "Default";
                Nets.MarkDirty();
                StorageNetwork net = Nets.GetNetwork(At(0, 0, 0));
                Check("9 drives behind one normal cable: 8 get a channel", net.Online.Count == 8 && net.OfflineCount == 1, $"{net.Online.Count} online");
                Check("the drive farthest away is the one left out", !net.IsOnline(At(10, 1, 0)), "farthest is online");

                Clear(At(1, 0, 0));
                Put("cable-dense-none", At(1, 0, 0));
                for (int i = 2; i <= 10; i++) { Clear(At(i, 0, 0)); Put("cable-dense-none", At(i, 0, 0)); }
                Connect();
                net = Nets.GetNetwork(At(0, 0, 0));
                Check("with dense cables all 9 get a channel", net.Online.Count == 9, $"{net.Online.Count}");

                for (int i = 1; i <= 10; i++) { Clear(At(i, 0, 0)); Put("cable-normal-none", At(i, 0, 0)); }
                Connect();
                cfg.ChannelMode = "X2";
                Nets.MarkDirty();
                net = Nets.GetNetwork(At(0, 0, 0));
                Check("X2 mode: a normal cable carries 16", net.Online.Count == 9, $"{net.Online.Count}");

                cfg.ChannelMode = "Infinite";
                Nets.MarkDirty();
                net = Nets.GetNetwork(At(0, 0, 0));
                Check("Infinite mode: everything online", net.Online.Count == 9, $"{net.Online.Count}");

                // no controller: ad-hoc network
                Clear(At(0, 0, 0));
                cfg.ChannelMode = "Default";
                Nets.MarkDirty();
                net = Nets.GetNetwork(At(1, 0, 0));
                Check("no controller and 9 devices: nothing works", net.Controllers.Count == 0 && net.Online.Count == 0, $"{net.Online.Count}");
                Clear(At(10, 1, 0));
                Nets.MarkDirty();
                net = Nets.GetNetwork(At(1, 0, 0));
                Check("no controller and 8 devices: all work", net.Online.Count == 8, $"{net.Online.Count}");
                cfg.ChannelMode = "X2";
                Put("drive-north", At(10, 1, 0));
                Nets.MarkDirty();
                net = Nets.GetNetwork(At(1, 0, 0));
                Check("no controller, X2 mode: 9 devices work", net.Online.Count == 9, $"{net.Online.Count}");

                // a controller side carries 32 (x m): 33 devices next to one controller's single side
                cfg.ChannelMode = "Default";
                ClearAll();
                Put("controller", At(0, 0, 0));
                Put("cable-dense-none", At(1, 0, 0));
                for (int i = 2; i <= 12; i++) Put("cable-dense-none", At(i, 0, 0));
                int drives = 0;
                for (int i = 2; i <= 12 && drives < 33; i++)
                {
                    foreach (var (dy, dz) in new[] { (1, 0), (0, 1), (0, -1) })
                    {
                        if (drives >= 33) break;
                        Put("drive-north", At(i, dy, dz));
                        drives++;
                    }
                }
                Connect();
                Nets.MarkDirty();
                net = Nets.GetNetwork(At(0, 0, 0));
                Check($"{drives} drives on one controller side: 32 get a channel", drives == 33 && net.Online.Count == 32, $"{drives} drives, {net.Online.Count} online");
            }
            finally
            {
                cfg.ChannelMode = oldMode;
                Nets.MarkDirty();
            }
        }

        // ---------------------------------------------------------------- reporting

        private void Guard(string what, Action action, bool finishOnError = false)
        {
            try { action(); }
            catch (Exception e)
            {
                Fail(what, "exception: " + e);
                if (finishOnError) Finish();
            }
        }

        private void Check(string name, bool ok, string detail)
        {
            if (ok) Pass(name); else Fail(name, detail);
        }

        private void Pass(string name)
        {
            passed++;
            Add("PASS " + name);
        }

        private void Fail(string name, string detail)
        {
            failed++;
            Add($"FAIL {name}: {detail}");
        }

        private void Info(string text) => Add("INFO " + text);

        private void Add(string line)
        {
            lines.Add(line);
            log.Notification("[selftest] " + line);
        }

        private void Finish()
        {
            if (finished) return;
            finished = true;
            Add($"DONE {passed} passed, {failed} failed (game {GameVersion.OverallVersion})");
            try
            {
                string dir = Path.Combine(GamePaths.DataPath, "ModData", M);
                Directory.CreateDirectory(dir);
                File.WriteAllLines(Path.Combine(dir, "selftest.txt"), lines);
            }
            catch (Exception e)
            {
                log.Error("[selftest] could not write selftest.txt: {0}", e);
            }
        }
    }
}
