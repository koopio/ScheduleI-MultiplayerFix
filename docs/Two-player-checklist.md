# Two-player checklist

Automated checks and local socket tests cannot prove that a join works. This checklist needs two PCs, two Steam accounts that are friends, and about 30 minutes. Both players must agree to the test.

## Prepare

1. Export a backup of the world on the host. Play the test on a **copy** in a free save slot, never on the only save.
2. Check that both PCs show the same game version and mod version. Turn off other network mods.
3. Note the difference between the two PC clocks. The logs use local time.
4. Choose a world that failed before. Without a world that fails, a successful join shows only that nothing got worse.

## Run

Restart both games before each attempt. Alternate the order of A and B. Do each case at least three times and count every failure, timeout and crash.

| Case | Host | Client |
| --- | --- | --- |
| A | Game without the mod, or `HoldRefusedMessages = false` | Same as the host |
| B | Mod with default options | Mod with default options |
| C | Mod with default options | Game without the mod |

In each case, join the running world, play for two minutes, leave, and join again without restarting.

## Check after every join

| Check | Expected on both PCs |
| --- | --- |
| Movement, doors, vehicles | Work normally |
| Inventory, cash and bank balance | Same as before the join |
| Two storage racks, one drying rack, one mixing station | Same items, quantity and progress |
| Employees and NPCs | Present and moving |
| Move one item into storage | Appears once for the other player |
| Leave and rejoin | No missing or duplicate items |

A join passes only if every row matches. Stop using the test copy after any mismatch.

## Read the logs

Open the installer and click **Open logs** on both PCs. For each attempt, write down the SUMMARY line and whether the host logged SEND_WAIT, SEND_DONE or SEND_LOST. **SEND_WAIT followed by SEND_DONE on the host** in case B, together with a failure in case A, is the strongest sign that held messages made the difference.

| Attempt | Case | Result | Seconds to control | Host SEND entries | First problem | World matches |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | | | | | | |
| 2 | | | | | | |
| 3 | | | | | | |

Keep saves and raw logs private. Share only this table and reviewed lines from the mod's log.
