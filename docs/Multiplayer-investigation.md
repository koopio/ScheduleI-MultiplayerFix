# Multiplayer join investigation

**Beta 0.4.0 • Windows x64 • Steam build 27464112 • 0.4.8f10 IL2CPP • Sources reviewed on 24 December 2026**

"Cannot join" covers at least four separate problems: a stalled loading screen, a failed authentication, a lost connection, and damaged or outdated save data. This page records what is known about each, how strong the evidence is, and what the mod does about it.

## Findings

| Finding | Confidence | What the mod does |
| --- | --- | --- |
| When Steam's outgoing queue is full, the game's transport drops a reliable message for good. | **High** for the mechanism. It is visible in the upstream source and was reproduced inside the game, through the game's own transport. **Unknown** for how many real joins it affects. No public Schedule I log shows it. | Keeps the refused messages in order and sends them when Steam has room. |
| Drying rack, mixer or new recipe data can reach a joining client before the product it refers to. | **Medium.** Many player reports and four official ordering fixes point to it. It was not reproduced here. | Delays targeted station updates while product data is still being sent to that player. Build 0.4.8f10 now does this itself for every placed item. |
| A message above 512 KiB makes the transport close the connection. | **High** for the mechanism in the upstream source. **Low** as an explanation for a given "Host left the game". | Limits the message size that the transport offers to FishNet. |
| A Steam session that was never ended can block the next join as a duplicate. | **Low** for build 0.4.8f10. Its disconnect handler contains the call that ends the session. | Nothing. Earlier versions of the mod repeated that call. |
| A click into the loader's console window pauses the game. | **High.** It stopped the game for five minutes during a check. It can only affect players who use MelonLoader. | Turns off mouse selection in that window. |
| The loading screen can stay open although the player is ready. | **Medium.** Players report moving behind it. | Asks the game to close it after five seconds of confirmed readiness. |

The label on the loading screen is weak evidence. It shows the last observed progress, not the faulty object, and several groups saw it change between attempts.

## Player reports

The review covered 119 Steam threads and 74 official announcements. Reports with the same text or author count once. None were reproduced here. The amount of reports shows how common something is, not its cause.

