# Changelog

All notable changes to Applied Storage. Format: [Keep a Changelog](https://keepachangelog.com/).

## [1.1.1] - 2026-12-26

### Fixed
- **Fresh food no longer ages in one go when it is stored with an old batch.** The two batches' ages are now averaged properly, also when food comes from several cells or lands on a stack on the cursor.
- **The crafting grid refills fully for recipes that use several items from one slot.** It only put one back before, so the next craft didn't work.
- **A long cable that crosses a chunk with nothing but cables connects again after loading a world.** Before, the terminal could say there is no network until a cable was touched.
- Items from a mod that is missing stay in their cell instead of vanishing when the cell is next used. They come back when the mod does.
- Items left in the store slot while the network was down go in as soon as it is back.
- A typing mistake in `ModConfig/appliedstorage.json` no longer makes the mod overwrite the whole file with the defaults.
- Terminals on big networks do much less work while they are open.

## [1.1.0] - 2026-12-10

### Added
- **ME smart cable and ME dense smart cable.** They work like the plain cables, but their coloured strands light up to show how many channels run through each piece: one strand per channel on a smart cable (up to 8), one strand per 4 channels on a dense smart cable (up to 32). Look at a smart cable to read the exact number, e.g. "Channels: 5 / 8".
- Recipes: an ME cable + clear quartz makes a smart cable; a dense cable + clear quartz, or 4 smart cables + a gold ingot, make a dense smart cable.

## [1.0.0] - 2026-12-10

### Added
- **A digital storage network, inspired by Applied Energistics 2.** Connect an ME controller, drives and terminals with ME cables and every item in the network's storage cells shows up in every terminal.
- **Storage cells: 1k, 4k, 16k and 64k.** Each cell holds up to 63 kinds of items. Every 8 items use a byte and every kind of item uses a few bytes too, like in AE2. Cells keep their contents when taken out of a drive, and show what they hold when you hover over them.
- **ME drive.** Holds up to 10 storage cells.
- **ME terminal.** Search (type `@modname` to search by mod), sort by amount or name, click to take a stack, right-click for half, shift-click to put a stack in your inventory. Click with an item on the cursor to store it (right-click stores one), or shift-click items from your inventory into the network.
- **ME crafting terminal.** A terminal with a 3x3 crafting grid. After each craft the grid refills itself from the network; shift-click the result to craft as many as fit. "Clear grid" puts the grid back into the network.
- **Channels, like AE2.** Drives and terminals each need a channel: an ME cable carries 8, a dense cable 32, each side of a controller sends out 32, and a network without a controller can run at most 8 devices. Look at a controller to see how many channels are in use. Servers can change this in `ModConfig/appliedstorage.json`: `ChannelMode` = `Default`, `X2`, `X3`, `X4` or `Infinite`.
- **No power needed (yet).** The network runs as soon as it is built.
- Recipes for everything, from clear quartz, copper, gold, silver, iron and steel. All blocks and items are in the creative menu's Applied Storage tab, and the handbook has a guide.
