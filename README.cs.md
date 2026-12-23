# Schedule I Multiplayer Fix

**Beta 0.3.0 · Windows x64 · Steam 0.4.7f12 (IL2CPP)** · [English README](README.md)

## [Stáhnout instalátor pro Windows (.exe, 54,2 MiB)](https://github.com/koopio/ScheduleI-MultiplayerFix/releases/download/v0.3.0-beta/ScheduleI-MultiplayerFix-Setup.exe)

Zavři hru a spusť **ScheduleI-MultiplayerFix-Setup.exe**. Obsahuje potřebný loader i běhové prostředí. Na [stránce vydání](https://github.com/koopio/ScheduleI-MultiplayerFix/releases/tag/v0.3.0-beta) najdeš kontrolní součet SHA-256 a v části **Assets** stejný soubor. Pokud GitHub u soukromého repozitáře ukazuje chybu 404, přihlas se účtem, který má k repozitáři přístup.

Tenhle neoficiální mod pomáhá s připojováním do rozjetých světů. Zvětšuje frontu pro odesílání dat přes Steam a upravuje pořadí, ve kterém hostitel posílá informace o sušácích a míchačkách. Na každém počítači, kde je nainstalovaný, zaznamenává průběh načítání.

Při třech místních testech přijala původní fronta 7, 8 a 8 zpráv ze 16. Po zvětšení došlo pokaždé všech 16 zpráv. Celé připojení dvou účtů Steamu do velkého světa zatím ověřené není. Podrobnosti najdeš v [anglické zprávě o testech a hlášeních hráčů](docs/Multiplayer-investigation.md).

## Instalace a spuštění

Mod podporuje sestavení hry **25796331**. Instalátor i mod ověřují verzi podle herních souborů. Pro Mono a ostatní sestavení je instalace vypnutá. Před testem si zazálohuj svět a použij jeho kopii.

Začni u hostitele. Pro kontrolu načítací obrazovky, delší čekání při synchronizaci a log z obou stran nainstalujte stejnou verzi modu na oba počítače. Při testování vypněte ostatní mody, které upravují připojování.

1. Zavři hru a spusť `ScheduleI-MultiplayerFix-Setup.exe`. Instalátor je nepodepsaný. Obsahuje [MelonLoader 0.7.5](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.5) a místní kopii [.NET Runtime 6.0.36](https://dotnet.microsoft.com/en-us/download/dotnet/6.0). Kontroluje otisky obou balíčků.
2. Zkontroluj nalezenou složku. **Find in Steam** znovu prohledá knihovny Steamu. Přes **Choose folder** můžeš vybrat složku hry. Přes **Choose .exe** vyber `Schedule I.exe`. Složku nebo soubor můžeš také přetáhnout na okno instalátoru.
3. Klikni na **Install mod**. Pro aktualizaci známé verze použij **Verify and update**. Pokud instalátor najde nekompatibilní loader nebo neznámou knihovnu stejného názvu, zastaví instalaci.
4. Spusť Schedule I běžně přes Steam. Mod se zapíná automaticky. Při prvním spuštění potřebuje MelonLoader internet a příprava může trvat několik minut.
5. V hlavním menu vlevo dole pod **Quit** hledej nápis **Multiplayer Fix**. Stav **Active** potvrzuje úspěšné spuštění modu. **Custom** znamená, že jsou některé funkce vypnuté. Při **Check logs** otevři logy.

Pokud máš pouze zdrojové soubory z GitHubu, instalační soubor si můžeš vytvořit podle [návodu na sestavení](#sestavení-ze-zdrojových-souborů).

## Když se kamarád pořád nemůže připojit

| Problém | Co zkusit |
| --- | --- |
| Načítání stojí na NPCBehaviors, NPCInventories nebo StorageEntity | Na kopii světa dokonči rozpracovaný nový recept a zkus připojení znovu. Pak samostatně vyzkoušej prázdné sušáky. Nemaž zaměstnance ani soubory světa. |
| Postava se hýbe za načítací obrazovkou | V logu hráče vyhledej SCREEN a STAGE. Samotný pohyb nepotvrzuje dokončení synchronizace inventářů a světa. |
| Authentication failed | Zkontrolujte přihlášení do Steamu a verzi hry na obou počítačích. Ukončete předchozí spojení a použijte novou pozvánku. |
| Host left the game | Porovnejte CONNECTION_END, SEND_QUEUE a TIMEOUT na obou počítačích. Důležité je, co se stalo jako první. |
| V menu chybí indikátor | Zkontroluj ShowMenuStatus, verzi hry a aktuální log MelonLoaderu. |

## Jak číst logy

V instalátoru klikni na **Open logs**. Funguje to i při spuštěné hře. V adresáři `%LOCALAPPDATA%\ScheduleI-MultiplayerFix\Logs` najdeš aktuální `Latest.log` a až čtyři starší záznamy `Previous-1.log` až `Previous-4.log`. Každý má limit přibližně 2 MiB. Zkontroluj datum. Pokud se mod vůbec nespustil, podívej se do `MelonLoader\Latest.log` ve složce hry.

| Značka | Význam |
| --- | --- |
| BUILD, CONFIG, INFO, LIMIT | Verze hry, nastavení, připojené funkce a upravený limit velikosti zpráv. |
| TRANSPORT, CONNECTION_END | Vznik spojení, ověřené změny limitů nebo kód ukončení od Steamu, pokud je dostupný. |
| SEND_QUEUE, MESSAGE_SIZE | První značí plnou odesílací frontu, druhá příliš velkou jednotlivou zprávu. |
| STAGE, WAIT | Fáze načítání. WAIT se objeví po 20 sekundách bez změny fáze. Načítání může dál probíhat. |
| SCREEN | Na co se po synchronizaci ještě čeká nebo kdy mod požádal hru o zavření načítací obrazovky. |
| AUTH_FAILED, DUPLICATE_AUTH | Hra zamítla ověření nebo se objevila odpovídající chyba Steamu. |
| TIMEOUT, HOST_LOST | Vypršel čas nebo hra ohlásila ztrátu spojení s hostitelem. Důvod může být na obou stranách. |
| EXCEPTION, CONTEXT | Výjimka ve hře, stav připojování a případně rozpoznaná část hry. Výjimka může s připojením nesouviset. |
| WARN, END | Upozornění, náhradní postup, konec fáze nebo odpojení. Odeslání dat hostitelem nepotvrzuje jejich přijetí. |

Mod vyhledává známé anglické chyby v nových řádcích místního `Player.log`. Do vlastního logu zapisuje předem připravené zprávy, místní čas, fáze a dočasná čísla hráčů. Nekopíruje chat, Steam ID, přihlašovací údaje ani data světa. Logy nikam automaticky neposílá.

Při hlášení chyby uveď verze hry a modu na obou počítačích, ostatní mody, kdo má opravu nainstalovanou, kdy se hráč připojoval a jestli funguje nový svět. Připiš poslední fázi a první chybu z obou logů včetně času. Sdílej jen zkontrolované úryvky. Původní logy hry a MelonLoaderu mohou obsahovat osobní údaje.

## Nastavení

Při zavřené hře otevři ve složce hry `UserData\MelonPreferences.cfg`. V sekci `[ScheduleIMultiplayerFix]` mají všechny volby ve výchozím stavu hodnotu `true`. Jednotlivou funkci vypneš změnou na `false`.

| Volba | Funkce |
| --- | --- |
| LimitSteamMessages | Pokud limit jedné zprávy překračuje 512 KiB, sníží ho na 511 KiB. Rozdělení zpráv řeší FishNet. |
| IncreaseSteamQueue | U daného spojení zvýší menší kladný limit odesílací fronty na 2 MiB. I tak se může zaplnit. |
| ExtendSteamTimeout | Kratší kladný časový limit navázaného spojení prodlouží na 30 sekund. Skutečné odpojení se může projevit později. |
| ClientProgressGrace | Pokud se během posledních 10 sekund změnila úloha synchronizace, počká nejvýše 30 sekund od prvního vypršení limitu. |
| ExperimentalRackOrder | Pozdrží data sušáků do odeslání definic produktů, nejdéle 15 sekund nebo do ukončení synchronizace hostitelem. |
| OrderMixingStations | Zařadí aktualizace míchaček do stejné fronty jako sušáky. Vynechá mezitím ukončené nebo nahrazené operace. |
| CloseStaleLoadingScreen | Po dokončení synchronizace čeká na pět sekund stabilní připravenosti světa a postavy. Potom může požádat hru o zavření obrazovky mimo tutoriál. Po 90 sekundách kontrolu ukončí. |
| CloseStaleSessions | Při odpojení zkusí ukončit zbývající relaci Steamu, pokud ji hra už s nikým nespojuje a mod nezaznamenal její ukončení. Výsledky ověření nemění. |
| ShowMenuStatus | Zobrazí v hlavním menu stav modu. |

Řazení aktualizací stanic a zavírání načítací obrazovky jsou experimentální. Před uložením porovnejte inventáře, sklady, sušáky a míchačky na obou počítačích. Problémy s doručením pozvánky před navázáním spojení mod neřeší.

## Odinstalace

Zavři hru, znovu spusť instalátor a klikni na **Remove mod**. Instalátor přesune knihovnu do zálohy mimo složku `Mods`. Pokud sám nainstaloval MelonLoader a složky `Mods`, `Plugins` a `UserLibs` jsou prázdné, vypne ho přejmenováním jeho ověřené spouštěcí knihovny. Ostatní instalace loaderu ponechá. Zálohy, logy, nastavení a podpůrné soubory zůstanou na disku.

## Sestavení ze zdrojových souborů

Použij .NET 8 SDK. Pro sestavení samotného modu nepotřebuješ soubory hry. Vytvoření instalátoru vyžaduje Windows x64 a kompilátor .NET Framework. V kořenové složce projektu spusť v PowerShellu následující příkazy.

```powershell
dotnet build src/MultiplayerFix.csproj -c Release
dotnet run --project tests/Tests.csproj -c Release
New-Item -ItemType Directory -Force build | Out-Null
./installer/build.ps1 -Cache "$PWD/build" -Destination "$PWD/build/ScheduleI-MultiplayerFix-Setup.exe"
```

Výsledný instalátor najdeš ve složce `build`. Skript ověří oba stažené balíčky podle předem uložených kontrolních součtů. Licence a původní oznámení jsou součástí balíčků.
