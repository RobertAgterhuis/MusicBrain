---
title: Architectuur
summary: Hoe Sonstellation is gebouwd — wat het doet, waar de data vandaan komt en naartoe gaat, de onderdelen, de databases, en hoe het data veilig en verhalen waar houdt.
---

## Overzicht {#overview}

Sonstellation is een webapplicatie in twee lagen op één database: een webserver in Next.js die de pagina's rendert en de inlogsessie
bewaart, en een API in .NET die elke regel toepast en met PostgreSQL praat. Een apart importproces haalt de open muziekdata binnen. Inloggen
loopt via Keycloak; AI-aanroepen gaan naar een aanbieder die de beheerder kiest. Alles draait lokaal in Docker Compose.

## Functioneel overzicht {#functional}

{{diagram:functional}}

Alles zit achter inloggen: ingelogde gebruikers verkennen, vinden routes, horen verhalen, stellen vragen en voegen hun eigen laag toe;
beheerders beheren de AI-instellingen, sleutels en verwijderde accounts. Alleen deze help en een per link gedeelde kaart openen zonder
account.

## Datapad {#data-path}

{{diagram:data-path}}

- **Bronnen**: MusicBrainz en Discogs publiceren volledige dumps (CC0); Wikidata en Wikipedia voegen invloeden, links en introducties toe.
- **Ingest**: elke keer dat één bronversie wordt ingelezen, heet een **import**. Die past het licentiebeleid toe (wat waar
  getoond mag worden), koppelt Discogs-artiesten alleen via de eigen links van MusicBrainz, en leidt verbindingen af, zoals gedeelde
  zijprojecten. Twee keer draaien op dezelfde data verandert niets.
- **Catalogus**: het resultaat is de catalogus in PostgreSQL, met een **dataversie** die de imports noemt waaruit hij is opgebouwd.
- **API en web**: elk antwoord noemt zijn dataversie; de webserver rendert de pagina's en je browser tekent de hemel.

## Technisch overzicht {#technical}

{{diagram:technical}}

| Onderdeel | Technologie | Rol |
|---|---|---|
| web | Next.js 16 op Node 26, TypeScript | Pagina's (op de server gerenderd), de backend-for-frontend-routes, de inlogsessie, de three.js-hemel in de browser. |
| api | ASP.NET Core op .NET 11 | Elk endpoint, de regels, budgetten en beleid; OpenAPI-contract gegenereerd uit de code. |
| ingest | .NET | Importeert en leidt de catalogus af; wordt een worker met een takenwachtrij voor installatie en updates. |
| PostgreSQL 19 | Database | De catalogus, verhalen, persoonlijke gegevens en beheer, elk in een eigen schema. |
| Keycloak | Inloggen (OpenID Connect) | Accounts en wachtwoorden. Wie wat mag, bepaalt de eigen gebruikerslijst van Sonstellation, niet Keycloak. |
| OpenTelemetry, Grafana | Observability | Traces, metrics en logs van web en API. |

## Modules {#modules}

De API is een modulaire monoliet in lagen: **Domain** bevat de regels als pure code (elk met een regel-id en tests), **Application**
combineert ze tot use cases achter poorten, **Infrastructure** implementeert de poorten (PostgreSQL, AI-aanbieders, versleuteling), en
**Api** stelt de endpoints beschikbaar. Architectuurtests voorkomen dat een laag om een andere heen grijpt, en houden de persoonlijke en de
catalogusadapters uit elkaar.

## Databases {#databases}

| Schema | Bevat |
|---|---|
| `catalog` | Artiesten, verbindingen, releases, bronnen en licenties, imports en dataversies. |
| `narration` | Eerder vertelde verhalen, per route en dataversie, zodat ze direct terugkomen. |
| `personal` | Accounts, sporen, kaarten, notities en hun geschiedenis, eigen links, tags, favorieten en AI-toestemming. |
| `admin` | Instellingen, versleutelde sleutels, het wijzigingslog, AI-gebruik en de wachtrij van verwijderde accounts. |

## Beveiliging {#security}

- **Je gegevens blijven van jou**: het schema `personal` gebruikt afgedwongen beveiliging op rijniveau. De API komt er alleen bij binnen
  een werkeenheid die de ingelogde eigenaar noemt en overschakelt naar een rol die die regels niet kan omzeilen (`owner-access-v1`). Een
  deellink opent één kaart alleen-lezen.
- **Inloggen**: de webserver bewaart de sessie in een versleutelde cookie; de API accepteert alleen tokens van de inlogdienst en zoekt
  bij elk verzoek de aanvrager op de eigen gebruikerslijst van de installatie: geen actieve regel, geen toegang, en elke functie vraagt
  een recht van de rol van de aanvrager ([Gebruikers en rechten](/help/administration#rights-matrix)). De API heeft geen rechten in de
  inlogdienst; de worker maakt de accounts van uitgenodigde mensen aan.
- **Alleen-schrijven-geheimen**: sleutels die op de instellingenpagina worden ingevuld, worden versleuteld en nooit teruggegeven; geheimen
  van de infrastructuur staan in de omgeving van de server, nooit in de code of de database.
- **Veilige pagina's**: een strikt content security policy, links naar andere websites in een eigen tabblad zonder toegang tot deze pagina,
  rate limits per bezoeker, en gecontroleerde adressen voor elke externe link en elk AI-endpoint.

## Hoe AI bij de feiten blijft {#ai-grounding}

- Het model krijgt alleen een bundel feiten met bronnen volgens een toegestane lijst; bij vragen alleen de vraag.
- Elk deel van een verhaal moet zijn bewijs noemen; een deel dat geen echte stap noemt, of links, opmaak of ononderbouwde jaartallen bevat,
  valt weg.
- Een vraag wordt een zoekopdracht die tegen een vast schema en vaste regels wordt gecontroleerd voordat hij draait; het antwoord komt uit de
  catalogus.
- Elke modelaanroep draait op de eigen sleutel van de vrager: de sleutel wordt gelezen binnen de eigen databasesessie van die gebruiker,
  waarin de rij van een andere gebruiker niet zichtbaar is, en ontsleuteld met een doel dat aan die gebruiker is gebonden. Er is geen
  sleutel van de installatie om op terug te vallen.
- Een grootboek reserveert de kosten vóór elke aanroep en verrekent ze erna, zodat de maandlimiet van elke gebruiker en de daglimieten ook
  onder belasting standhouden.
- Persoonlijke notities komen alleen met toestemming en met de eigen sleutel van de gebruiker in een prompt; zie
  [AI en je sleutel](/help/ai#consent).

## Zelfde vraag, zelfde antwoord {#determinism}

De uitkomsten van Sonstellation volgen benoemde, geversioneerde **regels** — zoals `path-rule-v2`, `time-filter-v1`, `surprise-v1` — die
elke keer op dezelfde manier beslissen. Samen met de **dataversie** betekent dit: dezelfde vraag op dezelfde data geeft hetzelfde antwoord,
dezelfde indeling van de hemel en dezelfde route, zodat een gedeelde link laat zien wat jij zag. Verandert een regel, dan verandert ook zijn
versienummer.
