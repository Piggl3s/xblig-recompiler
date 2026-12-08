XbligPort - play Xbox 360 Indie Games on Windows
=================================================

XbligPort turns an Xbox Live Indie Game (XBLIG) package into a normal Windows
game folder with an .exe you can double-click. It does not emulate the Xbox:
the game's own code is converted to run on FNA, a PC version of Microsoft XNA.

You need your own game packages (for example copied from your Xbox 360's hard
drive). XbligPort does not include or download any games.


WHAT YOU NEED
-------------
- Windows 10 or 11, 64-bit.
- An internet connection the first time you convert a game: XbligPort
  downloads FFmpeg once (about 100 MB) to convert Xbox sound and video.

Nothing else needs installing. Converted games use the .NET Framework that
comes with Windows.


CONVERTING A GAME
-----------------
Either:
  - drag a game package (or a folder containing packages) onto XbligPort.exe,
or:
  - put packages in the "Games" folder and double-click XbligPort.exe.

A window shows progress. When it finishes, the game is in the "Converted"
folder, in a folder named after the game. Double-click the game's .exe there.

Converting the same game again replaces its folder but keeps its xblig.ini.

A game package is the file the Xbox stores for each game. It usually has a
long name made of letters and numbers and no file extension. XbligPort checks
every file you give it and skips anything that is not a game package.


CONTROLS
--------
An Xbox controller (or other XInput controller) works as on the Xbox.

The keyboard also works. The default keys are:

  Left stick     W A S D  (and the arrow keys)
  Right stick    I J K L
  A              Space or Z
  B              X or Backspace
  X / Y          C / V
  Start          Enter
  Back           Escape
  LB / RB        Q / E
  LT / RT        1 / 3
  Stick clicks   F (left), H (right)
  D-pad          arrow keys

Each converted game has an xblig.ini file next to its .exe. Open it with
Notepad to change the keys.

Menus in some games react only when a key is held for a moment, so press
keys deliberately rather than tapping them very quickly.


TRIAL AND FULL VERSION
----------------------
Games start in trial mode, like on the Xbox. If you own the full version (you
bought it on Xbox Live), open the game's xblig.ini and set:

  FullVersion=true


IF A GAME HAS PROBLEMS
----------------------
- conversion_report.txt in the game's folder lists anything that could not be
  converted.
- Converted\convert.log has the full conversion log.
- crash.log appears in the game's folder if the game crashes.
- Leaderboards, achievements and the marketplace are not available.
- Saved games are kept in Documents\SavedGames on your PC.

Some games use custom Xbox graphics shaders. XbligPort translates these
automatically. If a game still draws something wrong, the translated
shaders are in its _translated_shaders folder, and hand-made fixes can be put
in XbligPort's "shaders" folder (see the examples there).


WINDOW AND FULLSCREEN
---------------------
Press F11 or Alt+Enter while playing to switch between a window and
fullscreen. In xblig.ini, [Display] Mode=Windowed or Mode=Fullscreen makes a
game always open that way, and WindowSize (e.g. 1600x900 or 2x) sets the
window's size.


MULTIPLAYER
-----------
Games with System Link or Xbox Live multiplayer can play over your local
network with no setup: one player hosts, the others join.

To play over the internet, either:
  - forward UDP port 31337 on the host's router and put the host's IP address
    in the other players' xblig.ini ([Network] JoinAddress=...), or
  - use Steam: set [Network] Mode=Steam in xblig.ini on every PC and have
    Steam running. Steam needs steam_api64.dll, which is not included - see
    "STEAM" below.

Other players' Xbox Avatars are shown as simple blocky figures.


STEAM
-----
Steam mode uses Valve's Steamworks library, which XbligPort cannot include.
Download the free Steamworks SDK (https://partner.steamgames.com, any Steam
account), then copy:
  sdk\redistributable_bin\win64\steam_api64.dll -> runtime\x64\steam_api64.dll
  sdk\redistributable_bin\steam_api.dll         -> runtime\x86\steam_api64.dll
                                                 (yes, renamed)
Convert the game again (or copy the file into the game's folder).

Games run as Steam's test app "Spacewar" (app 480). If your controller stops
working in Steam mode: in Steam, run steam://run/480 once to install
Spacewar, then in your Library right-click Spacewar > Properties >
Controller and choose "Disable Steam Input".


SETTINGS IN xblig.ini
---------------------
[Game]      FullVersion   true or false (trial)
[Keyboard]  Enabled       false to use only controllers
            A=Space,Z ... keys for each controller button
[Display]   Mode          Game, Windowed or Fullscreen
            WindowSize    e.g. 1600x900, or 1.5x / 2x
            FullscreenKey false to turn off F11 / Alt+Enter
[Network]   PlayerName    your name in multiplayer games
            Port          UDP port for hosting (default 31337)
            JoinAddress   a friend's IP address to join over the internet
            Mode          empty for local network, Steam for Steam
[Debug]     ExitTimeoutSeconds   how long a game may take to close (default 4)
            LogExceptions        true to write exceptions.log for bug reports


CREDITS AND LICENSES
--------------------
XbligPort uses FNA, FNA3D, FAudio, SDL, Theorafile, FNA.NetStub and
Mono.Cecil, and downloads FFmpeg (LGPL build). Steam mode uses the
Steamworks SDK library, which you supply yourself. Their licenses are in the
"licenses" folder. Xbox, Xbox 360, Xbox Live and XNA are trademarks of
Microsoft. Steam is a trademark of Valve. XbligPort is not affiliated with
Microsoft, Valve or the games' developers.
