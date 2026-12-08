---
title: Luisteren
summary: Beluister een artiest met de officiële spelers en maak van een kaart een luisterlijst per streamingdienst.
---

## Het tabblad Luisteren {#listen-tab}

Het tabblad **Luisteren** van een artiest biedt de officiële spelers die MusicBrainz voor de artiest koppelt, in de volgorde YouTube,
Spotify, Deezer.

- Een speler laadt pas als je op **…-speler laden** drukt. Bij het laden maakt je browser verbinding met die dienst, die cookies kan
  plaatsen; het tabblad zegt dat voordat je kiest.
- **Openen op …** opent de artiest in plaats daarvan bij de dienst in een nieuw tabblad.
- Elke speler staat op zichzelf: Sonstellation mengt diensten nooit in één wachtrij of één gecombineerde speler.
- *Voor deze artiest is nog geen officiële speler gekoppeld* betekent dat MusicBrainz zo'n link niet heeft.

## Meeluisteren {#listen-along}

Op een kaartpagina maakt **Meeluisteren** van de kaart een luisterlijst, één per dienst, met de artiesten van de kaart in kaartvolgorde
(regel `playlist-v1`).

- Elke link opent de artiestpagina bij die dienst in een nieuw tabblad; op de kaartpagina speelt niets.
- De links komen uit MusicBrainz. Een regel onder elke lijst zegt hoeveel artiesten van de kaart geen pagina bij die dienst hebben.
- Alleen exacte links naar artiestpagina's worden gebruikt, opnieuw opgebouwd op het eigen adres van de dienst.

## Problemen oplossen {#troubleshooting}

- **Een speler blijft leeg**: je browser of een extensie blokkeert misschien de dienst; gebruik **Openen op …**.
- **Een artiest ontbreekt in een lijst**: MusicBrainz heeft voor de artiest geen link naar die dienst; voeg je er een toe in MusicBrainz,
  dan komt hij hier na de volgende data-update.