| Date | Report | Outcome |
| --- | --- | --- |
| Mar 2025 | Stuck on "Spawning Player" in an existing world | Host [emptied the racks, saved and made a new lobby](https://steamcommunity.com/app/3164500/discussions/1/599648400266303906/#c599648491836292211). Many replies confirm it. |
| Apr 2025 | Same label, other workarounds failed | Joined after [clearing "new recipe unlocked" messages](https://steamcommunity.com/app/3164500/discussions/1/599648576856980391/?ctp=3#c599654119441992351). |
| Oct 2025 | "Initializing" | Host [removed unnamed new products from the mixers](https://steamcommunity.com/app/3164500/discussions/1/594036180445809356/#c594036392035788615). A second player confirmed it. |
| Dec 2025 | "Syncing NPCBehaviors" | Host [pressed DONE on one pending recipe](https://steamcommunity.com/app/3164500/discussions/1/616556735178605831/#c686365524184046595). A second player confirmed it. |
| Jan 2026 | Racks compared by content | [Mixed products on racks blocked joining, pure ones did not](https://steamcommunity.com/app/3164500/discussions/1/599663123959618455/#c691998565820548357). |
| Sep 2026 | 44 racks | [Removing all racks worked, putting some back failed, removing them again worked](https://steamcommunity.com/app/3164500/discussions/1/570422934214037670/#c565920039095639980). |
| Sep–Nov 2026 | Active racks on recent versions | Several new threads, for example [this one](https://steamcommunity.com/app/3164500/discussions/3/706660344651807668/). |
| Apr–Sep 2025 | Large amounts of trash | `cleartrash` [helped](https://steamcommunity.com/app/3164500/discussions/1/599648400266303906/?ctp=2#c599650845622111307) several groups and [failed](https://steamcommunity.com/app/3164500/discussions/1/695375086723698005/) for others. |
| Jan 2026 | Late world | One player [waits about 15 minutes and then loads](https://steamcommunity.com/app/3164500/discussions/1/695375086723698005/#c695375086723704259). This fits a slow transfer. |
| Apr, Sep 2025 | No racks at all | Players [were still stuck](https://steamcommunity.com/app/3164500/discussions/1/599648400266303906/?ctp=4#c599662433292966220). |
| Nov 2025 | No racks, nothing in mixers, labs or ovens | [Still stuck](https://steamcommunity.com/app/3164500/discussions/1/616556735178603374/?ctp=2#c664970992295405575) after verifying and reinstalling. |
| Nov 2025 | Same save, roles swapped | [The failure moved to the other player](https://steamcommunity.com/app/3164500/discussions/1/686363730789798580/#c690867591990743247), so it followed the joining role and not one PC. |
| Aug 2025, Dec 2026 | Rejoin | A client [joined once, left and could not return](https://steamcommunity.com/app/3164500/discussions/3/615423851387500375/), also in a new world. [Similar report](https://steamcommunity.com/app/3164500/discussions/3/565926948899263150/) after a long session. |
| Oct 2026 | "Authentication failed", both on Linux with Proton | The host [never registered a game connection](https://steamcommunity.com/app/3164500/discussions/3/588439869536389001/). Windows worked for the same pair. A Linux and Windows pair [also worked](https://steamcommunity.com/app/3164500/discussions/3/588439869536389001/#c588440207635929438). |
| Mar 2025 – Jul 2026 | "Host left the game" | Clients drop [while the host keeps playing](https://steamcommunity.com/app/3164500/discussions/1/599648251203938730/). No lasting fix was found. |

**Not read:** Nexus Mods, Thunderstore, SteamDB and Reddit refused automated access or were blocked, so statements about them come from search summaries. Searches in seven other languages found almost only English threads.

## Official timeline

| Date | Version | Relevant change |
| --- | --- | --- |
| 27–29 Mar 2025 | [Patch 3](https://store.steampowered.com/news/app/3164500/view/546730838559031462), [Patch 4](https://store.steampowered.com/news/app/3164500/view/546730838559032441) | Client timeout of 30 seconds. Automatic report when a join takes more than 90 seconds |
| 27 Sep 2025 | [0.4.0f8](https://store.steampowered.com/news/app/3164500/view/546747327690310149) | Fixed heavy graffiti traffic, and configuration data arriving too early |
| 2 Nov 2025 | [0.4.1](https://store.steampowered.com/news/app/3164500/view/779811868704244483) | Replication queue that spreads out join traffic. The developer calls exceeded bandwidth limits a likely cause of many connection issues |
| 18 Nov 2025 | [0.4.1f12](https://store.steampowered.com/news/app/3164500/view/624438963127452000) | Large networking rewrite to reduce bandwidth |
| 26 Dec 2025 | [0.4.2](https://store.steampowered.com/news/app/3164500/view/523111043238463501) | Fixed item data reaching a joining client before the created product |
| 9 Oct 2026 | [0.4.7](https://store.steampowered.com/news/app/3164500/view/690894858003415257) | No join fix listed |
| 5 Dec 2026 | [0.4.8 beta](https://store.steampowered.com/news/app/3164500/view/714545101887506361) | Fixed clients receiving data in the wrong order, and a drying rack index error |
| 24 Dec 2026 | [0.4.8](https://store.steampowered.com/news/app/3164500/view/234913738898016249) | Stable release, build 0.4.8f10. Lists the same fix for clients receiving data in the wrong order |

Reports about racks are older than the replication queue, so the queue cannot be their original cause. No official note mentions "Authentication failed" or "Host left the game".

**Only build 0.4.8f10 is supported.** The mod and setup check the game's metadata and refuse any other build. No two-player join result on this build was found.

### What changed in 0.4.8f10

The interfaces of both builds were compared, and the native code of 0.4.8f10 was read inside the running game.

- The join function has a new name and the exit function has different parameters. Mod versions made for 0.4.7f12 refuse this build.
- Every placed item now asks whether the joining player has already been sent the product data, and otherwise waits. Racks and mixers are included. This matches the official note and the strongest player reports.
- The transport still gives up a message that Steam refuses. This problem is not fixed.
- The game contains a second connection method through Unity's relay service. Its use on Steam was not confirmed. The mod logs a note if a join does not use the Steam transport.

## Join sequence and first check

| Step | What happens | Sign of a problem | Log entries |
| --- | --- | --- | --- |
| 1. Invite and lobby | Steam connects the players in a lobby. No game connection yet | The friend never reaches a loading screen | None. The mod cannot see this step |
| 2. Transport | FishySteamworks opens a Steam connection | The screen stays on connecting | TRANSPORT, CONNECTION_REJECTED, CONNECTION_END |
| 3. Authentication | The host checks the Steam ticket | "Authentication failed" | AUTH_FAILED, DUPLICATE_AUTH |
| 4. World transfer | The host's replication queue sends products, stations, storage and NPCs to one player | A sync label that does not change | STAGE, WAIT, SEND_WAIT, SEND_DONE, SEND_LOST |
| 5. Completion | The host sends the end of replication and the client receives it | Host finished, client did not | SUMMARY on both PCs |
| 6. World ready | The scene and the local player are loaded | The player moves behind the loading screen | SCREEN |
| 7. Play and rejoin | Normal traffic. Leaving ends the connection and the Steam session | "Host left the game", or a second join fails | CONNECTION_LOST, HOST_LOST, DUPLICATE_AUTH |

| First unusual entry | Meaning | Next step |
| --- | --- | --- |
| SEND_WAIT, then SEND_DONE on the host | The queue was full and nothing was lost on the way to Steam | If the client still stalls, look for its first EXCEPTION or BAD_PACKET |
| SEND_LOST on the host | Data is missing on the client | Leave and rejoin |
| SEND_QUEUE | The original loss happened, because HoldRefusedMessages is off or could not start | Turn the option on and check for a skipped hook |
| No SEND entry, the client stops on a label | Data was sent but not processed, or arrived in the wrong order | On a copy of the world, finish pending recipes, then test active racks |
| MESSAGE_SIZE or SEND_REJECTED | Steam did not accept one message | Compare the LIMIT entry on the sending PC |
| DUPLICATE_AUTH | An earlier Steam session is still open | Restart both games and send a fresh invite |
| CONNECTION_END or CONNECTION_LOST alone | The network path or the other game ended | Compare the time on both PCs |

## Why refused messages are lost

Valve's [send function](https://partner.steamgames.com/doc/api/ISteamNetworkingSockets#SendMessageToConnection) returns `k_EResultLimitExceeded` when the waiting data and the new message exceed the queue limit, 512 KiB by default. The [check](https://github.com/ValveSoftware/GameNetworkingSockets/blob/27706bd740db333167f4c6b7f7bf7723479f8aaa/src/steamnetworkingsockets/clientlib/steamnetworkingsockets_snp.cpp#L319-L324) runs before anything is queued, so Steam has definitely not taken the message and offering it again cannot duplicate it.

FishySteamworks [logs the refusal and returns](https://github.com/FirstGearGames/FishySteamworks/blob/96c0c4cd213b4e61e331a149d2b453e8c7eee0bd/FishNet/Plugins/FishySteamworks/Core/CommonSocket.cs#L149-L159). FishNet never learns about it, because the transport's send method has no result. The reliable channel guarantees delivery only for messages that Steam accepted. The connection stays open and the receiver waits for data that will not come.

The mod handles exactly this result:

- Only reliable messages that Steam refused for a full queue are kept. Later reliable messages for the same player wait behind them, so the order never changes.
- Any other result, or an exception, ends the holding for that player. Nothing with an unclear result is repeated.
- Limits: 32 MiB and 65,536 messages for each player, 96 MiB in total, and 60 seconds without progress. After a limit the original behavior applies, and SEND_LOST is logged.
- A disconnect discards everything held for that connection.
- The mod offers messages at most ten times a second for each connection. This leaves room for movement and other short-lived updates.

The game ships its own build of the transport. The references above show the upstream source. The [developer check](#repeating-the-developer-check) confirmed the same behavior in the game's code.

### Patches that never ran

The native compiler copies many small methods into their callers. A patch on such a method is registered without an error but never runs. The developer check lists the real callers, and it found this for the public Steam send function, the client's progress and completion messages, the host's progress messages, the load status and the drying rack message. Version 0.3.0 patched all of these except the send function. The method metadata of build 0.4.7f12 showed the same pattern, but its native code can no longer be checked. Version 0.4.0 patches code that the game reaches, or reads the state directly.

## Measurements

### Refused messages, Valve's open-source library

One Linux machine, encrypted local connection, default rate of 256 KiB per second. Every byte, length and position was checked.

| 8 MiB sent at once in 64 KiB messages | Delivered | Finished after | Typical delay of short-lived updates |
| --- | ---: | ---: | ---: |
| Original, 512 KiB queue | 8/128 | 2.1 s | 1.1 s |
| Mod 0.3.0, 2 MiB queue | 32/128 | 8.3 s | 4.5 s |
| Refused messages kept, 512 KiB queue | **128/128** | 35.1 s | 1.9 s |
| Refused messages kept, 2 MiB queue | **128/128** | 34.7 s | 8.1 s |

- 508 runs covered bursts of 1 to 8 MiB, messages of 1, 64 and 511 KiB, 2% packet loss with a 100 ms round trip, and a receiver that stopped reading for 5 or 40 seconds. Keeping refused messages lost nothing in any run. Nothing was damaged, repeated or reordered. These runs were made before the pause described below was added. Afterwards the hook tests and one run for each of two message sizes were repeated, with the same delivery.
- A larger queue does not finish sooner. It only delays short-lived updates about four times longer. For that reason IncreaseSteamQueue now applies only when refused messages are not kept.
- With many 1 KiB messages, refilling the queue on every frame left almost no room for short-lived updates. After the pause of 0.1 seconds was added, 236 of 280 arrived. Without it, 36 of 268 did.
- The mod's real hook gave the same result in a small test host: 64/64 messages of 64 KiB, 8/8 of 511 KiB and 4,096/4,096 of 1 KiB. If the hook itself fails in the middle of a transfer, the loss is logged and no older message arrives after a newer one.

These runs do not include the Steam client, a relay, the game or a world. The amount of data in a real join was not measured. Valve's web page says the default rate is unlimited, while the open-source code uses 256 KiB per second. The mod logs the actual values under TRANSPORT.

### Inside the game, build 0.4.8f10

The real Steam client, local socket pairs, 24 December 2026. "Game transport" sends with the game's own FishySteamworks code.

| Data sent at once | Without the mod | With the mod |
| --- | ---: | ---: |
| Game transport, 64 messages of 64 KiB | 8/64 | **64/64** |
| Game transport, 4,096 messages of 1 KiB | 876/4,096 | **4,096/4,096** |
| 64 messages of 64 KiB | 8/64 | **64/64** |
| 64 messages of 64 KiB, 2 MiB queue | 32/64 | **64/64** |
| 8 messages of 511 KiB, 2 MiB queue | 4/8 | **8/8** |
| Two receivers, the first stops reading for 5 s, 2 MiB queue | 32/64 and 32/64 | **64/64 and 64/64** |

Everything that arrived with the mod was undamaged and in order. Without the mod, 364 of the 876 small messages arrived after a gap, so the receiver got later data while earlier data was missing. When one of two connections closed during a transfer, the other still received all 64 messages, and the log listed the messages that were given up. Steam reported a rate of 262,144 bytes per second, so 4 MiB took 16.5 seconds. The game was in its main menu. No world was loaded and no second player took part.

### Larger queue, Steam client in the game (0.3.0)

An earlier check inside the supported game build used local pairs of the real Steam transport and bursts of 16 messages of 64 KiB. The sender stopped at the first refusal, always `k_EResultLimitExceeded`.

| Run | Control received | With change | Change on the sending socket |
| --- | ---: | ---: | --- |
| 1 | 7/16 | 16/16 | Client path, queue only |
| 2 | 8/16 | 16/16 | Host path, queue and connected timeout |
| 3 | 8/16 | 16/16 | Client path, queue and connected timeout |

Steam readback confirmed 524,288 → 2,097,152 bytes and 10,000 → 30,000 ms. The game reported a transport message size of 1,048,576 bytes, twice Steam's limit. The mod reduced it to 523,264.

## Options reviewed

| Option | Decision | Reason and open question |
| --- | --- | --- |
| HoldRefusedMessages | New, on | Removes a confirmed loss. A join that used to finish with missing data now takes longer, so a game timer could end it first. |
| IncreaseSteamQueue | Kept as a fallback | Raises the limit, but a larger burst still loses data and other updates wait longer. |
| LimitSteamMessages | Kept | Matches the documented Steam limit. |
| ExtendSteamTimeout | Kept | Gives a stalled client more time. No measurement shows that it helps, and a real disconnect takes longer to notice. |
| ClientProgressGrace | Kept | Bounded to 30 seconds and only while tasks change. |
| ExperimentalRackOrder, OrderMixingStations | Kept, experimental | Fit the strongest reports. Build 0.4.8f10 orders this data itself, so the options should find nothing to hold. They stay until a two-player test confirms that. |
| CloseStaleLoadingScreen | Kept | Uses the game's own close method once and never sets a completion flag. |
| CloseStaleSessions | Removed | The game ends the session in the same handler. The mod could not see that and would have ended it twice. |
| IgnoreConsoleClicks | New, on | Prevents a pause of the whole game. Text in the console can no longer be selected by dragging. The log file has the same text. |
| ShowMenuStatus | Kept | Display only. |

## Strongest evidence against a full queue as the main cause

1. Pressing DONE on one recipe, or removing one unnamed mix, fixed some joins. That removes almost no data.
2. One player reports that mixed products on racks block joining and pure ones do not. This points to content, not size.
3. The developer fixed four ordering bugs that match these reports. The game's own order can be wrong even if every message arrives.
4. An exception can leave the same screen. A [published trace](https://github.com/alexanderisgood/Schedule2-Mod/pull/1) from a modded game shows one ending the client's loading.
5. Small and new worlds also fail, and some failures happen only when rejoining.
6. The game's replication queue already spreads out traffic since November 2025. Reports continued.
7. No public log from this game shows a refused message.

In favor of the queue: the developer's statement about bandwidth, the graffiti fix, improvements after clearing trash, and stalls that end after a long wait. Both explanations can be true at once, because a lost product definition looks exactly like one that arrives too late.

## Verification

| Check | Status for 0.4.0 |
| --- | --- |
| 167 automated checks: refused messages, limits, disconnects, station order, timeouts, readiness, console input, logging and privacy | Passed on Linux. 166 passed on Windows, where a full disk is not simulated |
| 508 transport runs and the mod's hook with Valve's library | Passed on Linux, not the Steam client |
| 128 installer checks: discovery, damaged and unknown files, links, interruption at each step, rollback, update, removal and window layout | Passed on Windows in synthetic game folders. Layout at 125% to 200% scaling was checked under Wine |
| Hook, transport check and method callers inside the game | Passed on 0.4.8f10, main menu only |
| Installer with a real game installation | Passed on 0.4.8f10: update of a folder with 0.3.0, start through Steam, menu status, repeated setup, removal with and without another mod, reinstall. Saves unchanged. A folder without any loader files was tested only synthetically |
| Console protection | The setting was read back inside the game. A real click with the mod installed was **not tested** |
| Join with two Steam accounts | **Not run yet** |

An intermediate shutdown of 0.3.0 logged an exception in avatar eye animation outside a join. It did not repeat.

### Repeating the developer check

The check runs inside the supported game and never enters a world. Build it with the MelonLoader 0.7.5 folder from the installer package or a game installation:

```powershell
dotnet build integration/LocalTransportCheck.csproj -c Release -p:LoaderPath="<GAME_DIR>\MelonLoader"
```

With the game closed, temporarily place only `integration/bin/Release/net6.0/LocalTransportCheck.dll` in the game's Mods folder, alone for the control and next to the mod for the comparison. Stay in the main menu until `MelonLoader/Latest.log` shows "Transport check complete." Check the counts and any readback warnings. Close the game and move the check out of Mods before playing. Never include it in a player package.

`integration/TransportBench` repeats the measurements with a local build of Valve's library. Set `GNS_LIBRARY` to its path.

### Two players

Only two PCs with two Steam accounts can show that a join works. Follow the [two-player checklist](Two-player-checklist.md).

## Still unexplained

- Why some players without racks, mixers or employees still stall.
- Why sleeping, or waiting until 4 AM, helps some groups.
- Why the same save sometimes works later without a change.
- Why two Linux players could not connect while a mixed pair could.
- Whether a specific action, such as opening a van, sends an oversized message.

For reports, share only reviewed excerpts from the mod's own log. Keep saves, raw logs, player identifiers and authentication data private.
