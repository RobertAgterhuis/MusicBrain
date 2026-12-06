---
title: Lenzen en filters
summary: Bekijk de omgeving van een artiest door de lens Mensen, Klank of Credits, en beperk de buren op soort relatie, genre, land en periode.
---

## Lenzen {#lenses}

Een lens bepaalt welke soorten verbinding de hemel toont. Kies hem in de kop (op een telefoon: de lensknop).

| Lens | Toont | Handig voor |
|---|---|---|
| **Mensen** | Lid van, zijproject, soloproject, samenwerking | Bands, hun leden en waar die leden heen gingen. |
| **Klank** | Klinkt als, beïnvloed door | Verwante muziek en invloeden (uit Wikidata). |
| **Credits** | Credit, te gast op, samenwerking | Producers, technici, sessiemuzikanten en gasten (Discogs en MusicBrainz). |

*Klinkt als* is een signaal van gelijkenis — een mening, geen feit — en wordt daarom getekend als een zacht lint van licht, nooit als een
harde lijn.

Wisselen van lens houdt het jaar en de filters voor genre, land en periode, maar niet de gekozen soorten relatie (elke lens heeft zijn eigen).
Reizen naar een andere artiest begint zonder filters.

## Soorten relatie {#relation-types}

| Verbinding | Betekenis |
|---|---|
| **Lid van** | Een persoon hoort of hoorde bij een groep, met een periode als die bekend is. |
| **Zijproject** | Een groep waarin een lid van een andere groep ook speelt. |
| **Soloproject** | Eigen werk van een lid onder de eigen naam of een alias. |
| **Samenwerking** | Artiesten die samen werk maakten zonder een groep te vormen. |
| **Te gast op** | Een artiest is te gast op werk van een ander. |
| **Credit** | Een credit als producer, technicus, uitvoerende of schrijver op een release; uit Discogs, opgeteld per artiest. |
| **Klinkt als** | Een signaal van gelijkenis. |
| **Beïnvloed door** | De ene artiest noemt de andere als invloed (Wikidata). |

Een artiest is een **persoon** (één mens) of een **groep** (een band, orkest, koor of duo). De creditrollen uit Discogs worden met regel
`discogs-credit-role-v1` ingedeeld in producer, technicus, schrijver en uitvoerende; niet-muzikale rollen vallen weg. Credits na het laatste
actieve jaar van de vermelde artiest, en credits tussen twee artiesten die al via een lidmaatschap verbonden zijn, vallen ook weg
(`discogs-credit-filter-v1`).

## Clusters {#clusters}

De hemel toont hoogstens 40 buren tegelijk. Heeft een artiest er meer van één soort, dan worden de rest samengevoegd tot één ster met
bijvoorbeeld **+12 leden meer**. De lijstweergave en de tabel onder de hemel noemen hoeveel er niet getoond worden. Filters maken ruimte: een
smallere keuze toont meer van wat overblijft.

## Filters {#filters}

Open **Filters** onder de naam van de artiest. De kop toont hoeveel filters actief zijn.

- **Soort relatie**: vink de soorten verbinding aan die je wilt zien (binnen de lens).
- **Genre**: alleen buren in deze genrefamilie.
- **Land**: alleen buren uit dit land.
- **Periode vanaf** en **Periode tot**: alleen buren waarvan de bekende data deze decennia raken. Buren met onbekende data blijven staan.
- De getallen bij elke waarde tellen de buren vóór het filteren, zodat je ziet wat een keuze zou overlaten.
- **Filters wissen** haalt ze allemaal weg.

Filters volgen regel `neighbour-filter-v1`: een buur met een onbekend genre of land past niet bij een filter op genre of land, maar een
onbekende datum haalt een buur nooit uit een periode. Elke combinatie heeft een eigen paginaadres, dus een gefilterde weergave kun je delen.

Blijft er niets over, dan zegt de pagina *Geen relaties in deze lens met deze filters.*

## Afgeleide verbindingen {#derived}

Sommige verbindingen staan als zodanig in geen enkele bron: Sonstellation leidt ze af uit lidmaatschappen in MusicBrainz. Een **zijproject**
wordt afgeleid als leden van de ene groep ook in een andere spelen (regel `side-project-v2`). Het krijgt als datum het eerste jaar waarin
een gedeeld lid in beide groepen had gezeten; is dat begin onbekend, dan staat er *datum onbekend*.

Afgeleide verbindingen zijn gemarkeerd met **Afgeleid** (*afgeleid uit MusicBrainz-lidmaatschappen*) en worden nooit getoond als feit uit
een bron.

## Problemen oplossen {#troubleshooting}

- **De lens Klank is bijna leeg**: invloeden komen uit Wikidata en zijn vooral bekend voor bekende artiesten.
- **Een filterlijst is leeg**: *Geen waarden bij deze buren* — geen van de buren heeft er een bekende waarde voor.
- **Een buur verdwijnt met een periodefilter terwijl hij toen actief was**: controleer de data op het tabblad **Feiten**; alleen bekende data
  tellen.
