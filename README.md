# xblig-recompiler (XbligPort)

**XbligPort** turns Xbox 360 Indie Games (XBLIG, made with XNA 3.1 / 4.0) into native Windows games.

It doesn't emulate anything. XBLIGs are .NET programs, so XbligPort unpacks the game's package, rewrites its code to run on [FNA](https://fna-xna.github.io) (an open-source version of XNA for PC) and converts the Xbox-only content: textures, sound banks, video and shaders. You get a normal game folder with an `.exe` you can double-click.

> You need your own game packages, for example copied from your Xbox 360's hard drive. This project doesn't include or download any games.

## Screenshots

<table>
  <tr>
    <td align="center" width="50%"><img src="docs/screenshots/castleminer.png" alt="CastleMiner title menu"><br><b>CastleMiner</b></td>
    <td align="center" width="50%"><img src="docs/screenshots/zombies.png" alt="I MAED A GAM3 W1TH ZOMB1ES 1N IT!!!1 four-player join screen"><br><b>I MAED A GAM3 W1TH ZOMB1ES 1N IT!!!1</b></td>
  </tr>
  <tr>
    <td align="center" colspan="2"><img src="docs/screenshots/retro-racer-combat.png" alt="Retro Racer Combat title menu" width="60%"><br><b>Retro Racer Combat</b> by <a href="https://github.com/FlumpStudios">FlumpStudios</a></td>
  </tr>
</table>

## Features

- **Whole-package conversion:** reads STFS/LIVE packages directly, including XNA 3.1 and 4.0 games, embedded content, XACT audio, WMV video (through FFmpeg), and Xbox 360 shader microcode (translated to HLSL automatically).
- **Controllers and keyboard:** works with any XInput controller, and the keyboard is mapped to the controller (keys can be changed per game).
- **Multiplayer:** System Link / Xbox LIVE sessions run over your local network, the internet (UDP port 31337), or **Steam** lobbies and invites.
- **Avatars:** other players' Xbox Avatars appear as simple coloured stand-in figures.
- **Display:** choose window or fullscreen and the window size per game, and press F11 or Alt+Enter to switch while playing.
- **Trial / full version:** games start in trial mode, like on the Xbox. Set `FullVersion=true` for games you own.
- **Fault reports:** `crash.log`, `exit.log`, `network.log` and `conversion_report.txt` help track down problems.

## Using it

1. Download `XbligPort.zip` from [Releases](../../releases) and unzip it.
2. Drag a game package (or a folder of them) onto `XbligPort.exe`, or put packages in the `Games` folder and run `XbligPort.exe`.
3. Play the game from `Converted\<Game name>\`.

Each converted game has an `xblig.ini` next to its `.exe` with all of its settings: keys, trial/full version, display, and network. See [packaging/README.txt](packaging/README.txt) for the full user guide.

### Playing online through Steam

Steam mode needs Valve's `steam_api64.dll`, which can't be included here. Get the free [Steamworks SDK](https://partner.steamgames.com), then copy:

| From the SDK | To XbligPort |
|---|---|
| `sdk\redistributable_bin\win64\steam_api64.dll` | `runtime\x64\steam_api64.dll` |
| `sdk\redistributable_bin\steam_api.dll` | `runtime\x86\steam_api64.dll` (renamed) |

Then set `[Network] Mode=Steam` in the game's `xblig.ini`. Games appear in Steam as the test app *Spacewar* (480). If your controller stops working, install Spacewar (`steam://run/480`), then go to Library → Spacewar → Properties → Controller → **Disable Steam Input**.

## Building from source

Requirements: Windows 10/11, [.NET 8 SDK](https://dotnet.microsoft.com/download), [Git](https://git-scm.com) and the [GitHub CLI](https://cli.github.com) (logged in with `gh auth login`, which is used to fetch FNA's native libraries).

```bat
setup.bat          :: downloads FNA, FNA.NetStub, fnalibs and FFmpeg, applies src\FNAPatches, builds into .\tool
convert.bat <pkg>  :: convert with the development build
rebuild.bat        :: rebuild after changing the source
make_release.bat   :: build release\XbligPort.zip (self-contained exe + runtime)
```

To include Steam support in your build, set `STEAMWORKS_SDK` to the SDK's `sdk` folder before running `setup.bat`. `make_release.bat` always leaves the Steam DLL out of the zip.

### Layout

| Folder | What it is |
|---|---|
| `src/XbligPort` | The converter: package reader (STFS, LZX), XNB/XACT/Xenos shader conversion, and IL retargeting with Mono.Cecil |
| `src/XbligCompat` | Runtime helpers injected into converted games: XNA 3.1 shims, input mapping, paths, display, crash logging |
| `src/NetStub` | Build of FNA.NetStub with XbligPort's replacements in `Patched/`: networking (UDP + Steam), Guide, avatars |
| `src/FNAPatches` | Small fixes to FNA and FNA.NetStub, copied over `deps/` by `apply_patches.bat` |
| `shaders` | Hand-written shader fixes for specific games (used instead of the automatic translation) |
| `packaging` | The end-user README and third-party notices shipped in the zip |

## Compatibility

Many games convert and play fully, including CastleMiner (with LAN and Steam multiplayer), Bit Crunch, Switch!, Switchboard and 2012 Athletics Tournament. Some games still show graphical glitches. If a game fails, please open an issue with the game's name, its `conversion_report.txt` and any `crash.log`. Never attach the game itself.

## Licence

XbligPort's own code is under the [MIT licence](LICENSE). Modified FNA / FNA.NetStub files keep their Microsoft Public License. Third-party components and their licences are listed in [packaging/THIRD-PARTY.txt](packaging/THIRD-PARTY.txt).

Xbox, Xbox 360, Xbox LIVE and XNA are trademarks of Microsoft. Steam is a trademark of Valve. This project isn't affiliated with Microsoft, Valve or any game developer.
