# Schedule I Multiplayer Fix

**Experimentální verze 0.1.0-alpha.1 pro Windows, Schedule I 0.4.7 (Steam build 25796331, IL2CPP).** Cílem je vyřešit případy, kdy se stejná skupina připojí do nového světa, ale v rozehrané hře se načítání pokaždé zastaví jinde. Sestavení a samostatné testy logiky prošly. Funkčnost přímo ve hře zatím není ověřená.

## Co funguje v kódu a co potřebuje ověřit

| Příznak | Zásah | Kde |
| --- | --- | --- |
| Odpojení „Host left game“ při přenosu velkého množství dat | Zastropuje hodnotu vrácenou FishySteamworks.GetMTU na 511 KiB. Dělení dat zajišťuje FishNet. Menší hodnoty zůstávají beze změny. | Na odesílateli |
| Pomalá synchronizace NPC nebo úložišť | Při změně úlohy v posledních 10 sekundách odloží vypršení časového limitu replikace. Nejvýše 30 sekund od prvního překročení limitu. | Na připojujícím se počítači |
| Aktivní sušáky s vlastní směsí | Volitelně zdrží cílené zprávy sušáků do odeslání definic produktů konkrétnímu hráči. | U hostitele, ve výchozím stavu vypnuto |
| Loading World, Spawning Player, Syncing NPCBehaviors, NPCInventory, WorldStorageEntity | Zapisuje rozpoznané fáze načítání. Samotný název na obrazovce neurčuje příčinu. | Fáze na klientovi, začátek a konec přenosu na hostiteli |
| Authentication failed, opakovaný vstup | Zapisuje výsledek ověření, pokud ho hra oznámí. Nemění relace Steamu ani pravidla přístupu. | U hostitele |
| Nelze přijmout pozvánku do lobby před načítáním | Zatím bez opravy. Jde o jinou fázi než přenos světa. | V plánu |

Mod nečte ani neupravuje soubory uložených světů. Běžné ukládání hry dál funguje. Testuj na kopii světa, zvlášť pokud zapínáš experimentální řazení zpráv.

## První test

1. Exportuj zálohu světa a poznamenej si verzi hry obou hráčů. Na kopii vyzkoušej připojení bez modu. Sleduj také, zda lze přijmout pozvánku do prázdné lobby.
2. Nainstaluj [MelonLoader](https://github.com/LavaGang/MelonLoader) pro Schedule I. Sestavení používá API 0.7.3. Hru jednou spusť a ukonči.
3. Do složky `Schedule I/Mods` vlož pouze `ScheduleI.MultiplayerFix.dll`. Začni u hostitele. Pro časovou rezervu a přehled fází přidej mod i klientovi. Při prvním testu vynech jiné síťové mody, které mohou měnit stejné funkce.
4. V `Schedule I/MelonLoader/Latest.log` vyhledej `Hooked` a `Skipped`. Přeskočenou funkci považuj za neaktivní. Poznamenej si poslední fázi na klientovi a odpovídající čas u hostitele. Při sdílení výřezu odstraň jména, Steam ID a místní cesty.
5. Ověř opakované připojení, stav zásob, vlastní směsi, sušáky, zaměstnance a zákazníky na obou počítačích. Při rozdílech nepřepisuj původní svět. Pro odinstalaci ukonči hru a vyjmi DLL ze složky Mods.

V `UserData/MelonPreferences.cfg` lze po ukončení hry změnit položky v sekci `[ScheduleIMultiplayerFix]` a potom hru znovu spustit.

| Volba | Výchozí hodnota |
| --- | --- |
| LimitSteamMessages | true |
| ClientProgressGrace | true |
| ExperimentalRackOrder | false |

Experimentální režim využívá informaci hostitele o odeslání dat. Přijetí klientem není potvrzené. Po 15 sekundách nebo těsně před koncem replikace zkusí odeslat zbývající operace i bez potvrzení připravenosti. Odpojené hráče a zaniklé objekty vynechá. Změny obsahu sušáků během čekání mohou způsobit nesoulad. Při ověřování tuto volbu měň jako jedinou.

## Sestavení

Stačí .NET 8 SDK a přístup k NuGetu. Knihovny hry se hledají za běhu. Repozitář neobsahuje herní soubory.

```powershell
dotnet build src/MultiplayerFix.csproj -c Release
dotnet run --project tests/Tests.csproj -c Release
```

Výsledkem je `src/bin/Release/net6.0/ScheduleI.MultiplayerFix.dll`. Testy používají zdrojový soubor JoinPolicy.cs. Pokrývají limity zpráv, opakování fází, časové limity, oddělení front hráčů a řazení operací. Ověření vazeb Harmony, chování Steamu a úspěchu připojení vyžaduje hru.

## Další práce

- U každého selhání odlišit čekání na pozvánku, ověření, vytváření hráče a replikaci světa. Změřit průběh fronty při připojení dvou hráčů naráz.
- Při podezření na přetížení ověřit skutečné velikosti zpráv a dobu čekání. Ladit dávkování až podle naměřených údajů.
- Při chybě opakovaného připojení ověřit ukončení předchozí relace. Automaticky neopakovat operace, které by mohly zdvojit položky.
- Ověřit další verze samostatně. [Beta 0.4.8](https://steamdb.info/patchnotes/27164988/) mění pořadí síťových dat.

## Podklady

[Změny síťové fronty ve hře](https://steamdb.info/patchnotes/20814563/), [hlášení hráčů](https://steamcommunity.com/app/3164500/discussions/1/594035123771881466/) a popisy souvisejících komunitních modů [Join Game Fix](https://www.nexusmods.com/schedule1/mods/2546) a [Host Left Game Fix](https://www.nexusmods.com/schedule1/mods/2572). Tento projekt má vlastní implementaci.
