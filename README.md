# Applied Storage

A digital item storage network for Vintage Story, inspired by the Minecraft mod Applied Energistics 2.

Build an **ME controller**, connect **ME drives** full of **storage cells** and **ME terminals** to it with **ME cables**, and every item in the network is in one searchable screen.

## Blocks and items

| | |
|---|---|
| **ME controller** | The heart of a network. Gives the network up to 32 channels on each side. |
| **ME cable / dense cable** | Connects network blocks. A cable carries 8 channels, a dense cable 32. |
| **ME smart cable / dense smart cable** | Like the plain cables, but their strands light up with the channels in use: one per channel on a smart cable, one per 4 channels on a dense smart cable. |
| **ME drive** | Holds up to 10 storage cells. |
| **ME terminal** | Shows, finds and hands out everything stored on the network. |
| **ME crafting terminal** | A terminal with a 3x3 crafting grid that refills itself from the network. |
| **Storage cells (1k, 4k, 16k, 64k)** | Hold the items. Up to 63 kinds of items per cell. |

## Using a terminal

- **Click** an item: take a stack. **Right-click**: take half a stack. **Shift-click**: put a stack in your inventory.
- **Click the grid with an item** on your cursor to store it (right-click stores just one), or **shift-click** items from your inventory.
- Type in the search box to filter; start with `@` to search by mod (`@game`). The sort button switches between amount and name.
- Chutes and hoppers that lead into a terminal store what they carry.
- Crafting terminal: fill the grid as usual. Taking the result tops the grid up again from the network, so you can keep crafting. Shift-click the result to craft as many as fit, and **Clear grid** to put the grid back into the network.

## Storage cells

Like in AE2, a cell has a number of bytes (1024 per k). Every 8 items use one byte and every kind of item uses some bytes too (8 per k). So a 1k cell holds 8128 of one item, but less when it holds many kinds, and never more than 63 kinds. A cell keeps its items when you take it out of a drive. A cell with items in it can't be stored inside the network.

Spoiling food keeps spoiling in a cell; when the same food goes in twice, the spoilage is averaged. The temperature of hot metal is averaged in the same way.

## Land claims

A network can reach across the edge of a land claim, but the claim still counts: a terminal only shows, takes from and fills drives that you have the right to use. Chutes and hoppers follow the rights of the players who have the terminal open, or of the last one who did.

## Channels

Drives and terminals each need a channel to work:

- an ME cable carries 8 channels, a dense cable 32, and drives and terminals pass on up to 8;
- each side of a controller sends out up to 32;
- a network without a controller can run at most 8 devices;
- devices nearest the controller get their channels first.

Look at a controller, drive or terminal to see whether it has a channel and how many are in use. Smart cables show it at a glance: their lit strands count the channels running through them, and looking at one shows the exact number.

## Server settings

`ModConfig/appliedstorage.json`:

- `ChannelMode`: `Default`, `X2`, `X3`, `X4` (multiply every channel limit) or `Infinite` (no channel limits).
- `MaxNetworkSize`: the most blocks one network may have (default 4096).

The network needs no power for now; gears and mechanical power are planned for a later version.

## Installing

Drop the zip, still zipped, into the `Mods` folder on the server and on every client.

Made for Vintage Story 1.22.
