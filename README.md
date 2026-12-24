# Schedule I Multiplayer Fix

**Beta 0.4.0 · Windows x64 · Steam 0.4.8f10 (IL2CPP)** · [Český návod](README.cs.md)

## [Download the Windows installer (.exe, 54.3 MiB)](https://github.com/koopio/ScheduleI-MultiplayerFix/releases/download/v0.4.0-beta/ScheduleI-MultiplayerFix-Setup.exe)

Run **ScheduleI-MultiplayerFix-Setup.exe** with the game closed. Setup includes the required loader and runtime. You can also find the installer under **Assets** on the [release page](https://github.com/koopio/ScheduleI-MultiplayerFix/releases/tag/v0.4.0-beta), along with its SHA-256 checksum.

This unofficial mod helps players join large Schedule I worlds. When Steam's outgoing queue is full, the original game drops world data for good. The mod keeps that data in order and sends it as soon as Steam has room. It also makes sure that drying rack and mixing station data waits for the products it refers to. Each PC running the mod records its own loading progress.

**Test status** · In a test on one PC, inside the game and through its own Steam transport, 8 of 64 large messages arrived without the mod. With the mod, all 64 arrived undamaged and in order. A complete join on a large save with two Steam accounts still needs testing, so it is not yet known how many failed joins this fixes. See the [investigation, sources and results](docs/Multiplayer-investigation.md).

The installer and mod check the game metadata for build 27464112 of 24 December 2026. Other builds, including Mono, are unsupported. The installer will not patch them. Export a backup and test on a copy of your world.

## Install and play

**Who needs the mod?** Start with the host for station ordering and outgoing data. Install the same version on both PCs for client loading screen recovery, extra time during replication and a log from each side. Disable other network fixes during testing.

**Downloaded a ZIP?** GitHub's **Code → Download ZIP** contains the source code. Use the installer link above to play, or [build from source](#build-from-source) for development.

1. Close the game and run `ScheduleI-MultiplayerFix-Setup.exe`. The Windows installer includes [MelonLoader 0.7.5](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.5) and a private copy of [Microsoft .NET Runtime 6.0.36](https://dotnet.microsoft.com/en-us/download/dotnet/6.0) under the loader directory. Setup checks the embedded archive hashes. This package is unsigned.
2. Check the detected folder. **Find in Steam** searches registered Steam libraries. You can also use **Choose folder**, **Choose .exe**, or drop the folder or `Schedule I.exe` onto the window.
3. Click **Install mod**. **Verify and update** also repairs missing or damaged files of an existing installation. Setup stops without changing anything if it detects an incompatible loader or an unknown DLL with the same name. If a later step fails, it undoes its changes.
4. Launch Schedule I normally through Steam. The first launch needs internet access while MelonLoader prepares its Unity bindings. Allow several minutes. No extra launcher is needed.
5. Look for **Multiplayer Fix** under **Quit** in the bottom-left corner of the main menu. **Active** means initialization succeeded. **Custom** indicates that some features were turned off in preferences. **Check logs** indicates a setup problem. A successful startup cannot guarantee that another player will finish loading.

## If a friend still cannot join

| What the player sees | First check |
| --- | --- |
| Stuck on Syncing NPCBehaviors, NPCInventories or StorageEntity | On a copy of the world, finish a pending new recipe and retry. Then test active drying racks separately. Avoid deleting employees or save files. |
| Player moves behind the loading screen | Check the client's SCREEN and STAGE entries. Movement alone cannot confirm that inventory and world data have arrived. |
| Authentication failed | Check both Steam sessions and game versions. Close the prior connection and send a fresh invite. |
| Host left the game | Compare SUMMARY, CONNECTION_END and SEND_LOST on both PCs. Note which one appeared first. |
| No menu indicator | Check ShowMenuStatus, the game build and the current MelonLoader log. |

## Diagnose a failed join

Open the installer and click **Open logs**. You can do this while playing. Start with the last **SUMMARY** line of `Latest.log` in `%LOCALAPPDATA%\ScheduleI-MultiplayerFix\Logs`. The previous four sessions are kept as `Previous-1.log` through `Previous-4.log`. Each log is limited to about 2 MiB. Check the date at the top after a failed start. If the mod never loaded, use `MelonLoader\Latest.log` in the game folder instead.

| Entry | Meaning |
| --- | --- |
| BUILD, CONFIG, INFO, LIMIT | Verified game build, settings, installed hooks and the actual transport limit when first changed |
| TRANSPORT | Steam connection established, original limits and verified changes on this connection |
| CONNECTION_END | Steam end code when available, with a suggested next check |
| SEND_WAIT, SEND_DONE | Steam's outgoing queue was full, so the mod held messages. SEND_DONE means Steam accepted all of them. Receipt by the other PC is not confirmed. |
| SEND_LOST, SEND_END | Held messages could not be sent. SEND_LOST means the receiving player should rejoin. SEND_END means the connection closed first. |
| SEND_BUSY | Some short-lived updates, such as movement, were skipped while the queue was full. This is normal during a large transfer. |
| SEND_QUEUE, SEND_REJECTED | Steam refused a message and the game dropped it. SEND_QUEUE appears only when HoldRefusedMessages is off or could not start. |
| SCREEN | Client readiness check, a reason to keep waiting, or a request to close the loading screen |
| STAGE | Numbered attempt, loading stage and time since the attempt began. On the host, the last task sent to a numbered remote peer |
| WAIT | The same reported stage lasted at least 20 seconds. Work may still be progressing. |
| AUTH_FAILED, DUPLICATE_AUTH | An authentication rejection or a matching Steam error was observed. |
| CONNECTION_LOST, CONNECTION_CLOSED, CONNECTION_REJECTED | The transport lost, closed or did not accept a connection. The entry says which and what to compare. |
| BAD_PACKET | FishNet could not read received data. Check the other PC for SEND_LOST or SEND_QUEUE. |
| SUMMARY | One line per join attempt with its result, last confirmed step, first problem and next step |
| MESSAGE_SIZE, TIMEOUT, HOST_LOST | The transport or game reported a problem. Host loss by itself does not identify a cause. |
| EXCEPTION, CONTEXT | Game exception, whether a join stage was tracked and the first recognized stack frame if available. This may be unrelated to the join. |
| WARN, LOG, END | A fallback, a problem with reading or writing logs, a phase ending, disconnect or exit. Host completion does not confirm client receipt. |

The mod reads new lines from the local Unity `Player.log` for selected English error patterns. It writes predefined messages, local timestamps, phase labels and temporary peer numbers. It does not copy raw lines, chat, Steam IDs, authentication tickets or save data. No mod reports are uploaded automatically.

For a bug report, compare timestamps on the host and client, including any clock offset. Review excerpts before sharing. Raw Unity and MelonLoader logs may contain private details.

The [report form](https://github.com/koopio/ScheduleI-MultiplayerFix/issues/new?template=bug_report.md) lists what helps most. To compare the game with and without the mod, follow the [two-player checklist](docs/Two-player-checklist.md).

## What changes during a join

All ten options default to `true`. Edit the `[ScheduleIMultiplayerFix]` section of `UserData\MelonPreferences.cfg` with the game closed.

| Option | Behavior |
| --- | --- |
| LimitSteamMessages | Caps a FishySteamworks MTU above 512 KiB at 511 KiB. Smaller values remain unchanged. FishNet handles splitting. |
| HoldRefusedMessages | Keeps reliable messages that Steam refused because its queue was full, and sends them in order when there is room. Each connection may hold up to 32 MiB. Messages with an unclear result are never repeated. |
| IncreaseSteamQueue | Raises a smaller positive send queue limit to 2 MiB on the matching Steam connection. Used only when HoldRefusedMessages is off or could not start, because a larger queue also delays movement updates. |
| ExtendSteamTimeout | Raises a shorter positive Steam connected timeout to 30 seconds. A genuine disconnect can take longer to detect. |
| ClientProgressGrace | Delays the replication timeout only after task changes in the last 10 seconds, for at most 30 seconds from the first timeout. |
| ExperimentalRackOrder | Delays targeted drying rack operations while the host is still sending product definitions. Uses a per-peer queue, a 15-second fallback, and an early release once the host has sent its queued join data. |
| OrderMixingStations | Applies the same ordering to targeted mixer updates. Both station types share the queue. Operations that have ended or been replaced are discarded. Game build 0.4.8f10 has its own ordering, so both options are a second check until a two-player test confirms it. |
| CloseStaleLoadingScreen | After receiving replication completion, waits for five seconds of sampled world and local player readiness before asking the game to close an open non-tutorial loading screen. Stops checking after 90 seconds. |
| IgnoreConsoleClicks | Turns off text selection by mouse in the loader's console window. Otherwise a single click there pauses the whole game, and a paused host disconnects everyone. |
| ShowMenuStatus | Shows the local initialization state in the main menu. |

Station ordering and loading screen recovery are experimental. The host can observe a send before a client has received the data. A changed rack or interrupted join may still go out of sync. The mod avoids blindly replaying actions that could duplicate items. It does not fix Steam invitation failures before the game begins connecting.

## Remove

Close the game, reopen setup and click **Remove mod**. The DLL moves to a backup outside `Mods`. If setup owns the bundled loader and the Mods, Plugins and UserLibs folders are empty, setup disables the loader by renaming its verified bootstrap DLL. Other loader installations are left in place. The latest backup, logs, settings and support files remain. Setup can reactivate the bundled loader later.

## Build from source

Use the .NET 8 SDK. Building the mod does not require game files. Packaging requires Windows x64 and the .NET Framework compiler. Run from the repository root in PowerShell.

```powershell
dotnet build src/MultiplayerFix.csproj -c Release
dotnet run --project tests/Tests.csproj -c Release
New-Item -ItemType Directory -Force build | Out-Null
./installer/build.ps1 -Cache "$PWD/build" -Destination "$PWD/build/ScheduleI-MultiplayerFix-Setup.exe"
```

Run `build\ScheduleI-MultiplayerFix-Setup.exe` after packaging. The build script verifies the two archive downloads against pinned checksums. Original license and notice files are included in those archives. The repository excludes game assemblies, user data and packaged binaries.

## Verification and limits

Tests cover held messages and their limits, timeout policy, Steam socket ownership, screen readiness, queue order and isolation, disconnects, console input, log classification, privacy and rotation. Installer checks exercise discovery, repair, interruption, rollback, update and removal in separate test folders. See [measurements and limitations](docs/Multiplayer-investigation.md). A real large-save multiplayer test with two Steam accounts is still needed. Compare NPC inventories, storage, active drying racks and mixers on both PCs before saving over an existing world.

Background reading includes the [game's replication queue update](https://store.steampowered.com/news/app/3164500/view/779811868704244483), [player reports](https://steamcommunity.com/app/3164500/discussions/1/594035123771881466/), [Steam session API](https://partner.steamgames.com/doc/api/iSteamUser) and community descriptions of [Join Game Fix](https://www.nexusmods.com/schedule1/mods/2546) and [Host Left Game Fix](https://www.nexusmods.com/schedule1/mods/2572).
