# Schedule I Multiplayer Fix

**Beta 0.2.2 · Windows x64 · Steam 0.4.7f12 (IL2CPP)**

This unofficial mod targets multiplayer joins that stall or disconnect as a saved world grows. It limits oversized Steam messages, tracks loading progress and attempts to resolve two specific causes of failed joins. It also writes a local report to help tell a slow join from a failed one.

The installer and mod check the game metadata for build 25796331. Other builds, including Mono, are unsupported. The installer will not patch them. Export a backup and test on a copy of your world.

## Install and play

1. Close the game and run `ScheduleI-MultiplayerFix-Setup.exe`. The Windows installer includes [MelonLoader 0.7.5](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.5) and a private copy of [Microsoft .NET Runtime 6.0.36](https://dotnet.microsoft.com/en-us/download/dotnet/6.0) under the loader directory. Setup checks the embedded archive hashes. This package is unsigned.
2. Check the detected folder. **Find in Steam** searches registered Steam libraries. You can also use **Choose folder**, **Choose .exe**, or drop the folder or `Schedule I.exe` onto the window.
3. Click **Install mod**. Use **Verify and update** if a recognized version is already present. Setup stops if it detects an incompatible loader or an unknown DLL with the same name.
4. Launch Schedule I normally through Steam. The first launch needs internet access while MelonLoader prepares its Unity bindings. Allow several minutes. No extra launcher is needed.
5. Look for **Multiplayer Fix** under **Quit** in the bottom-left corner of the main menu. **Active** means initialization succeeded. **Custom** indicates that some features were turned off in preferences. **Check logs** indicates a setup problem. A successful startup cannot guarantee that another player will finish loading.

Start with the host. For the client timeout extension, client diagnostics and outgoing message protection on both sides, use the same build on both PCs. Avoid overlapping network patches during testing.

## Diagnose a failed join

Open the installer and click **Open logs**. You can do this while playing. Look for `Latest.log` in `%LOCALAPPDATA%\ScheduleI-MultiplayerFix\Logs`. The previous four sessions are kept as `Previous-1.log` through `Previous-4.log`. Each log is limited to about 2 MiB. Check the date at the top after a failed start. If the mod never loaded, use `MelonLoader\Latest.log` in the game folder instead.

| Entry | Meaning |
| --- | --- |
| BUILD, INFO, LIMIT | Verified game build, settings, installed hooks and the actual transport limit when first changed |
| STAGE | Local loading stage or the last task sent to a numbered remote peer |
| WAIT | The same reported stage lasted at least 20 seconds. Work may still be progressing. |
| AUTH_FAILED, DUPLICATE_AUTH | An authentication rejection or a matching Steam error was observed. |
| MESSAGE_SIZE, TIMEOUT, HOST_LOST | The transport or game reported a problem. Host loss by itself does not identify a cause. |
| EXCEPTION | A known exception pattern appeared in the game log. It may be unrelated to the join. |
| WARN, END | A fallback, phase ending, disconnect or exit. Host completion does not confirm client receipt. |

The mod reads new lines from the local Unity `Player.log` for selected English error patterns. It writes predefined messages, local timestamps, phase labels and temporary peer numbers. It does not copy raw lines, chat, Steam IDs, authentication tickets or save data. No mod reports are uploaded automatically.

For a bug report, compare timestamps on the host and client, including any clock offset. Note the build, other mods, whether a fresh save works, the last stage on each PC and the first error. Review excerpts before sharing. Raw Unity and MelonLoader logs may contain private details.

## What changes during a join

All five options default to `true`. Edit the `[ScheduleIMultiplayerFix]` section of `UserData\MelonPreferences.cfg` with the game closed.

| Option | Behavior |
| --- | --- |
| LimitSteamMessages | Caps a FishySteamworks MTU above 512 KiB at 511 KiB. Smaller values remain unchanged. FishNet handles splitting. |
| ClientProgressGrace | Delays the replication timeout only after task changes in the last 10 seconds, for at most 30 seconds from the first timeout. |
| ExperimentalRackOrder | Delays targeted drying rack operations while the host is still sending product definitions. Uses a per-peer queue and a 15-second fallback, with early release before host completion. |
| CloseStaleSessions | Attempts to end a disconnected remote user's remaining Steam session when the game has removed its association and no corresponding cleanup was observed. Does not change authentication results. |
| ShowMenuStatus | Shows the local initialization state in the main menu. |

Rack ordering is experimental. The host can observe a send before a client has received the data. A changed rack or interrupted join may still go out of sync. The mod avoids blindly replaying actions that could duplicate items. It does not fix Steam invitation failures before the game begins connecting.

## Remove

Close the game, reopen setup and click **Remove mod**. The DLL moves to a backup outside `Mods`. If setup owns the bundled loader and the Mods, Plugins and UserLibs folders are empty, setup disables the loader by renaming its verified bootstrap DLL. Other loader installations are left in place. Backups, logs, settings and support files remain. Setup can reactivate the bundled loader later.

## Build from source

Use the .NET 8 SDK. Building the mod does not require game files. Packaging requires Windows x64 and the .NET Framework compiler. Run from the repository root in PowerShell.

```powershell
dotnet build src/MultiplayerFix.csproj -c Release
dotnet run --project tests/Tests.csproj -c Release
New-Item -ItemType Directory -Force build | Out-Null
./installer/build.ps1 -Cache "$PWD/build" -Destination "$PWD/build/ScheduleI-MultiplayerFix-Setup.exe"
```

The build script verifies the two archive downloads against pinned checksums. Original license and notice files are included in those archives. The repository excludes game assemblies, user data and packaged binaries.

## Verification and limits

The tests cover timeout policy, queue order and isolation, disconnects, session cleanup decisions, log classification, privacy and rotation. Installer checks exercise discovery, rollback, update and removal using a separate test folder. Live testing has covered startup on build 0.4.7f12. A real large-save multiplayer test with two Steam accounts is still needed. Compare NPC inventories, storage and active drying racks on both PCs before saving over an existing world.

Background reading includes the [game's replication queue update](https://steamdb.info/patchnotes/20814563/), [player reports](https://steamcommunity.com/app/3164500/discussions/1/594035123771881466/), [Steam session API](https://partner.steamgames.com/doc/api/iSteamUser) and community descriptions of [Join Game Fix](https://www.nexusmods.com/schedule1/mods/2546) and [Host Left Game Fix](https://www.nexusmods.com/schedule1/mods/2572).
