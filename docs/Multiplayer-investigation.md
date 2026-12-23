# Multiplayer join investigation

**Beta 0.3.0 • Windows x64 • Steam build 25796331 • 0.4.7f12 IL2CPP**

A full Steam send queue was reproducible on one PC. A larger queue resolved the test burst in all three trials. No two-account test has established which failure occurs in a particular late-game save. There is no verified entity threshold or guaranteed failing public save in this investigation.

## Reading the reports

| Observation and evidence | What to check in this build |
| --- | --- |
| [Steam players](https://steamcommunity.com/app/3164500/discussions/1/795584078204168598/) report stalls on storage. Other players see [NPC inventory or behavior](https://steamcommunity.com/app/3164500/discussions/3/687490776811196349/) and describe changing several things at once. | Compare the last stages on both PCs. A label shows the last observed progress. It does not establish that the object in that label is broken. Avoid deleting NPCs or property files. |
| [Reddit reports](https://www.reddit.com/r/Schedule_I/comments/1p7e5jz/fix_for_stuck_at_syncing_npc_inventories_or_npc/) associate active drying operations and pending recipes with failed joins. A [Steam discussion](https://steamcommunity.com/app/3164500/discussions/1/616556735178605831/) describes completing a new recipe before inviting a friend. [Join Game Fix](https://www.nexusmods.com/schedule1/mods/2546) describes a race between custom definitions and rack updates. | The host checks whether product data has been sent to this peer before releasing targeted station operations. See the deferral and fallback messages. A send does not confirm client receipt. Try finishing a pending recipe on a disposable copy if the join still fails. |
| [Players can sometimes move behind a loading screen](https://steamcommunity.com/app/3164500/discussions/1/792200849038255457/). [Another group](https://www.reddit.com/r/Schedule_I/comments/1o4b2ny/cant_join_my_friends_world_after_crash/) reported this during initialization after a crash. | Movement alone is unsafe as a readiness check. The client must receive replication completion and observe a loaded game scene, no active load, a spawned and loaded local player, and an open non-tutorial screen for five seconds. The mod calls the game's normal close method once. It never sets completion or spawn flags. |
| [Authentication failures](https://steamcommunity.com/app/3164500/discussions/3/588439869536389001/) can happen separately from world transfer. [Steam documents the auth session lifecycle](https://partner.steamgames.com/doc/api/ISteamUser#EndAuthSession). | Check for AUTH_FAILED or DUPLICATE_AUTH before replication. A cleanup attempt requires an authenticated remote that stopped, no matching cleanup observed and no remaining association. The game decides who is allowed to join. |
| [Host loss reports](https://www.reddit.com/r/Schedule_I/comments/1jmnki3/host_left_the_game_issue/) and descriptions of [Host Left Game Fix](https://www.nexusmods.com/schedule1/mods/2572) and [ConnectionGuard](https://www.nexusmods.com/schedule1/mods/1741) describe disconnect symptoms. | Compare CONNECTION_END, TIMEOUT and HOST_LOST across PCs. A disconnect can have many causes. A route failure, Steam outage, invitation problem or real host shutdown cannot be repaired by changing the replication timer. |

The developer introduced [staggered replication in 0.4.1f12](https://steamdb.info/patchnotes/20814563/). The [0.4.8 open beta notes](https://steamdb.info/patchnotes/27164988/) mention a data ordering fix and NPC bandwidth changes. The precise affected operations are unclear. This package checks the 0.4.7f12 metadata fingerprint and skips other builds. Retest before extending support.

## Steam transport measurements

[Valve's send API](https://partner.steamgames.com/doc/api/ISteamNetworkingSockets#SendMessageToConnection) distinguishes an oversized individual message from a queue that cannot accept another send. The [reference implementation](https://github.com/ValveSoftware/GameNetworkingSockets/blob/master/src/steamnetworkingsockets/clientlib/csteamnetworkingsockets.cpp) also defines separate queue and connected timeout settings.

The installed game reported a FishySteamworks message budget of 1,048,576 bytes. The mod reduced it to 523,264 bytes for FishNet framing. The separate socket test used only 65,536-byte reliable messages. Each run attempted a burst of 16 messages with a fresh local pair. The sender stopped at the first refusal. The receiver checked every byte, message length and sequence. Each control stopped with `k_EResultLimitExceeded`.

| Run | Control received | With change | Change on the sending socket |
| --- | ---: | ---: | --- |
| 1 | 7/16 | 16/16 | Client path, queue only |
| 2 | 8/16 | 16/16 | Host path, queue and connected timeout |
| 3 | 8/16 | 16/16 | Client path, queue and connected timeout |

Steam readback confirmed 524,288 → 2,097,152 bytes for the send queue and 10,000 → 30,000 ms when the connected timeout was enabled. The first run isolates queue size. These results do not demonstrate a benefit from the timeout setting. Higher queue limits allow more data to wait, which may increase delay and memory use. A longer timeout can delay detection of a genuine disconnect.

The fixture uses the real local Steam transport with synthetic owner and callback inputs to the same limit-setting code. It does not simulate a remote lobby, real callback delivery, a save transfer, Steam authentication, relay latency or packet loss. Results can vary with timing. A larger burst can still fill the queue. The mod does not retry ambiguous sends.

## Verification

- 67 automated checks cover 1,000 randomized queue scenarios, all 128 combinations of screen readiness flags, disconnect and reconnect handling, Steam ownership checks, timeout boundaries, privacy and logging.
- 15 installer checks cover discovery, manual selection, incompatible files, rollback, update, reactivation and removal in an isolated folder.
- Live checks covered updating from 0.2.2, removing and reinstalling, a Steam launch, 23 hook registrations, the menu indicator and shutdown. An intermediate shutdown logged an exception in avatar eye animation outside a join. It did not repeat in the subsequent unmodified or final modded run. The report now records an allowlisted stack label and whether a load stage was being tracked.
- The diagnostic module is excluded from setup. No player saves or original log files are distributed.

### Repeating the local developer test

On the supported Windows game build, start the installed mod once to generate MelonLoader bindings and close the game. From the repository directory, set `$game` to the actual game folder and run the following command.

```powershell
dotnet build integration/LocalTransportCheck.csproj -c Release -p:GamePath="$game"
```

With the game closed, temporarily place only `integration/bin/Release/net6.0/LocalTransportCheck.dll` in the game's Mods folder. Stay at the main menu until phases 0–5 finish in `MelonLoader/Latest.log`. Even phases are controls. Check the counts and any readback warnings. Close the game and move the fixture out of Mods before playing. Never include it in a player package.

### Decisive two-player test still needed

1. Back up the world. Start with a separate copy and two Steam accounts on the same supported build. Avoid other networking mods. Record whether a fresh world works first.
2. Compare the same late-game snapshot with no mod, host only and both PCs patched. Use fresh game sessions, the same join order and similar network conditions. Repeat each case three times. Record attempts that time out.
3. On the copies, vary one factor at a time. Try an idle station, active custom drying, a pending new mix, then both. Repeat with the client joining an already loaded world and with both players in the lobby before world load.
4. Compare host and client clocks. Record the first failure, last STAGE, TRANSPORT values, elapsed time, and whether the client saw completion. Host completion alone is insufficient. Check the dedicated log before restarting repeatedly.
5. Check movement, inventories, employees, storage and station contents on both PCs. Disconnect once and reconnect. Count a pass only when both players agree on state and no duplicate or missing operations appear. Stop using the test copy on any mismatch.

For reports, share only reviewed excerpts from the dedicated mod log. Keep original saves, raw logs, player identifiers and authentication data private.
