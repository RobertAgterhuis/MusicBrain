---
title: Tijd en bezetting
summary: Schuif door de jaren en zie de hemel zoals hij was, speel de geschiedenis van een band af en lees de bezetting door de jaren.
---

## Het tijdpaneel {#time-panel}

Het tijdpaneel staat onder in de hemel op een artiestpagina.

- **Jaar**: sleep de schuif (of gebruik de pijltjestoetsen erop) om de hemel in dat jaar te zien. Het jaar hoort bij het adres van de pagina.
- **Alle jaren** toont elke verbinding, wat de data ook zijn.
- Onder het jaar noemt een bijschrift wie er dat jaar bij komt (**komt erbij**) en wie **vertrekt**.
  In de hemel hebben die leden een ring en een label.
- Stippen langs de schuif markeren de jaren met een wijziging in de bezetting: groen als iemand erbij komt, roze als iemand vertrekt, goud
  als beide.
- Met een gekozen jaar staat de bezetting van dat jaar als strook onder het paneel.

### De tijdregel {#time-rule}

Welke verbindingen in een jaar blijven staan, volgt regel `time-filter-v1`:

| De data van een verbinding | In het gekozen jaar |
|---|---|
| De periode bevat het jaar | Getoond. |
| De periode is bekend en bevat het jaar niet | Verborgen. |
| Geen aantoonbare datum | Blijft staan, gedimd en gemarkeerd met **datum onbekend**. |

Het bijschrift zegt hoeveel verbindingen zonder aantoonbare datum blijven staan. Veel lidmaatschappen in MusicBrainz hebben nog geen data,
dus *datum onbekend* komt vaak voor; het betekent nooit dat de verbinding fout is.

## Speel door de tijd {#play}

**Speel door de tijd** zet het jaar ongeveer elke seconde een stap verder (1,2 s nadat de hemel is bijgewerkt) en stopt bij het laatste jaar.
**Pauze** stopt het waar het is. Met minder beweging vervangt elk jaar gewoon het vorige.

## Bezetting {#lineup}

Groepen hebben een tabblad **Bezetting**: **Bezetting door de jaren**, één baan per lid van het eerste tot het laatste jaar, in een vaste
volgorde (`lineup-order-v1`: op vroegst bekend begin, dan op naam; leden zonder bekend begin als laatste).

- **Toon als tabel** geeft hetzelfde als een tabel met lid, rol en periode — ook de lidmaatschappen zonder bekend beginjaar, die de grafiek
  niet kan plaatsen.
- De bron is MusicBrainz (CC0).

## Gedateerde zijprojecten {#side-project-dates}

Een [afgeleid zijproject](/help/lenses#derived) verschijnt in het tijdpaneel vanaf het eerste jaar waarin een gedeeld lid in beide groepen
had gezeten. Vóór dat jaar is het verborgen; is dat begin onbekend, dan staat er *datum onbekend*.

## Problemen oplossen {#troubleshooting}

- **De schuif heeft geen stippen**: geen lidmaatschap van deze artiest heeft een bekend begin- of eindjaar.
- **Een lid ontbreekt in de grafiek**: het lidmaatschap heeft geen bekend beginjaar; zie de tabel.
- **Afspelen stopt te vroeg**: het stopt bij het laatste jaar met gegevens, of als je het jaar zelf verandert.
