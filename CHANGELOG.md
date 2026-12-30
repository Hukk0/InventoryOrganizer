# Changelog

## 2.2.3

- Middle-click to lock Strong Back slots in xSkills Fork. Switching hotbars moves the locks with the items. Sorting and Quick Stack respect the locks on both bars.
- Hover over a container in the merged list to see its model outlined in the container's color. A thin dark border keeps the outline visible against bright backgrounds.
- The container list follows the item grid as you scroll or hover over slots. You can still scroll the list independently.

## 2.2.2

- Added Merge by default (off by default). Right-click opens a container in the merged window. Hold Shift or Ctrl to open it separately.
- The settings list now scrolls without making the window taller.
- Fixed a crash when opening a merged window with distinct colors enabled and a manually colored container that had no automatic color.
- The Sort tooltip now explains how to lock a slot with the middle mouse button.

## 2.2.1

- The Quick stack and Restock buttons flash green too when they have moved something. The Sort button now flashes only if something changed place.
- The hand refill now looks in the hotbar first, then in the backpack, then in the crafting grid, and takes the smallest stack there, so leftovers run out sooner and free their slots. Broken tools are replaced in the same order.

## 2.2.0

- Crafting grid as inventory slots: items taken from crates, piles and shelves now go into the grid too when the last free slot is filled. Before, only picked up items did.
- Items taken from chests now go into the grid when one free slot is left, so that slot stays free for picking things up.
- Fixed a crash when opening a container that is already open, for example with quick Shift+right clicks.
- Fixed a crash with the "crafting grid as inventory slots" setting when the backpack changed right after an item was picked up.
- Shift+right click on a crate or pile: the item that was in your hand now comes back to it when you release Shift. Before, it stayed where the matching item had been, sometimes in the crafting grid.
- Sorting now knows in advance what each slot accepts: special bags (ore bags, quivers) are filled with their own items first, and nothing is left out of place because a slot refused it. Partial stacks are merged before sorting. Of the same tools, weapons and armor, the least worn come first.
- Sorting, quick stack and the hand refill no longer crash on items without data, such as items of a removed mod.

## 2.1.2

- Fixed a crash with AutoLoot Reforged when looting a dead creature with the "crafting grid as inventory slots" setting on.

## 2.1.1

- A click on the resize corner of the merged window fixes its size: the corner turns gold and the window keeps its height even when it has fewer slots, so the list of containers on the left stays long. Another click returns to the old behavior. Thanks to Tildemancer for the idea.
- Crafting grid as inventory slots: picked up items and items taken from chests now go into the empty slots of the grid only when the hotbar and backpack are full, so the grid stays free for crafting. Stacks already in the grid are still topped up. Shift+click on a hotbar slot tops up stacks in the grid, then puts the item into the backpack, and into the grid only when the backpack is full. Thanks to Tildemancer for the idea.

## 2.1.0

- New setting: the crafting grid as 9 more inventory slots (off by default). Items stay in it when the inventory closes and after leaving the game. Picked up items and items taken from chests go there when there is no stack of them to top up in the inventory. Items that land in the selected hotbar slot stay in hand. Shift+click on a hotbar slot puts the item into the grid first, then into the backpack. Quick stack, Restock and the hand refill use the grid like the other slots.
- New setting: keep the item on the mouse cursor when the windows close instead of dropping it (off by default).

## 2.0.2

- Bag outlines in the player inventory now have lines of the same width everywhere, like the outlines in the merged window.
- With container colors turned off, the container under the mouse in the merged window gets a plain white outline again, as before 2.0. Hovering a bag in its slot outlines its slots in white too.

## 2.0.1

- The "Different colors side by side" setting now applies to the bag outlines in the player inventory too.

## 2.0.0

- The merged window can be resized by dragging its bottom right corner. Its size and position are remembered.
- Container colors: every container in the merged window has its own color, by default the color of its model. The container under the mouse gets an outline in its color, and its slots are tinted (under the items, so they keep their colors).
- A new button in the title bar of the merged window shows the outlines of all containers at once.
- Click the color strip next to a container in the list on the left to pick its color: palette, color wheel, brightness, hex code, or back to the container's own color.
- Bag outlines in the player inventory: each bag's slots in the bag's color, shown for the bag under the mouse or for all bags at once (new button in the title bar).
- Settings window, opened from the window menu (☰) of the player inventory and of the merged window. All inventory tweaks can be switched on and off there, no need to edit the config file anymore.
- New setting: the window opened with F takes in containers that come into reach (off by default).
- New setting: containers without a picked color get different palette colors side by side instead of the color of their model.
- New setting: turn off container colors completely (no outline button, no color strips, no outlines or slot tint).
- New tweak: keep the stack in hand full (off by default). The stack in the selected hotbar slot is topped up with the same item from the hotbar, then the backpack, then open containers, also with windows open.
- Slots of containers can now be locked with a middle click too, in the container's own window and in the merged window. Locked container slots are not sorted, Restock does not take from them, and Quick stack does not put new items into them, unless that container already holds the same item.
- Middle click on a bag in its slot next to the hotbar locks or unlocks all of the bag's slots.
- Middle click on a container in the list of the merged window locks or unlocks all of its slots.
- The merged window opens and resizes much faster with many containers and slots.
- Translations for all languages supported by the game.

## 1.0.4

- Fixed a crash on game version 1.23 when closing the search bar.

## 1.0.3

- Added support for game version 1.23.

## 1.0.2

- Fixed rare cases where the search bar was displayed incorrectly.

## 1.0.1

- Shift+Wheel down over your own slot now also takes the same item from your inventory: over a hotbar slot from the hotbar, then the backpack, then open containers; over a backpack slot from the backpack, then the hotbar, then open containers. Locked slots are skipped.
- Shift+Wheel now works over the hotbar too (before, the hotbar only switched the active slot).
- Creative mode: middle click copies stacks again, as in vanilla; on a locked slot it removes the lock.

## 1.0.0

- Initial release.
