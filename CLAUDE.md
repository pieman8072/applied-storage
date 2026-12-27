# Applied Storage: notes for future sessions

Mod workflow, CI, releases: see the project doc `claude/mod-workflow.md`. Tools and build.yml copied from bee-genetics
(push with `[release]` in the commit message to publish a release).

Inspired by Applied Energistics 2 (ideas only). v1.0.0 scope chosen by the user: core network + crafting terminal,
**no power yet** (gears / mechanical power later), channels like AE2 with a config option. Not yet: import/export
buses, storage bus, interface, autocrafting, wireless terminal, fluids.

## Layout
- `tools/gen_assets.py` makes **all** assets (textures, shapes, block/item types, recipes, lang, modicon). Re-run it;
  don't hand-edit generated files.
- `src/Storage/StorageCells.cs`: `ItemStorageCell` (`storagecell-{1k..64k}`), `CellContents` (cell data in the cell's
  attribute tree "cell": `n`, `s{i}` ItemstackAttribute proto (stack size 1), `c{i}` long count), `StackKey` (kind
  equality = `GlobalConstants.IgnoredStackAttributes` + "transitionstate"; `StackKey.Merge` averages spoilage and
  temperature and must run wherever counts are added up by hand). Items of a missing mod stay in the cell (`unknown`)
  and count for bytes and kinds.
  AE2 maths: k*1024 bytes, k*8 bytes per kind, 8 items per byte, max 63 kinds.
- `src/Network/NetworkBlocks.cs`: `BlockCable` (`cable-{normal|dense}-{conn}`, conn = connected faces in order
  n e s w u d or "none"; 64 variants each, shape picks arms via `selectiveElements`; the variant follows neighbours via
  `ExchangeBlock` in `OnNeighbourBlockChange`, like fences), `BlockNetworkDevice` (controller/drive/terminals; role
  from block attribute `appliedstorage.role`; drive/terminals use vanilla `HorizontalOrientable`).
- `src/Network/StorageNetwork.cs`: BFS over `INetworkBlock`s, channel assignment (multi-source BFS from controllers,
  ties prefer cables over devices, devices nearest first; capacities 8m cable/device, 32m dense, 32m per controller
  side, ad-hoc 8m), storage ops across online drives' cells.
- `src/Network/NetworkManager.cs`: server cache. Any network block placed/removed/cable variant change or BE
  load/unload marks it dirty; nodes (`INetworkNode` BEs) get `OnNetworkUpdated` on the next 500 ms tick.
- Smart cables (1.1.0): `smartcable-{normal|dense}-{conn}`, same `BlockCable` class + attribute `smart`, BE
  `BlockEntitySmartCable` (an `INetworkNode`; channels through it come from `StorageNetwork.ChannelsThrough`, filled by
  the channel routing; ad-hoc networks: every block carries all online devices). Lit strands = ceil(ch * 8 / full),
  full = 8m or 32m (dense). Drawn in `OnTesselation` as an extra mesh from `shapes/block/smartcable-lights-{kind}.json`
  (elements `L{FACE}{i}`, 8 per arm, textures `s0..s7` = `block/strand-{i}`, listed in the blocktype's `textures` so
  `GetTextureSource(block)` finds them), glow 255, cached per (block id, lit). `ExchangeBlock` keeps the BE and calls
  `OnExchanged`.
- `src/BlockEntities/`: `NodeState` (synced status shown in block info), controller, drive (10 `ItemSlotCell`s),
  `BlockEntityTerminal` / `BlockEntityCraftingTerminal`.
- Terminal sync: viewers tracked via `inventory.OnInventoryOpened/Closed` (server). Every 500 ms a `TerminalSnapshot`
  is built; sent as BE packet 7100 when its fingerprint changed (or every 10 s). Client → server BE packets: 7001
  extract (proto bytes + mode 0 stack/1 half/2 to inventory), 7002 store mouse item (0 all / 1 one), 7003 clear grid.
  Server checks the player has the terminal open and is within 10 blocks. Packet 7101 (`SlotSync`) sends all slots of a
  drive/terminal to a player who opens it (the game sends nothing on opening); 7200 = a drive's byte numbers for the
  look-at text, at most every 500 ms (the cells themselves are too big to broadcast).
- Land claims: every storage call takes `mayUse` (`BlockEntityTerminal.DrivesFor(player)`, `Claims.TestAccess` with Use
  per drive; null = all). The list is built per player if claims differ. The store slot doesn't know who filled it:
  `DrivesForStoreSlot` = any player with the terminal open, else the last user.
- Terminal inventory: plain [0] store slot; crafting [0..8] grid, [9] output (`ItemSlotTerminalOutput`, server-only
  crafting, no-op on client), [10] store slot. `GetBestSuitedSlot` sends shift-clicks to the store slot, which empties
  into the network in `SlotModified`; what doesn't fit is tried again every 500 ms (`Tick`). A chute
  (`GetAutoPushIntoSlot`) still uses the stack after the move, so then the slot empties on the chute's own `MarkDirty`.
- The result slot must refuse both `TryFlipWith` and `FlipWith` (number keys: either slot can be the target), and
  `CraftInto` puts the result in the target slot **before** using up the ingredients: a recipe with `returnedStack`
  gives that to the first free slot.
- Crafting: recipe lookup copies vanilla `InventoryCraftingGrid.FindMatchingRecipe` (FastSearchRecipesByIngredient,
  shaped before shapeless, `GenerateOutputStack`). Consuming copies `ConsumeIngredients`: verify `Matches` again, then
  `Collectible.ConsumeCraftingIngredients` (true = handled) else `recipe.ConsumeInput`, then top every slot up from the
  network to what it held before.
  `batching` stops nine recipe lookups per craft.
- GUI: `GuiDialogTerminal` + custom `GuiElementNetworkGrid` (draws items with `RenderItemstackToGui`, counts as cached
  text textures, tooltips via `TriggerOnMouseEnterSlot` on a `DummySlot`).

## Testing
- `src/SelfTest.cs`: registries, recipes, lang, cell maths (capacity, 63 kinds, bytes), kind equality, network in the
  world (cable variants, members, storage over two cells, snapshot packet round trip, store slot, shift-click routing,
  grid refill/clear, cell removal), channels (normal vs dense, X2, Infinite, ad-hoc, 32 per controller side),
  smart cable counts/strands per piece (incl. BE kept across variant changes, ad-hoc, dense, Infinite).
  Crafting runs in CI with `TestRecipe` (a `GridRecipe` that matches without a player) through
  `BlockEntityCraftingTerminal.TestRecipes`; every check counts ingredients, results and returned items.
- Not testable in CI: dialogs, clicks, mouse cursor sync, recipe matching (`GridRecipe.Matches` needs a real player),
  models, textures and the smart cable light mesh.
- Local compile in a session: `apt-get install dotnet-sdk-10.0`, then stage the game DLLs from the user's
  `C:\Users\piema\AppData\Roaming\Vintagestory` (VintagestoryAPI/Lib, Mods/*, Lib/cairo-sharp, protobuf, Harmony,
  Newtonsoft) and build with `VINTAGE_STORY` pointing there.
