# Inventory Organizer

Client-side mod for [Vintage Story](https://www.vintagestory.at/): every container in reach in one window, sorting, search, quick stack and restock, locked slots and inventory tweaks.

Mod page and downloads: https://mods.vintagestory.at/inventoryorganizer

## Building

Requires the .NET 10 SDK and the game's DLLs. Either:

- set the `VINTAGE_STORY` environment variable to your game folder (the one with `VintagestoryAPI.dll`), or
- put all needed DLLs into a flat folder `..\Lib` next to this folder (or pass `-p:LibDir=<folder>`).

```
dotnet build -c Release
```

The build puts the mod folder and `InventoryOrganizer_<version>.zip` next to the source folder and copies the zip into `%APPDATA%\VintagestoryData\Mods` (removing older versions of this mod there).

## Contributing

Pull requests are welcome. Please keep changes focused, and say which game versions you tested on.

## Credits

- Based on [Chest Organizer](https://github.com/kathanon/VintageStory-ChestOrganizer) by kathanon (BSD 2-Clause).
- Inventory tweaks inspired by Xandus Inventory Tweaks by Xandu.

## License

You may use, modify and share this mod and modified versions of it (with friends, on your server, in your own repository), as long as the license is kept and modified versions say they are modified. Uploading it or a modified version to the Vintage Story Mod DB needs my permission first. Parts taken from Chest Organizer stay under BSD 2-Clause. Full text: [LICENSE](LICENSE).
