# AOLite observation probe

This standalone x86 console hosts the AOLite client from [kaosharp](https://github.com/axlslak/kaosharp/tree/c567bbb50909233fdb6548362c186dc683a6d0f5/AOLite), originally by [never-knows-best](https://gitlab.com/never-knows-best/aosharp). It runs one Rubi-Ka character and only its built-in observer. It does not load City Dwellers, the normal AOSharp plugin profile or a database. Leave the production bots running; use a separate idle account with a character parked somewhere familiar.

## Build

Keep the kaosharp and citydwellers checkouts side by side. Build **AOLite** in kaosharp's AOSharp.sln in Release (not just the launcher). Then from the City Dwellers checkout in a Visual Studio Developer Command Prompt with the .NET Framework 4.8 targeting pack:

```bat
cd tools\AOLiteProbe
msbuild AOLiteProbe.csproj /p:Configuration=Release
cd bin\Release
```

For another checkout layout add `/p:AOLiteDir="D:\path\to\kaosharp\AOLite\bin\Release"` to the msbuild command. Use the folder containing AOLite.exe, not the game folder. The project stages the executable and its sibling DLLs in its own output. It is outside citydwellers.sln.

## Run

```bat
AOLiteProbe.exe "D:\Anarchy Online"
AOLiteProbe.exe "D:\Anarchy Online" CharacterName
```

Use the **classic** AO installation directory containing randy31.dll and cd_image\data. The first command only checks local files. The second logs in once. Match character name capitalization exactly. Enter the account and password at the console, not on the command line or in a file. Escape cancels at the password prompt.

AOLite uses the installed native game engine. It is experimental. The observer makes no movement, trade, bank, chat or casting requests. Auto-reconnect is off. The probe only prints to the console; AOLite itself may write a native crash dump. Share the [probe] lines, not a dump or account information.

## What to compare

- A matching local player ID and three samples at roughly 0, 10 and 20 seconds establish that game updates reached the observer. A plugin load alone doesn't.
- Compare playfield, coordinates, level, health, nano, visible buffs and free slots with the same character in the regular client. Inventory entries are the list returned by AOSharp, not a count of filled backpack slots. Nearby counts can include the local player.
- CPU is process CPU time as a percentage of one logical core over the preceding interval. Private memory and working set are different measures; do not add them. This includes initial engine warm-up.
- Readable values are not proof of accurate inventory, navigation, zoning or long-term stability. No movement or transfers are tested here.

After the third sample the probe requests disconnect. Exit codes: 0 completed the reads and returned from the loop, 1 startup/loop failure, 2 usage/cancellation, 3 hard timeout 90 seconds after credentials, 4 one or more unavailable reads. A native crash can exit differently. A timeout ends only this process; it does not guarantee an immediate server logout.
