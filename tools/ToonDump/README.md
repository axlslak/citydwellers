# ToonDump

One character on Rubi-Ka, one text snapshot, then disconnect. This is a separate
console project, outside the City Dwellers solution. It does not start the host,
read citydwellers.json, use SQL, run chat, or require AOIA or an installed game.

## Build on Windows

From the repository root in a Visual Studio 2022 Developer Command Prompt with
the .NET Framework 4.8 targeting pack:

```bat
msbuild tools\ToonDump\ToonDump.csproj -restore -t:Rebuild -p:Configuration=Release
```

The build uses the repository's Clientless deployment fixes and checksum-verified
GameData bootstrap. The first build needs NuGet and access to the pinned data if
it isn't cached. Copy just **tools\ToonDump\bin\Release\ToonDump.exe**.
The destination needs Windows with .NET Framework 4.8 and writable temporary
space. This is one distributed file, not a native static executable. The launcher
unpacks an isolated worker, its libraries and data under the user's temp directory
and removes that folder on exit. No game data download at login.

## Run

With the account logged out, use a command prompt:

```bat
ToonDump.exe username Kavem > Kavem.txt
```

Type the password at the hidden prompt. Omit the redirection to print on screen.
The three-argument form `ToonDump.exe username password character` also works,
but exposes the password in the shell history and process arguments. In the
two-argument form a redirected standard input supplies the password on one line.

The report starts with the AO skills window layout. Each pair is the raw stored
stat and Clientless's estimate with the equipment, trickle and nano modifiers it
knows. These can differ from the game UI. A dash means unavailable, not zero.
Active buffs (AOID, remaining seconds when known, name) are separate from uploaded
nanos. The report also includes equipment, inventory, any available container
contents, perk fields and raw login stats. It does not open bags, visit the bank
or infer quest completions. Unknown templates retain their numeric IDs.

The worker makes one login attempt with chat and automatic reconnect disabled.
It waits up to 60 seconds after starting Clientless for a snapshot; the launcher
bounds the whole worker run at 90 seconds. Standard output is the report;
diagnostics go to standard error. Exit 0 means success, 1 failure, 2 invalid
arguments and 3 timeout.
