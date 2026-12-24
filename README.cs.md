# Schedule I Multiplayer Fix

**Beta 0.4.0 · Windows x64 · Steam 0.4.8f10 (IL2CPP)** · [English README](README.md)

## [Stáhnout instalátor pro Windows (.exe, 54,3 MiB)](https://github.com/koopio/ScheduleI-MultiplayerFix/releases/download/v0.4.0-beta/ScheduleI-MultiplayerFix-Setup.exe)

Zavři hru a spusť **ScheduleI-MultiplayerFix-Setup.exe**. Obsahuje potřebný loader i běhové prostředí. Na [stránce vydání](https://github.com/koopio/ScheduleI-MultiplayerFix/releases/tag/v0.4.0-beta) najdeš kontrolní součet SHA-256 a v části **Assets** stejný soubor.

Tenhle neoficiální mod pomáhá s připojováním do rozjetých světů. Když je odesílací fronta Steamu plná, původní hra data světa natrvalo zahodí. Mod si je ve správném pořadí podrží a odešle, jakmile se ve frontě uvolní místo. Hlídá také, aby data sušáků a míchaček počkala na produkty, na které odkazují. Na každém počítači, kde je nainstalovaný, zaznamenává průběh načítání.

Při testu na jednom počítači, přímo ve hře a přes její vlastní přenos Steamem, došlo bez modu 8 z 64 velkých zpráv. S modem jich došlo všech 64, nepoškozených a ve správném pořadí. Celé připojení dvou účtů Steamu do velkého světa zatím ověřené není, takže se neví, kolik nepovedených připojení mod opraví. Podrobnosti najdeš v [anglické zprávě o testech a hlášeních hráčů](docs/Multiplayer-investigation.md).

## Instalace a spuštění

Mod podporuje sestavení hry **27464112** z 24. prosince 2026. Instalátor i mod ověřují verzi podle herních souborů. Pro Mono a ostatní sestavení je instalace vypnutá. Před testem si zazálohuj svět a použij jeho kopii.

Začni u hostitele. Pro kontrolu načítací obrazovky, delší čekání při synchronizaci a log z obou stran nainstalujte stejnou verzi modu na oba počítače. Při testování vypněte ostatní mody, které upravují připojování.

1. Zavři hru a spusť `ScheduleI-MultiplayerFix-Setup.exe`. Instalátor je nepodepsaný. Obsahuje [MelonLoader 0.7.5](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.5) a místní kopii [.NET Runtime 6.0.36](https://dotnet.microsoft.com/en-us/download/dotnet/6.0). Kontroluje otisky obou balíčků.
2. Zkontroluj nalezenou složku. **Find in Steam** znovu prohledá knihovny Steamu. Přes **Choose folder** můžeš vybrat složku hry. Přes **Choose .exe** vyber `Schedule I.exe`. Složku nebo soubor můžeš také přetáhnout na okno instalátoru.
3. Klikni na **Install mod**. Pro aktualizaci známé verze použij **Verify and update**, které zároveň opraví chybějící nebo poškozené soubory. Pokud instalátor najde nekompatibilní loader nebo neznámou knihovnu stejného názvu, skončí a nic nezmění. Když selže některý z dalších kroků, vrátí svoje změny zpátky.
4. Spusť Schedule I běžně přes Steam. Mod se zapíná automaticky. Při prvním spuštění potřebuje MelonLoader internet a příprava může trvat několik minut.
5. V hlavním menu vlevo dole pod **Quit** hledej nápis **Multiplayer Fix**. Stav **Active** potvrzuje úspěšné spuštění modu. **Custom** znamená, že jsou některé funkce vypnuté. Při **Check logs** otevři logy.

Pokud máš pouze zdrojové soubory z GitHubu, instalační soubor si můžeš vytvořit podle [návodu na sestavení](#sestavení-ze-zdrojových-souborů).

## Když se kamarád pořád nemůže připojit

| Problém | Co zkusit |
| --- | --- |
| Načítání stojí na NPCBehaviors, NPCInventories nebo StorageEntity | Na kopii světa dokonči rozpracovaný nový recept a zkus připojení znovu. Pak samostatně vyzkoušej prázdné sušáky. Nemaž zaměstnance ani soubory světa. |
| Postava se hýbe za načítací obrazovkou | V logu hráče vyhledej SCREEN a STAGE. Samotný pohyb nepotvrzuje dokončení synchronizace inventářů a světa. |
| Authentication failed | Zkontrolujte přihlášení do Steamu a verzi hry na obou počítačích. Ukončete předchozí spojení a použijte novou pozvánku. |
| Host left the game | Porovnejte SUMMARY, CONNECTION_END a SEND_LOST na obou počítačích. Důležité je, co se stalo jako první. |
| V menu chybí indikátor | Zkontroluj ShowMenuStatus, verzi hry a aktuální log MelonLoaderu. |

## Jak číst logy

V instalátoru klikni na **Open logs**. Funguje to i při spuštěné hře. V adresáři `%LOCALAPPDATA%\ScheduleI-MultiplayerFix\Logs` najdeš aktuální `Latest.log`, ve kterém začni posledním řádkem **SUMMARY**, a až čtyři starší záznamy `Previous-1.log` až `Previous-4.log`. Každý má limit přibližně 2 MiB. Zkontroluj datum. Pokud se mod vůbec nespustil, podívej se do `MelonLoader\Latest.log` ve složce hry.

| Značka | Význam |
| --- | --- |
| BUILD, CONFIG, INFO, LIMIT | Verze hry, nastavení, připojené funkce a upravený limit velikosti zpráv. |
| TRANSPORT, CONNECTION_END | Vznik spojení, ověřené změny limitů nebo kód ukončení od Steamu, pokud je dostupný. |
| SEND_WAIT, SEND_DONE | Fronta Steamu byla plná a mod zprávy podržel. SEND_DONE znamená, že je Steam všechny přijal. Doručení na druhý počítač to nepotvrzuje. |
| SEND_LOST, SEND_END | Podržené zprávy se nepodařilo odeslat. Po SEND_LOST se má přijímající hráč připojit znovu. SEND_END znamená, že se spojení ukončilo dřív. |
| SEND_BUSY | Při plné frontě se vynechaly krátkodobé údaje, třeba o pohybu. Při velkém přenosu je to běžné. |
| SEND_QUEUE, SEND_REJECTED | Steam zprávu odmítl a hra ji zahodila. SEND_QUEUE se objeví jen při vypnuté nebo nespuštěné volbě HoldRefusedMessages. |
| MESSAGE_SIZE | Jednotlivá zpráva byla příliš velká. |
| SUMMARY | Jeden řádek pro každý pokus o připojení. Obsahuje výsledek, poslední potvrzený krok, první problém a co zkusit dál. |
| STAGE, WAIT | Číslo pokusu, fáze načítání a čas od začátku. WAIT se objeví po 20 sekundách bez změny fáze. Načítání může dál probíhat. |
| SCREEN | Na co se po synchronizaci ještě čeká nebo kdy mod požádal hru o zavření načítací obrazovky. |
| AUTH_FAILED, DUPLICATE_AUTH | Hra zamítla ověření nebo se objevila odpovídající chyba Steamu. |
| CONNECTION_LOST, CONNECTION_CLOSED, CONNECTION_REJECTED | Spojení se ztratilo, ukončilo nebo ho druhá strana nepřijala. Zápis uvádí, co porovnat. |
| BAD_PACKET | Přijatá data nešla přečíst. Na druhém počítači hledej SEND_LOST nebo SEND_QUEUE. |
| TIMEOUT, HOST_LOST | Vypršel čas nebo hra ohlásila ztrátu spojení s hostitelem. Důvod může být na obou stranách. |
| EXCEPTION, CONTEXT | Výjimka ve hře, stav připojování a případně rozpoznaná část hry. Výjimka může s připojením nesouviset. |
| WARN, LOG, END | Upozornění, náhradní postup, potíže se čtením nebo zápisem logu, konec fáze nebo odpojení. Odeslání dat hostitelem nepotvrzuje jejich přijetí. |

Mod vyhledává známé anglické chyby v nových řádcích místního `Player.log`. Do vlastního logu zapisuje předem připravené zprávy, místní čas, fáze a dočasná čísla hráčů. Nekopíruje chat, Steam ID, přihlašovací údaje ani data světa. Logy nikam automaticky neposílá.

Chybu nahlas přes [připravený formulář](https://github.com/koopio/ScheduleI-MultiplayerFix/issues/new?template=bug_report.md). Porovnat hru s modem a bez něj ti pomůže [anglický postup pro dva hráče](docs/Two-player-checklist.md). Sdílej jen zkontrolované úryvky. Původní logy hry a MelonLoaderu mohou obsahovat osobní údaje.

## Nastavení

Při zavřené hře otevři ve složce hry `UserData\MelonPreferences.cfg`. V sekci `[ScheduleIMultiplayerFix]` má všech deset voleb ve výchozím stavu hodnotu `true`. Jednotlivou funkci vypneš změnou na `false`.

| Volba | Funkce |
| --- | --- |
| LimitSteamMessages | Pokud limit jedné zprávy překračuje 512 KiB, sníží ho na 511 KiB. Rozdělení zpráv řeší FishNet. |
| HoldRefusedMessages | Podrží spolehlivé zprávy, které Steam odmítl kvůli plné frontě, a ve stejném pořadí je odešle, až bude místo. Pro každé spojení má limit 32 MiB. Zprávy s nejasným výsledkem nikdy neopakuje. |
| IncreaseSteamQueue | U daného spojení zvýší menší kladný limit odesílací fronty na 2 MiB. Použije se jen tehdy, když je HoldRefusedMessages vypnutá nebo se nespustí, protože větší fronta zároveň zpožďuje údaje o pohybu. |
| ExtendSteamTimeout | Kratší kladný časový limit navázaného spojení prodlouží na 30 sekund. Skutečné odpojení se může projevit později. |
| ClientProgressGrace | Pokud se během posledních 10 sekund změnila úloha synchronizace, počká nejvýše 30 sekund od prvního vypršení limitu. |
| ExperimentalRackOrder | Pozdrží data sušáků do odeslání definic produktů, nejdéle 15 sekund nebo do chvíle, kdy hostitel odešle všechna připravená data. |
| OrderMixingStations | Zařadí aktualizace míchaček do stejné fronty jako sušáky. Vynechá mezitím ukončené nebo nahrazené operace. Hra 0.4.8f10 už data řadí i sama, takže obě volby slouží jako druhá kontrola, dokud to nepotvrdí test ve dvou. |
| CloseStaleLoadingScreen | Po dokončení synchronizace čeká na pět sekund stabilní připravenosti světa a postavy. Potom může požádat hru o zavření obrazovky mimo tutoriál. Po 90 sekundách kontrolu ukončí. |
| IgnoreConsoleClicks | Vypne výběr textu myší v okně konzole loaderu. Jinak jediné kliknutí do něj pozastaví celou hru a pozastavený hostitel odpojí všechny ostatní. |
| ShowMenuStatus | Zobrazí v hlavním menu stav modu. |

Řazení aktualizací stanic a zavírání načítací obrazovky jsou experimentální. Před uložením porovnejte inventáře, sklady, sušáky a míchačky na obou počítačích. Problémy s doručením pozvánky před navázáním spojení mod neřeší.

## Odinstalace

Zavři hru, znovu spusť instalátor a klikni na **Remove mod**. Instalátor přesune knihovnu do zálohy mimo složku `Mods`. Pokud sám nainstaloval MelonLoader a složky `Mods`, `Plugins` a `UserLibs` jsou prázdné, vypne ho přejmenováním jeho ověřené spouštěcí knihovny. Ostatní instalace loaderu ponechá. Poslední záloha, logy, nastavení a podpůrné soubory zůstanou na disku.

## Sestavení ze zdrojových souborů

Použij .NET 8 SDK. Pro sestavení samotného modu nepotřebuješ soubory hry. Vytvoření instalátoru vyžaduje Windows x64 a kompilátor .NET Framework. V kořenové složce projektu spusť v PowerShellu následující příkazy.

```powershell
dotnet build src/MultiplayerFix.csproj -c Release
dotnet run --project tests/Tests.csproj -c Release
New-Item -ItemType Directory -Force build | Out-Null
./installer/build.ps1 -Cache "$PWD/build" -Destination "$PWD/build/ScheduleI-MultiplayerFix-Setup.exe"
```

Výsledný instalátor najdeš ve složce `build`. Skript ověří oba stažené balíčky podle předem uložených kontrolních součtů. Licence a původní oznámení jsou součástí balíčků.
