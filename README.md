<h1 align="center">BHL Mod Manager</h1>

<p align="center">All your mods inside <a href="https://store.steampowered.com/app/1122490">Battleheart Legacy</a>: settings, updates and new ones.</p>

<p align="center">
  <img src="screenshots/manager.png" alt="A mod with its details, settings and other buttons" width="600">
</p>

<h2>👀・What it does</h2>

Click the puzzle piece on the map or in the list of characters, or press <kbd>F1</kbd>.

- **See** what each mod does, who made it and what it is able to do on your computer
- **Browse** all mods from the [mod list](https://github.com/Master3307/BHL-Mod-List), with pictures, and install them with one click
- **Change settings** while you play
- **Install and update** mods from their GitHub pages, along with the mods they need
- **Turn off or remove** mods, without anything staying behind
- **Notice clashes:** mods that get in each other's way are marked in red, with the reason

| What it needs and goes well with | Settings |
| :---: | :---: |
| <img src="screenshots/needs.png" alt="The list of mods that Creative World needs and goes well with" width="400"> | <img src="screenshots/settings.png" alt="The settings of the cheat menu" width="400"> |

<p align="center"><img src="screenshots/browser.png" alt="The list of all mods, with a picture and the details of one" width="600"></p>

### Is it safe?

The manager only downloads from GitHub, and only installs files that match GitHub's fingerprint. Before that, it looks at what a mod could do. Mods that can start programs, use Windows directly, change the registry or load hidden code are refused.

This finds the usual tricks and not everything. Only add mods from people you trust.

<h2>⚙️・Settings</h2>

Change them in the manager itself, or in the file of this mod in `BepInEx/config`.

| Setting | At first | |
| :--- | :---: | :--- |
| Key | F1 | Opens and closes the mod manager. |
| Show the button | On | The puzzle piece on the map and beside your characters. |
| Look for updates | On | Asks GitHub for new versions when you open the manager for the first time after a start. Nothing is installed by itself. |

<h2>📦・Install</h2>

**The easy way:** `Battleheart-Legacy-Mods.zip` from [this page's releases](https://github.com/Master3307/BHL-Mod-Manager/releases) has an installer for Windows, Linux and Steam Deck, with this mod and all others from the family.

**By hand:** with [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (32-bit, `win_x86`) in the game folder, put `BHLModManager.dll` into `BepInEx/plugins`.

To remove the mod, use the mod manager or delete the file. Your saves keep working.

<h2>🧩・More</h2>

- **[All mods](https://github.com/Master3307/BHL-Mod-List)**: every mod for the game, with pictures of what they do
- **[Library](https://github.com/Master3307/BHL-Library)**: the shared engine behind the mods
- **[Modding guide](https://github.com/Master3307/BHL-Modding-Guide)**: make your own mod, with templates

<h2>🔨・Build</h2>

With the [.NET SDK](https://dotnet.microsoft.com/download) installed:

```sh
dotnet build -c Release
```

You find the mod in `bin/Release/net35`.

<h2>❕・Credits</h2>

Battleheart Legacy is made by Mika Mobile. This is a fan mod, not made or supported by them, and it contains no game files. The mod is vibecoded with [Claude AI](https://claude.com/claude-code) and released under the [MIT License](LICENSE).
