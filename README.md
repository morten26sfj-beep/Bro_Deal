# Bro_Deal

<img src="Bro_Deal/mod_image.png" alt="Ironclad and Regent sealing a deal with a handshake" width="220">

Trade one relic for another with a teammate in **Slay the Spire 2**. Open **TRADE** between Deck and Pause outside combat. Both players choose a relic and confirm the exchange.

**v0.1.0-alpha** · [Download the tester ZIP](https://github.com/morten26sfj-beep/Bro_Deal/raw/refs/heads/testers/Bro_Deal-v0.1.0-alpha.zip) · [Multiplayer test checklist](MULTIPLAYER_TEST.md)

The mod loads in-game. Multiplayer exchanges still need testing with real players. Use a fresh run you can discard. If inventories disagree, stop trading and save the logs from every machine before restarting.

## Install

Every player, including the host, needs the same game version, enabled mods and Bro_Deal build. The manifest lists Slay the Spire 2 **0.107.0** and BaseLib **3.4.9** as minimum versions.

1. Install [BaseLib from Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3737335127) or [BaseLib from GitHub](https://github.com/Alchyr/BaseLib-StS2/releases). Use one installation.
2. Download **Bro_Deal-v0.1.0-alpha.zip** from the link above. The green Code button on GitHub downloads the source project.
3. Close the game. In Steam, right-click Slay the Spire 2 and select **Manage → Browse local files**.
4. On Windows or Linux, extract the ZIP into the game's `mods` folder. Create that folder if needed. Check the folder structure below.
5. Launch the game, enable BaseLib and Bro_Deal in the Mods menu, and restart before joining the same lobby.

```text
mods/
└── Bro_Deal/
    ├── Bro_Deal.dll
    ├── Bro_Deal.json
    └── Bro_Deal.pck
```

To uninstall, close the game and remove only the `mods/Bro_Deal` folder.

## Make a trade

1. In a multiplayer run outside combat, open **TRADE** and invite a teammate. A red **!** on their button signals an incoming invitation.
2. Once they accept, choose a relic and press **OFFER RELIC**. Your teammate does the same.
3. Check both offers and press **CONFIRM TRADE**. Changing an offer clears both confirmations.
4. Wait for the host to check everyone's inventory. After the exchange, compare the result on both machines.

Starter relics and other relics the game marks untradable are excluded. You cannot receive a duplicate. Character-specific relics require matching characters.

**Escape** closes the window and keeps the trade open. **Cancel** asks the host to end the trade. A pending trade expires when you change rooms.

## Report a problem

Follow the [test checklist](MULTIPLAYER_TEST.md). Include the game and mod versions, who hosted, both offers, the room, the order of clicks and what each player saw. Search each log for `[Bro_Deal]` and the same trade ID. Remove personal details before sharing excerpts with the maintainer.

## Build from source

Testers can skip this section. Development uses the .NET SDK targeting `net9.0`, Godot 4.5.1 .NET and a local game installation. The project references the game's assemblies and restores BaseLib through NuGet.

Set `GodotPath` to your Godot executable in a local `Directory.Build.props`. If Steam uses a custom library, set `Sts2Path` to the game directory there as well. The following example uses a Linux path.

```xml
<Project>
  <PropertyGroup>
    <GodotPath>/path/to/Godot</GodotPath>
  </PropertyGroup>
</Project>
```

Run these commands from the repository root with the game closed.

```sh
dotnet build Bro_Deal.csproj
dotnet publish Bro_Deal.csproj
```

The build copies the assembly and manifest to the game's mods directory. Publishing also runs Godot's BasicExport preset. Check the export output and the installed PCK timestamp because export errors can appear as warnings.

Unofficial fan mod by Tindeland.
