---
title: Obsidian
summary: Neem een kaart mee naar Obsidian als vault van gekoppelde Markdown-notities, bewerk je notities daar en haal de wijzigingen terug.
---

## Exporteren {#export}

Druk op een kaartpagina op **Exporteer naar Obsidian** in de kop, of op **Vault downloaden (.zip)** onder **Obsidian-vault**. Pak het
bestand uit en open de map in Obsidian als vault.

**Laat het exporttijdstip weg** maakt het bestand voor dezelfde kaart elke keer gelijk; handig als je vaults in versiebeheer bewaart.

## Wat er in de vault staat {#vault-format}

De vault volgt regel `obsidian-export-v2`:

- Een indexnotitie voor de kaart, met een link naar elke artiest.
- Eén notitie per artiest, genoemd naar de artiest met het begin van zijn id (`deep-purple--…`), met frontmatter: het id van de artiest
  (`mbid`), de versie en het id van je notitie, en het exporttijdstip.
- Je notitie over de artiest, tussen de markeringen `<!-- sonstellation:note -->`. Alleen dat deel komt terug bij een import.
- De feiten en de verbindingen, elk met bron en licentie; verbindingen met andere artiesten van de kaart als `[[wikilinks]]`, gegroepeerd
  per type, zodat de grafiekweergave van Obsidian de kaart laat zien.
- Je eigen links, apart van de verbindingen uit de bronnen.

## Importeren {#import}

Op een kaartpagina, onder **Notities terughalen uit Obsidian**:

1. Zip de vaultmap.
2. Kies hem bij **Vault (ZIP)** en druk op **Notities importeren**.
3. Lees het verslag: hoeveel notities zijn bijgewerkt, de conflicten, hoeveel er ongewijzigd waren en welke bestanden zijn overgeslagen, met
   de reden.

Regels (`vault-import-v1`):

- Een bestand wordt aan een artiest gekoppeld via de `mbid` in de frontmatter, nooit via de bestandsnaam.
- Alleen de tekst tussen de notitiemarkeringen wordt gelezen; de rest van het bestand wordt genegeerd.
- Een notitie wordt alleen opgeslagen als de notitie in Sonstellation nog dezelfde is als die je exporteerde. Maak je de tekst tussen de
  markeringen leeg, dan wordt de notitie verwijderd.
- Importeren is niet aan de kaart gebonden: notities horen bij artiesten, en er wordt niets aan een kaart toegevoegd.
- Maximaal 8 MB en 1.000 bestanden per ZIP, 250 notities per import, en een paar imports per minuut.

## Conflicten {#conflicts}

Is een notitie sinds de export zowel in Obsidian als in Sonstellation gewijzigd, dan wordt er niets overschreven. Het verslag toont beide
teksten — **In de vault** en **Nu in Sonstellation** — en jij kiest **Versie uit de vault houden** of **Versie van Sonstellation houden**.
Wijzigt de notitie opnieuw voordat je kiest, dan wordt er niets opgeslagen: importeer de vault nog eens om te vergelijken.

Een notitie die sinds de export is verwijderd, of verwijderd en opnieuw geschreven, is ook een conflict, net als een vault die is
geëxporteerd voordat notities hun versie meekregen.

## Problemen oplossen {#troubleshooting}

- **Dat bestand is geen ZIP**: upload de vault als ZIP-bestand, niet als losse notitie.
- **De notitiemarkeringen ontbreken of zijn gewijzigd**: laat de twee markeringsregels zoals ze zijn en schrijf ertussen.
- **Geen artiest-id in de frontmatter**: het bestand is niet door Sonstellation geëxporteerd, of de frontmatter is bewerkt.
- **Er lopen al imports**: wacht een minuut en probeer het opnieuw.
