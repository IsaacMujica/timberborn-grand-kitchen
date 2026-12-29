# Beaver Grand Kitchen

Beaver Grand Kitchen is a Timberborn mod that adds one large late-game kitchen per faction, where 15 cooks work on three dishes at once. It is an add-on to Beaver Hearth & Harvest.

[Steam Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3865889790) · [mod.io page](https://mod.io/g/timberborn/m/beaver-grand-kitchen) · [All my Timberborn mods](https://github.com/IsaacMujica/timberborn-mods)

![The Grand Kitchen of the Folktails](pictures/01-grand-kitchen.jpg)

## What it does for players

- Cook three different dishes in one building, with five cooks on each.
- See for each line how long the next meal takes and which ingredient is missing.
- Make three big meals per faction that fill a new need, Hearty Meals.
- Build storage onto its walls, roof and underside with Attached Storage.

## Requirements

- Timberborn 1.1.2.9 or newer
- [Beaver Hearth & Harvest](https://steamcommunity.com/sharedfiles/filedetails/?id=3865889444) 0.4.5 or newer
- [Attached Storage](https://steamcommunity.com/sharedfiles/filedetails/?id=3860053034) 0.4.0 or newer
- [Mod Settings](https://steamcommunity.com/sharedfiles/filedetails/?id=3283831040) 1.1.1 or newer
- [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=3284904751) 2.4.1 or newer

## The buildings

| Building | Faction | Size | Workers | Power | Cost | Science |
|---|---|---|---|---|---|---|
| Grand Kitchen | Folktails | 7 × 5 × 3 | 15 | | 120 logs, 120 planks, 60 gears | 1,500 |
| Ration Works | Iron Teeth | 7 × 5 × 3 | 15 | 450 hp | 120 planks, 60 gears, 45 metal blocks | 1,500 |

Both burn logs. They cook the 15 dishes that their faction has in Beaver Hearth & Harvest, and three big meals:

### Folktails

| Dish | Made from | Portions | Hours |
|---|---|---|---|
| Breakfast basket | 2 × potato, 2 × berries, 1 × maple pastry, 1 × sunflower oil | 2 | 3 |
| Traveller's lunch | 1 × chestnut flour, 2 × sunflower seeds, 2 × carrot, 1 × maple syrup | 2 | 3 |
| Grand feast banquet | 1 × bread, 1 × wheat flour, 2 × berries, 2 × cattail root, 1 × potato | 2 | 3 |

### Iron Teeth

| Dish | Made from | Portions | Hours |
|---|---|---|---|
| Night shift box | 2 × soybean, 1 × eggplant, 1 × canola oil, 1 × coffee | 2 | 3 |
| Engineer's breakfast tin | 2 × cassava, 1 × mangrove fruit, 1 × berries, 1 × coffee | 2 | 3 |
| Foundry feast crate | 1 × corn, 1 × kohlrabi, 1 × cassava, 1 × mushroom, 1 × mushroom stock | 2 | 3 |

A big meal feeds a beaver and fills Hearty Meals, for 1 wellbeing with Folktails and 2 with Iron Teeth. The need fades by 3% a day.

![The Ration Works of the Iron Teeth](pictures/02-ration-works.jpg)

## How it works

### Three lines
The game's workshop has one recipe, one progress and one fuel count. This mod keeps two more sets of them in the building. When a cook of line 2 or 3 decides what to do or works, the mod exchanges that line's values with the workshop's, lets the game's own code run, and exchanges them back. So the game's own rules decide everything about the work, for each line.

The building asks for the ingredients of all three lines, and it has room for the dishes of all three.

![Three lines in the panel, each with its own dish](pictures/03-three-lines.jpg)

### What it changes in the game
Five methods get a Harmony patch: `ProduceWorkplaceBehavior.Decide`, `ProduceExecutor.Launch` and `Tick`, `RecipeGoodDisallower.AllowedAmount` and `Manufactory.SetRecipe`. They are set when the first of these kitchens appears in a session, so a town without one runs none of them. Other workshops pass straight through.

### What it saves
The recipe, progress and fuel of lines 2 and 3 are saved with the building.

## Settings

**Three recipe lines** (Mod Settings, main menu) is on at first. With it off, all 15 cooks work on one recipe, like in a stock building. The change applies when you load a settlement.

## Works with other mods

- **[Better Toolbar](https://steamcommunity.com/sharedfiles/filedetails/?id=3860876701)** 0.6.8 or newer: the kitchens stay in the game's Food group. Without it they join the Beaver Hearth & Harvest group.
- **Package Beaver**: the cooks wear a hat.

## Removing the mod

Save once with the mod installed, then remove it. In that save, a Grill is written in the place of the Grand Kitchen and a Food Factory in the place of the Ration Works, on platforms, so that storage on the roof stays. If you put the mod back before you save again, the kitchens return. The list is in [removal/standins.txt](removal/standins.txt). Keep a copy of your save.

## Build it yourself

You need the .NET SDK, your own copy of Timberborn, and Harmony and Mod Settings from the Workshop. Their files are not included here. The two DLLs target .NET Standard 2.1. Point them at the Steam library that holds the game:

```
dotnet build code/GrandKitchenLines.csproj -c Release -o out/lines -p:SteamLibrary="C:/Program Files (x86)/Steam"
dotnet build removal/SafeRemoval.csproj -c Release -o out/removal -p:SteamLibrary="C:/Program Files (x86)/Steam" -p:AssemblyName=GrandKitchen.SafeRemoval -p:StandInMap=standins.txt
```

Copy the `GrandKitchen` folder to `Documents/Timberborn/Mods` and put `GrandKitchenLines.dll` and `GrandKitchen.SafeRemoval.dll` into it.

`dotnet run --project code/tests -- <Managed folder of the game> <GrandKitchen folder> <HearthAndHarvest folder>` checks the lines and the files without starting the game.

## Report a problem

Post in the Discussions tab of the [Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3865889790) and attach your full log:

1. Close the game right after the problem happens, because the log is replaced each time the game starts.
2. Press Win+R, paste `%USERPROFILE%\AppData\LocalLow\Mechanistry\Timberborn` and press Enter.
3. Take `Player.log`, or `Player-prev.log` if you already restarted the game.
4. If the game showed an error window, also take the newest zip from `Documents\Timberborn\Error reports`.
5. Upload the files to a file host and paste the link in your post, with what you were doing and your mod list.

## About

- Version described: 0.3.4. The version history is in the Workshop page's Change Notes.
- Made with the help of AI: AI tools were used to write, test and document this mod.
- Licence: [MIT](LICENSE). You may reuse and change this code if you keep the copyright notice. It covers this repository only, not the game or other mods.
- This is a fan-made mod. It is not made or endorsed by Mechanistry.
