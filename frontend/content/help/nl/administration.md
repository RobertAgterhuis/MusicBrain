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

> **Komt in deze versie.** Het controleren op nieuwe data van MusicBrainz, Discogs en Wikimedia en de knop **Nu bijwerken** worden gebouwd.
> De handleiding volgt hier.

## Onderhoud {#maintenance}

> **Komt in deze versie.** De kaart voor databaseonderhoud — grootte, vrije schijfruimte, laatste run en **Onderhoud nu uitvoeren** — wordt
> gebouwd. De handleiding volgt hier.
