---
title: Beheer
summary: Voor beheerders en databeheerders — gebruikers en rechten (mensen uitnodigen, rollen, de rechtenmatrix), de installatie bij de eerste start, de instellingenpagina (AI-aanbieder, modellen, daglimieten, prijzen, alleen-schrijven-sleutels, wijzigingslog, verwijderde accounts), het noodaccount, data-updates, onderhoud en taken.
---

## Voor wie {#who}

De beheerpagina's zijn voor mensen met de rol **Beheerder** of **Databeheerder** op de eigen gebruikerslijst van deze installatie — zie
[Gebruikers en rechten](#users). De rol komt van die lijst, niet uit de inlogdienst. Een databeheerder ziet de kaarten **Brondata** en
**Database** en verder niets; een beheerder ziet alles. Een **Gebruiker** heeft geen beheerpagina's. Voor verkennen zijn ze nooit
nodig. Open ze met **Beheer** in het accountmenu.

Elke wijziging wordt vastgelegd in het [wijzigingslog](#change-log), met wie hem deed en wanneer; waarden van sleutels worden nooit getoond.

## Gebruikers en rechten {#users}

**Gebruikers en rechten** toont iedereen die deze installatie mag gebruiken, met **status** en **rol**. Kunnen inloggen is niet genoeg:
alleen wie een *actieve* regel op deze lijst heeft, komt binnen. Alle anderen zien de pagina
[Geen toegang](/help/account#no-access). Alleen een beheerder kan dit scherm openen.

![Gebruikers en rechten: het formulier om iemand uit te nodigen, en de lijst met van iedereen de status, de rol en het inlogaccount](shot:users-and-rights)

### Rollen en wat ze mogen {#rights-matrix}

Het scherm toont deze tabel; je kunt hem niet wijzigen.

| | Gebruiker | Databeheerder | Beheerder |
|---|:-:|:-:|:-:|
| Sonstellation gebruiken: verkennen, eigen kaarten, notities, links, AI-sleutel, eigen gegevens | ja | ja | ja |
| Brondata: controleren op nieuwe data, nu bijwerken, datataken zien en annuleren | – | ja | ja |
| Database: de kaart zien, onderhoud nu uitvoeren | – | ja | ja |
| Gebruikers en rechten | – | – | ja |
| Instellingen en sleutels voor externe diensten | – | – | ja |
| Wijzigingslog | – | – | ja |
| Verwijderde accounts | – | – | ja |

### Iemand uitnodigen {#inviting}

1. Vul het **e-mailadres** van de persoon in, kies een **rol** en nodig uit.
2. Het scherm toont een **tijdelijk wachtwoord — één keer**. Kopieer het nu: het wordt nergens bewaard en kan niet opnieuw worden
   getoond.
3. Geef de persoon **zelf** het adres van je Sonstellation en het tijdelijke wachtwoord — persoonlijk, telefonisch of via een kanaal
   dat jullie allebei vertrouwen. Sonstellation verstuurt geen e-mail.
4. De persoon logt in met het e-mailadres en het tijdelijke wachtwoord. De inlogdienst vraagt meteen om een eigen wachtwoord; pas dan
   is de persoon binnen. De regel gaat van **Uitgenodigd** naar **Actief**.

De worker maakt het inlogaccount aan, meestal binnen seconden. Tot die tijd meldt de regel dat het account wordt aangemaakt. Draaide
de worker langer dan een uur niet, dan is het tijdelijke wachtwoord weggegooid en meldt de regel dat het account is mislukt: vraag een
**nieuw tijdelijk wachtwoord** en geef dat door. Dezelfde knop helpt als het wachtwoord kwijtraakte voordat de persoon het gebruikte.

- *Staat al op de lijst*: dat adres heeft al een regel; wijzig de rol daarvan.
- *Er bestaat een account met dit adres dat deze installatie niet heeft aangemaakt* (`account_not_verified`): de inlogdienst heeft al
  een account met dat adres waarvan het adres nooit is geverifieerd. Sonstellation blijft ervan af. Verwijder de uitnodiging en zoek het
  account eerst uit in de inlogdienst.
- Heeft de inlogdienst al een **geverifieerd** account met dat adres — bijvoorbeeld van iemand die eerder op de lijst stond — dan wordt
  de uitnodiging aan dat account gekoppeld. Het wachtwoord verandert niet en er geldt geen tijdelijk wachtwoord: de persoon logt in met
  het wachtwoord dat hij al heeft.
- Een regel **zonder adres** is iemand die Sonstellation al gebruikte voordat dit scherm bestond. Toen de gebruikerslijst kwam, is
  iedereen met een account er één keer op gezet, als actieve **Gebruiker**, zodat niemand werd buitengesloten. Van die persoon is nooit
  iets anders bewaard dan de identificatie van de inlogdienst. Draait Sonstellation zijn eigen inlogdienst (Keycloak), dan zoekt de
  worker het adres daar op, kort nadat hij start en daarna elk uur, en toont de regel het. Een regel blijft *adres onbekend* als de
  inlogdienst dat account niet meer heeft of er geen adres bij bewaart, als de worker niet draait, of als de installatie inlogt via
  Microsoft Entra External ID. Je kunt de rol wijzigen en zo'n regel uitschakelen of verwijderen, net als elke andere; wie daarna voor
  het eerst inlogt, heeft een uitnodiging nodig.
- Nodig je het adres uit van iemand die zonder adres op de lijst staat, dan verdwijnt de uitnodiging weer zodra de worker ziet dat het
  dezelfde persoon is: de eigen regel van die persoon toont dan het adres en houdt de rol en status die hij had; het account en het
  wachtwoord blijven ongemoeid. Het tijdelijke wachtwoord dat bij die uitnodiging werd getoond, werkt nooit. Wijzig de rol op de eigen
  regel van die persoon.

Hier kun je **geen wachtwoord opnieuw instellen** voor iemand die al actief is. Wie zijn wachtwoord vergat, wordt geholpen in de eigen
console van de inlogdienst (Keycloak: **Users** → het account → **Credentials**).

### Rol wijzigen, uitschakelen, verwijderen {#managing}

- **Rol**: kies een andere rol voor een regel. Hij geldt vanaf de volgende handeling van de persoon.
- **Uitschakelen**: de persoon houdt zijn regel, kaarten en notities, maar heeft geen toegang en ziet *Geen toegang*. **Inschakelen**
  geeft de toegang terug. Een uitnodiging kun je niet uitschakelen — verwijder hem.
- **Verwijderen**: de regel is weg en de persoon heeft geen toegang. Het inlogaccount en de eigen kaarten en notities worden **niet**
  verwijderd; nodig je hetzelfde adres later opnieuw uit, dan vindt de persoon ze terug.

Twee regels beschermen de installatie, en het scherm weigert wat ertegen ingaat:

- **Niemand wijzigt zijn eigen rol of status.** Vraag een andere beheerder.
- **De laatste actieve beheerder blijft**: die kan niet worden verwijderd, uitgeschakeld of een andere rol krijgen, en kan zijn eigen
  account niet verwijderen. Maak eerst iemand anders beheerder. Een beheerder die is uitgenodigd maar nog nooit inlogde, telt niet mee.

Elke uitnodiging, rolwijziging, uitschakeling, inschakeling, verwijdering, eerste keer inloggen en elk nieuw tijdelijk wachtwoord staat
in het [wijzigingslog](#change-log) — ook de accounts die op de lijst zijn gezet toen die kwam, en de beheerder die de setup erop zette. Het log noemt de regel met een id, nooit met het e-mailadres, en toont nooit een wachtwoord.

Kan geen enkele beheerder meer binnenkomen, dan is het [noodaccount](#break-glass) de weg terug.

## Inloggen {#signing-in}

Zonder sessie brengt de instellingenpagina je naar het inlogscherm, zoals elke pagina. Na het inloggen toont de pagina **Ingelogd als …**
en een knop **Uitloggen**. Verloopt je sessie terwijl je bezig bent, dan meldt opslaan *Je sessie is verlopen. Log opnieuw in.*

## AI-instellingen {#ai-settings}

![Het instellingenscherm: aanbieder, modellen, de daglimieten per gebruiker en de prijzen](shot:admin-settings)

**De installatie heeft geen eigen AI-sleutel en geen eigen AI-budget.** Elke gebruiker voert zijn eigen sleutel in onder
[AI en je sleutel](/help/ai#key) en stelt zijn eigen maandlimiet in; een sleutel wordt alleen gebruikt voor de verhalen en vragen van wie
hem invoerde — nooit voor een andere gebruiker, voor jou of voor een achtergrondtaak. Jij kiest voor welke AI-dienst die sleutels zijn.

| Veld | Wat het doet |
|---|---|
| **Aanbieder** | **Anthropic**, of **OpenAI-compatibel** voor Ollama, Azure OpenAI of een andere compatibele dienst. |
| **Model voor vertellingen** | Het model dat het verhaal van een route vertelt. |
| **Model voor vragen** | Het model dat een vraag omzet in een zoekopdracht. |
| **Adres van de OpenAI-compatibele dienst** | Alleen voor die aanbieder: een https-adres (http alleen op deze computer). De eigen sleutel van elke gebruiker gaat naar dit adres. |
| **Vertellingen per gebruiker per dag** | Het aantal nieuwe verhalen per persoon per dag. |
| **Vragen per gebruiker per dag** | Het aantal vragen per persoon per dag. |

**Wijzig je de aanbieder of het adres, dan wordt de sleutel van elke gebruiker onbruikbaar**: een sleutel hoort bij de dienst waarvoor
hij is ingevoerd (regel `own-ai-key-v1`) en wordt nooit naar een andere gestuurd. Het opslaan meldt dit; elke gebruiker ziet daarna *Je
sleutel is ingevoerd voor een andere AI-dienst* en moet opnieuw een sleutel invoeren. Vertel het je gebruikers voordat je dit wijzigt.

Er valt hier geen overeenkomst meer te bevestigen: de sleutel van elke gebruiker valt onder de voorwaarden van het eigen account van die
gebruiker bij de AI-dienst, en notities worden alleen met toestemming en met de eigen sleutel verstuurd
([AI en je sleutel](/help/ai#provider)).

De standaardwaarden zijn 50 verhalen en 20 vragen per persoon per dag. **Instellingen opslaan** slaat op;
*Er is niets gewijzigd* betekent dat de waarden gelijk waren. Heeft iemand anders intussen opgeslagen, dan toont het formulier diens waarden:
breng je wijziging opnieuw aan.

## Prijzen {#prices}

**Prijzen (euro per miljoen tokens)** toont elk model met de prijs voor **Invoer** en **Uitvoer**. De geschatte kosten en de maandlimiet van elke gebruiker worden met deze prijzen
berekend, en **een model zonder prijs wordt nooit aangeroepen**. Er staan twee lege rijen klaar voor nieuwe modellen; maak een rij leeg om
hem te verwijderen. Maximaal 20 modellen, elk één keer; prijzen van 0 tot 1.000 met maximaal vier decimalen.

## Sleutels voor externe diensten {#keys}

Sleutels worden versleuteld opgeslagen en zijn **nooit meer terug te lezen**. Elke rij toont **Ingesteld** of **Niet ingesteld**, de
laatste tekens (*eindigt op …*) en wie hem wanneer heeft ingesteld.

- Plak een sleutel in **Nieuwe sleutel voor …** en druk op **Sleutel opslaan**. Laat je het veld leeg, dan blijft de opgeslagen sleutel.
- **Sleutel verwijderen** verwijdert hem.
- Diensten: Spotify, YouTube, Discogs en Last.fm, bewaard voor latere functies: nog niets gebruikt deze sleutels.
- Een **AI-sleutel** staat hier niet. Wie verhalen of vragen wil, voert zijn eigen sleutel in; je kunt er geen invoeren voor iemand anders
  of voor iedereen.

Geheimen van de infrastructuur (database, inlogdienst) vul je hier niet in: die staan in de omgeving van de server.

## Wijzigingslog {#change-log}

**Wijzigingslog** toont elke wijziging met **Wanneer** (in UTC), **Wie**, **Wat** en de **Wijziging** van oude naar nieuwe waarde.
Wijzigingen van sleutels tonen *waarde niet getoond*; een afgehandeld verwijderd account toont *Inlogaccount verwijderd* zonder de persoon
te noemen.

## Verwijderde accounts {#deleted-accounts}

Verwijdert iemand zijn account, dan zijn de gegevens in Sonstellation meteen weg, maar de inlog in Keycloak blijft: Sonstellation heeft geen
rechten in Keycloak. **Verwijderde accounts om in Keycloak weg te halen** toont ze met id en datum.

1. Open in Keycloak **Users** en zoek op het getoonde id.
2. Verwijder die gebruiker.
3. Druk hier daarna op **Verwijderd in Keycloak**.

Dat verwijdert ook een leeg account dat de persoon intussen opnieuw kan zijn begonnen. *Niets te doen* betekent dat de lijst leeg is.

## Installatie {#setup}

De eerste keer dat Sonstellation start, leidt elke pagina naar het installatiescherm. Het downloadt en importeert de muziekdata, legt uit
hoe AI-sleutels werken (er valt er geen in te vullen) en maakt je beheerdersaccount aan. Als je op **Installatie afronden** drukt, verdwijnt het scherm voorgoed.

![Het installatiescherm: zeven stappen, van het welkom tot Afronden](shot:setup-welcome)

**Opdrachten in deze gids.** `docker compose …` staat overal voor `docker compose -f infra/docker-compose.yml --env-file .env …`,
uitgevoerd in de map van de repository; zonder die twee opties vindt Docker de installatie niet.

**Alleen op de computer waarop Sonstellation draait.** Open daar `http://localhost:3000`, rechtstreeks in een browser. Het
installatiescherm toont zich alleen zolang het webadres uitsluitend op deze computer is gepubliceerd
(`SONSTELLATION_BIND_ADDRESS=127.0.0.1` in `.env`, de standaard), er geen reverse proxy is opgegeven
(`SONSTELLATION_TRUSTED_PROXY_HOPS=0`) en het verzoek rechtstreeks van je browser komt onder de naam `localhost`. Waarom: zolang er geen
beheerder is, kan wie het scherm bereikt zichzelf beheerder maken, en achter Docker, een proxy of een tunnel ziet elke bezoeker er
hetzelfde uit als jij. Dus:

- vanaf een andere computer zie je *De installatie loopt* en verder niets;
- met elk ander bind-adres zie je *Installeren kan alleen op deze computer* — op elke computer, ook de jouwe. Zet het adres terug op
  `127.0.0.1`, voer `docker compose up -d` opnieuw uit en rond eerst de installatie af;
- met een opgegeven reverse proxy zie je *De installatie is gesloten achter een reverse proxy*; zet
  `SONSTELLATION_TRUSTED_PROXY_HOPS=0` totdat de installatie is afgerond;
- via een proxy, een tunnel of een CDN zie je *Installeren kan niet via een proxy of tunnel*, ook als die op deze computer zelf draait;
- onder een andere naam dan `localhost` (je publieke hostnaam, de naam van de computer) zie je *Open de installatie via localhost*;
- rond de installatie af **voordat** je er een proxy of tunnel voor zet of het bind-adres wijzigt.

Twee dingen kan de installatie niet zien; houd de tijd dat ze openstaat daarom kort: een proxy of tunnel op deze computer die geen
enkele doorstuur-header toevoegt en zich als `localhost` voordoet, en andere programma's of accounts op deze computer — die bereiken
`localhost:3000` net als je browser. Installeer Sonstellation op een computer die je zelf beheert, en start een tunnel pas daarna.

Terwijl de server opstart, zijn database bijwerkt of niet draait, zegt elke pagina *Sonstellation start op* en probeert ze het vanzelf
opnieuw.

De stappen:

| Stap | Wat er gebeurt |
|---|---|
| **Welkom** | Wat de installatie gaat doen. |
| **Schijfruimte** | De worker meet hoe groot de nieuwste releases van de bronnen zijn en hoeveel ruimte er vrij is. **Opnieuw meten** herhaalt dat. |
| **Bronnen** | Kies wat je importeert. MusicBrainz is verplicht. Wikimedia (invloeden, korte beschrijvingen) vraagt om je contact: een e-mailadres of een https-adres, dat Wikimedia bij elk verzoek vereist. Discogs voegt credits toe. Onder de lijst lees je hoeveel ruimte de selectie nodig heeft en of dat past. |
| **Import** | De worker downloadt en importeert de bronnen een voor een en ruimt daarna de database op. Je ziet elke taak met voortgang, snelheid en resterende tijd, en de laatste logregels. Met de volledige databases duurt dit uren; je kunt de pagina sluiten, en intussen verdergaan met de volgende stappen. |
| **AI-sleutels** | Hier valt niets in te vullen: de installatie bewaart geen AI-sleutel. De stap legt uit dat elke gebruiker na het inloggen zijn eigen sleutel invoert, en dat een gebruiker zonder sleutel geen nieuw routeverhaal krijgt en geen vraag in gewone taal kan stellen; al het andere werkt. |
| **Beheerder** | Je e-mailadres en een wachtwoord van minstens 12 tekens. De worker maakt het account aan in de inlogdienst (Keycloak), zet je als Beheerder op de [gebruikerslijst](#users) en geeft daarna het eigen recht van de installatie om accounts aan te maken op. Het wachtwoord wacht versleuteld op de worker, hooguit een uur. |
| **Afronden** | **Installatie afronden** werkt zodra MusicBrainz is geïmporteerd en de beheerder bestaat. De stap toont wat eerst nodig is en, onder *Gaat op de achtergrond verder*, wat nog loopt, elk met de voortgang. Daarna: **Inloggen als beheerder**. |

![De importstap: een regel per taak met de voortgang, en de laatste logregels](shot:setup-import)

**Je kunt afronden terwijl Wikimedia en Discogs nog worden geïmporteerd.** Die twee, en het databaseonderhoud waarmee de import
eindigt, gaan na **Installatie afronden** gewoon door; er wordt niets geannuleerd. Tot ze klaar zijn:

- Sonstellation is te gebruiken, en iedereen die is ingelogd ziet een smalle melding: *Er worden nog gegevens toegevoegd: teksten van Wikimedia en
  credits van Discogs. Je kunt al verkennen; artiestpagina’s en routes worden rijker zodra het klaar is.* De melding noemt wat er wordt
  toegevoegd en verder niets, verdwijnt vanzelf als de imports klaar zijn, en is voor de browsersessie te sluiten. Als beheerder krijg je
  ook de link **Bekijk de voortgang**.
- De voortgang staat op de kaart [Brondata](#data-updates), met dezelfde stappen en balken als het installatiescherm. Het installatiescherm
  zelf is weg.
- **Nu bijwerken** en de dagelijkse controle op nieuwe data wachten tot de import is afgelopen.
- Artiesten hebben nog geen biografie of invloeden (Wikimedia) en geen credits (Discogs), dus sommige routes zijn langer of ontbreken.
  De tab **Over** zegt *de teksten van Wikimedia worden nog toegevoegd* in plaats van *nog geen biografie beschikbaar*.

Mislukt een van de twee daarna, dan verdwijnt de melding en toont de kaart **Brondata** de mislukte taak met de reden; **Nu bijwerken**
start hem opnieuw. Een download of import van MusicBrainz die wacht, loopt of mislukt is, houdt de installatie altijd open: zonder de
catalogus valt er niets te verkennen.

Als een stap mislukt, zegt het scherm waarom en wat je kunt doen. De gebruikelijke gevallen:

- *Niet genoeg ruimte*: maak schijfruimte vrij en kies dan **Opnieuw meten**. Bij Docker Desktop gaan de getallen over Dockers eigen
  virtuele schijf: verhoog onder **Settings → Resources → Advanced** (het tabblad heet *Resources* of *VM resources*) de **Disk usage
  limit** en houd die onder de vrije ruimte van de schijf waarop het schijfbestand staat (macOS, Linux en Windows met Hyper-V). Met de
  WSL 2-backend, de standaard op Windows, is er geen grens om te verhogen: de virtuele schijf groeit mee, dus de schijf waarop hij
  staat moet de ruimte hebben.
- *De import is gestopt: de bron was niet bereikbaar*: controleer de internetverbinding en kies dan **Bronnen kiezen en opnieuw
  proberen**; bestanden die al gedownload en gecontroleerd zijn, worden niet opnieuw opgehaald.
- *Er bestaat al een account met dit e-mailadres*: kies een ander e-mailadres; de installatie neemt nooit een account over dat ze niet zelf
  heeft aangemaakt.
- *Het verzoek heeft meer dan een uur op de worker gewacht*: de worker draaide niet, dus het wachtwoord is weggegooid. Controleer de
  worker (`docker compose ps`) en vul het account opnieuw in.
- *De inlogdienst was niet bereikbaar*: Keycloak was uit of traag. Bestaat het account eenmaal, dan wordt er nooit meer om gevraagd:
  opnieuw op **Account aanmaken** drukken na zo'n fout rondt de stap af zonder een tweede account te maken.

De installatie, het verzoek om de eerste beheerder en het afronden staan in het [wijzigingslog](#change-log), onder de naam *setup*; het
adres van de beheerder staat er niet in. Na **Installatie afronden** controleert de worker bij elke start dat de eigen toegang van de
installatie tot Keycloak weg is; lukt dat niet, dan staat in het log van de worker wat je met de hand moet weghalen (de
*realm-management*-rollen van de client `sonstellation-setup`).

Een installatie die al geïmporteerde data had voordat dit scherm bestond, geldt als geïnstalleerd: die toont het scherm nooit, en in het
wijzigingslog staat *Bestaande installatie overgenomen*. Bronnen die je hebt weggelaten, kun je later toevoegen onder
[Data-updates](#data-updates).

## Het noodaccount {#break-glass}

De noodbeheerder is er voor het moment dat geen enkele beheerder binnen kan komen: de enige beheerder is het wachtwoord kwijt, het
account is verwijderd, of een installatie van vóór de [gebruikerslijst](#users) heeft nog niemand met de rol Beheerder. Het is het
account `e2e-admin@example.invalid` met de rol *sonstellation-admin* in de inlogdienst — het enige account waarvan de rechten niet van
de gebruikerslijst komen: het telt als Beheerder, wat de lijst ook zegt. Het wachtwoord is `E2E_ADMIN_PASSWORD` in het `.env`-bestand
van de server, nooit in de app of de documentatie.

Een nieuwe installatie heeft dit account **niet** totdat je erom vraagt. Op de computer waarop Sonstellation draait, in de map van de
repository:

- Windows: `pwsh -File infra/setup/break-glass.ps1`
- Linux en macOS: `bash infra/setup/break-glass.sh`

Het script maakt het account aan, of zet wachtwoord en rol opnieuw als het al bestaat, via de eigen beheerder van Keycloak uit `.env`. De
stack moet draaien; het script toont geen geheimen. Daarna:

1. Log in bij Sonstellation met `e2e-admin@example.invalid` en het wachtwoord uit `.env`.
2. Open [Gebruikers en rechten](#users) en geef de juiste persoon de rol **Beheerder**, of nodig een nieuwe beheerder uit. Geef
   niemand de rol *sonstellation-admin* in Keycloak: die is alleen voor dit account.
3. Een vergeten wachtwoord herstel je in de Keycloak-console (`http://localhost:8081`, log in met `KEYCLOAK_ADMIN` en
   `KEYCLOAK_ADMIN_PASSWORD` uit `.env`): **Users** → het account → **Credentials**.
4. Controleer dat de nieuwe beheerder kan inloggen en **Gebruikers en rechten** kan openen. Zet het noodaccount daarna weer uit:
   **Users** → `e2e-admin@example.invalid` → **Enabled** uit.

Het installatiescherm kun je hiervoor niet gebruiken: na het afronden is het voorgoed verdwenen.

## Data-updates {#data-updates}

![De kaart Brondata: per bron wat er geïnstalleerd en wat er gepubliceerd is, de dagelijkse controle en Nu bijwerken](shot:admin-source-data)

Voor beheerders en databeheerders. Sonstellation is gebouwd uit de openbare dumps van MusicBrainz (twee keer per week), Discogs (maandelijks) en teksten die van Wikimedia
worden opgehaald. De kaart **Brondata** toont per bron wat er **Geïnstalleerd** is en wat er **Gepubliceerd** is, met de downloadgrootte.

- **Nieuwe data beschikbaar** — er is een nieuwere uitgave gepubliceerd (voor Wikimedia: de teksten zijn meer dan 30 dagen geleden
  opgehaald).
- **Actueel**, **Niet geïnstalleerd**, **Nog niet gecontroleerd** — wat er staat.
- *De laatste controle mislukte (…)* — de bron was niet bereikbaar (`source_unavailable`) of het antwoord was niet te lezen
  (`check_failed`); de nieuwste uitgave van daarvoor blijft op de kaart staan. De andere bronnen worden wel gecontroleerd.

**De dagelijkse controle.** Eén keer per dag vraagt de worker elke bron naar zijn nieuwste uitgave (de eerste keer direct na de
installatie). Er wordt niets gedownload. **Nu controleren** vraagt het meteen; de kaart toont de **Laatste controle** en ongeveer wanneer
de **volgende controle** is. *Volgende controle zodra de worker draait* betekent dat er een controle openstaat en de worker er nog niet aan
toe is gekomen: kijk of de worker draait.

**Bijwerken.** Vink de bronnen aan die je wilt bijwerken; standaard die met nieuwe data. De kaart zegt hoeveel er gedownload wordt en
hoeveel vrije schijfruimte het bijwerken nodig heeft, tegenover wat de worker heeft gemeten. **Nu bijwerken…** vraagt om bevestiging met de
downloadgrootte en hoe lang dezelfde update de vorige keer duurde. Daarna downloadt en importeert de worker en voert hij
[onderhoud](#maintenance) uit; de stappen en hun voortgang staan op de kaart.

- Sonstellation **blijft bruikbaar** tijdens het bijwerken: de import vervangt de data ter plekke, en bezoekers zien de oude data tot hij
  klaar is.
- Er loopt maar één reeks taken tegelijk: de knoppen wachten zolang er een loopt.
- *Niet genoeg ruimte* — maak ruimte vrij op de getoonde schijf en probeer het opnieuw.

**Als een import wordt geweigerd.** Een import die in één keer meer dan 5 % van de artiesten of verbindingen zou verwijderen, stopt
(*verwijderbeveiliging*) en er verandert niets. Controleer de uitgave (meestal is de dump kapot of afgebroken). Alleen na zo'n weigering
biedt de kaart **Sta deze import toe meer te verwijderen dan de verwijderbeveiliging toelaat**, met de uitgave die is geweigerd; aanvinken
komt in het wijzigingslog. De toestemming geldt **alleen voor die uitgave**: is er intussen een nieuwere verschenen, dan downloadt de
update die, beoordeelt de beveiliging haar opnieuw, en kun je een weigering van de nieuwe uitgave daarna op dezelfde manier toestaan.

**Vrije ruimte onder Docker Desktop.** Op Windows en macOS bewaart Docker Desktop zijn data in een virtuele schijf. De vrije ruimte op de
kaart is die van die schijf, niet van het station waar hij op staat: controleer dat station ook. Als de worker een paar minuten niets heeft
gemeld, zegt de kaart dat: start de worker (`docker compose up -d worker`).

## Onderhoud {#maintenance}

![De kaart Database: de grootte, de vrije schijfruimte en het laatste onderhoud](shot:admin-database)

Voor beheerders en databeheerders. Na elke import onderhoudt de worker de database, en de kaart **Database** toont het resultaat:

- **Opschonen en analyseren** van elke catalogustabel, zodat de database de nieuwe data kent en de ruimte van verwijderde rijen hergebruikt.
- **Opnieuw opbouwen** van een index die minstens 30 % groter is geworden dan nodig en minstens 67 MB (64 MiB), zonder bezoekers te blokkeren. Voor
  elke herbouw kijkt de worker naar de vrije ruimte op de schijf van de database: tweemaal de index, de maximale grootte van het
  write-ahead log en een reserve (5 % van de schijf, minstens 2,1 GB, dat is 2 GiB) moeten vrij zijn; zonder ruimte slaat hij de index over en meldt dat.
  Een volle databaseschijf legt de database stil, dus de worker gokt nooit: kent hij de schijf van de database niet
  (`Worker__DatabaseDiskPath` is niet ingesteld), dan bouwt hij niets opnieuw op en zegt de kaart *Geen index opnieuw opgebouwd*.
- **Opruimen** van wat een onderbroken herbouw heeft achtergelaten, aan het begin van elke run en direct na een mislukte herbouw.

**Waarschuwingen op de kaart.** *… is een geldige index met de naam van een kopie van een onderbroken herbouw* — onderhoud heeft hem met
rust gelaten en bouwt hem nooit opnieuw op; bekijk hem met de hand (werk voor een databasebeheerder). *… kon niet opnieuw worden
opgebouwd* — de oude index is nog in gebruik en er is niets verloren; de reden staat in het log van de worker.

Persoonlijke data (kaarten, notities, accounts) en de instellingen raakt het onderhoud nooit aan.

**Onderhoud nu uitvoeren** start het meteen (het wacht zolang er een andere reeks taken loopt). Op de volledige data duurt het minuten;
Sonstellation blijft bruikbaar. De kaart toont de grootte van de database, de vrije schijfruimte en de laatste run met wat die deed.

## Als een taak vastzit {#jobs}

Elke taak zegt in woorden wat hij doet. Een downloadtaak toont *downloaden*, *controleren* of *uitpakken*, met een balk die voor elk
opnieuw begint; een import toont een balk zolang hij de gedownloade bestanden leest. De latere importstappen (*Artiesten en
verbindingen koppelen*, *De wijzigingen wegschrijven*, *De databasestatistieken bijwerken*, *Afronden*) en sommige onderhoudsstappen
zijn één databasebewerking: ze kunnen geen percentage tonen, dus je ziet een bewegende band en *geen percentage voor deze stap*. Dat is
normaal; op de volledige data duurt zo'n stap minuten.

De download van Wikimedia is met opzet traag: één verzoek tegelijk, met een pauze, zoals Wikimedia vraagt. Hij toont drie stappen:
*Wikidata vragen wie wie heeft beïnvloed* (één vraag, een bewegende band), *De Wikipedia-pagina’s van de artiesten opzoeken* en *De
teksten bij Wikipedia ophalen*; de laatste twee hebben een balk die artiesten en pagina’s telt (*7.508 van 15.016 pagina’s*). De
teksten duren ongeveer een half uur.

Een taak die lange tijd geen voortgang maakt — de balk of de gelezen hoeveelheid beweegt niet, of een stap zonder percentage blijft
veel langer staan dan de tijden in de installatiehandleiding — betekent meestal dat de worker hangt. Herstart hem: `docker compose restart worker`. Zijn taken komen vrij en de worker gaat met elke taak verder vanaf de laatste
afgeronde stap; er gaat niets verloren en niets gebeurt twee keer.
