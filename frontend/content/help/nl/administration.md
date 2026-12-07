---
title: Beheer
summary: De instellingenpagina voor beheerders — AI-aanbieder, modellen, budget en limieten, prijzen, alleen-schrijven-sleutels, het wijzigingslog en verwijderde accounts — en het noodaccount.
---

## Voor wie {#who}

De instellingenpagina is voor mensen met de rol **beheerder** in de inlogdienst (Keycloak). Anderen zien *Geen toegang*. Voor verkennen
is hij nooit nodig. Open hem met **Beheer** in het accountmenu.

Elke wijziging wordt vastgelegd in het [wijzigingslog](#change-log), met wie hem deed en wanneer; waarden van sleutels worden nooit getoond.

## Inloggen {#signing-in}

Ben je uitgelogd, dan toont de instellingenpagina **Log in om Sonstellation te beheren**. Na het inloggen toont de pagina **Ingelogd als …**
en een knop **Uitloggen**. Verloopt je sessie terwijl je bezig bent, dan meldt opslaan *Je sessie is verlopen. Log opnieuw in.*

## AI-instellingen {#ai-settings}

| Veld | Wat het doet |
|---|---|
| **Aanbieder** | **Anthropic**, of **OpenAI-compatibel** voor Ollama, Azure OpenAI of een andere compatibele dienst. |
| **Model voor vertellingen** | Het model dat het verhaal van een route vertelt. |
| **Model voor vragen** | Het model dat een vraag omzet in een zoekopdracht. |
| **Adres van de OpenAI-compatibele dienst** | Alleen voor die aanbieder: een https-adres (http alleen op deze computer). Wijzig je het, dan wordt de opgeslagen sleutel voor die dienst verwijderd. |
| **AI-budget per maand (€)** | Het plafond voor alle AI-aanroepen in een maand; is het bereikt, dan pauzeren verhalen en vragen. |
| **Vertellingen per gebruiker per dag** | Het aantal verhalen per persoon per dag. |
| **Vragen per gebruiker per dag** | Het aantal vragen per persoon per dag. |
| **Er is een verwerkersovereenkomst met deze aanbieder bevestigd** | Verplicht voordat notities of linklabels van een luisteraar mogen worden verstuurd; zie [AI en je notities](/help/ai#provider). Wijzig je de aanbieder of het adres, dan wordt dit gewist. |

De standaardwaarden zijn een budget van € 25 per maand, 50 verhalen en 20 vragen per persoon per dag. **Instellingen opslaan** slaat op;
*Er is niets gewijzigd* betekent dat de waarden gelijk waren. Heeft iemand anders intussen opgeslagen, dan toont het formulier diens waarden:
breng je wijziging opnieuw aan.

## Prijzen {#prices}

**Prijzen (euro per miljoen tokens)** toont elk model met de prijs voor **Invoer** en **Uitvoer**. Het maandbudget wordt met deze prijzen
berekend, en **een model zonder prijs wordt nooit aangeroepen**. Er staan twee lege rijen klaar voor nieuwe modellen; maak een rij leeg om
hem te verwijderen. Maximaal 20 modellen, elk één keer; prijzen van 0 tot 1.000 met maximaal vier decimalen.

## Sleutels voor externe diensten {#keys}

Sleutels worden versleuteld opgeslagen en zijn **nooit meer terug te lezen**. Elke rij toont **Ingesteld** of **Niet ingesteld**, de
laatste tekens (*eindigt op …*) en wie hem wanneer heeft ingesteld.

- Plak een sleutel in **Nieuwe sleutel voor …** en druk op **Sleutel opslaan**. Laat je het veld leeg, dan blijft de opgeslagen sleutel.
- **Sleutel verwijderen** verwijdert hem.
- Diensten: Anthropic, de OpenAI-compatibele dienst, Spotify, YouTube, Discogs en Last.fm (de laatste voor latere functies).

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

## Het noodaccount {#break-glass}

Het account `e2e-admin` is de noodbeheerder: het bestaat voor tests en voor het moment dat geen andere beheerder kan inloggen. Het
wachtwoord staat alleen in het `.env`-bestand van de server, nooit in de app of de documentatie. Log er zo nodig mee in en herstel daarna
de gewone beheerdersaccounts in Keycloak.

## Installatie {#setup}

> **Komt in deze versie.** Het installatiescherm bij de eerste start — de volledige databases downloaden en importeren met zichtbare
> voortgang, de sleutels voor externe diensten en het eerste beheerdersaccount — wordt gebouwd. De handleiding volgt hier.

## Data-updates {#data-updates}

Sonstellation is gebouwd uit de openbare dumps van MusicBrainz (twee keer per week), Discogs (maandelijks) en teksten die van Wikimedia
worden opgehaald. De kaart **Brondata** toont per bron wat er **Geïnstalleerd** is en wat er **Gepubliceerd** is, met de downloadgrootte.

- **Nieuwe data beschikbaar** — er is een nieuwere uitgave gepubliceerd (voor Wikimedia: de teksten zijn meer dan 30 dagen geleden
  opgehaald).
- **Actueel**, **Niet geïnstalleerd**, **Nog niet gecontroleerd** — wat er staat.
- *De laatste controle mislukte (…)* — de bron was niet bereikbaar (`source_unavailable`) of het antwoord was niet te lezen
  (`check_failed`); de nieuwste uitgave van daarvoor blijft op de kaart staan. De andere bronnen worden wel gecontroleerd.

**De dagelijkse controle.** Eén keer per dag vraagt de worker elke bron naar zijn nieuwste uitgave (de eerste keer direct na de
installatie). Er wordt niets gedownload. **Nu controleren** vraagt het meteen; de kaart toont de **Laatste controle** en ongeveer wanneer
de **volgende controle** is.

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
gemeld, zegt de kaart dat: start de worker (`docker compose --profile worker up -d worker`).

## Onderhoud {#maintenance}

Na elke import onderhoudt de worker de database, en de kaart **Database** toont het resultaat:

- **Opschonen en analyseren** van elke catalogustabel, zodat de database de nieuwe data kent en de ruimte van verwijderde rijen hergebruikt.
- **Opnieuw opbouwen** van een index die minstens 30 % groter is geworden dan nodig en minstens 64 MB, zonder bezoekers te blokkeren. Voor
  elke herbouw kijkt de worker naar de vrije ruimte op de schijf van de database: tweemaal de index, de maximale grootte van het
  write-ahead log en een reserve (5 % van de schijf, minstens 2 GB) moeten vrij zijn; zonder ruimte slaat hij de index over en meldt dat.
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

Een taak die lange tijd geen voortgang maakt — de stap en de voortgangsbalk op de kaart veranderen niet — betekent meestal dat de worker
hangt. Herstart hem: `docker compose restart worker`. Zijn taken komen vrij en de worker gaat met elke taak verder vanaf de laatste
afgeronde stap; er gaat niets verloren en niets gebeurt twee keer.
