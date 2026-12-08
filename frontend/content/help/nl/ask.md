---
title: Een vraag stellen
summary: Stel de catalogus een vraag in gewone taal; zie de zoekopdracht die ervan gemaakt is, pas hem aan en draai hem gratis opnieuw.
---

## Wat het is {#what-it-is}

**Stel een vraag** maakt van een vraag zoals *Drummers die in metalbands speelden* een zoekopdracht die je kunt zien en aanpassen. Een
AI-model schrijft de zoekopdracht; het antwoord komt altijd uit de catalogus, nooit van de AI. Open het via **Of stel een vraag in gewone
taal** op de startpagina.

## Vragen {#asking}

1. Typ de vraag onder **Je vraag**, of druk op een van de voorbeelden onder **Probeer:**.
2. Druk op **Vraag**. Terwijl hij bezig is, zegt de pagina *Je vraag wordt uitgezocht…*.
3. Onder **Je vraag als zoekopdracht** zie je de voorwaarden als chips, de artiesten die passen en welk model de vraag uitlegde.

Het adres van de pagina bewaart de zoekopdracht, dus een antwoord kun je delen; zo'n link opent de zoekopdracht zonder AI.

## De zoekopdracht {#query}

De zoekopdracht is een groep voorwaarden: **al deze** of **een van deze**.

- Een voorwaarde noemt een veld (soort, naam, land, genrefamilie, genre, beginjaar, eindjaar), een operator (is, is niet, is een van,
  bevat, vanaf, tot en met, tussen) en een waarde.
- Een voorwaarde kan een verbinding volgen, bijvoorbeeld *lid van een groep* waarvan de genrefamilie metal is; hoogstens drie verbindingen
  diep.
- Resultaten staan op bekendheid van de artiesten, op naam of op beginjaar.

Pas een waarde in de chip aan, of kies **Deze voorwaarde verwijderen**, en druk dan op **Aangepaste zoekopdracht draaien**: *Zonder AI:
gratis.*

## Wat je kunt vragen {#what-it-can-ask}

Je kunt vragen stellen over artiesten, hun soort, namen, landen, genres, jaren en verbindingen. Over albums, nummers, hitlijsten en
verkoopcijfers niet; de pagina zegt dan dat de catalogus de vraag *nog niet kan beantwoorden*. Elke zoekopdracht wordt vóór het draaien
gecontroleerd tegen vaste regels (`query-schema-v1`, `query-validate-v1`): onbekende velden of waarden worden geweigerd, en de tekst van het
model komt nooit bij de database.

## Grenzen {#limits}

- Een vraag wordt met **je eigen AI-sleutel** uitgewerkt, op je eigen kosten; voer hem in onder [AI en je sleutel](/help/ai#key). De
  sleutel van iemand anders wordt nooit gebruikt. Een aangepaste zoekopdracht, en een zoekopdracht uit een gedeelde link, hebben geen
  sleutel nodig.
- Elke vraag telt mee voor je AI-vragen per dag (standaard 20 per dag) en voor je eigen maandlimiet; een aangepaste zoekopdracht is gratis.
- Een zoekopdracht mag hoogstens een paar seconden duren; een bredere zoekopdracht kan worden gestopt: *maak hem smaller en draai hem
  opnieuw*.
- Er worden hoogstens 50 artiesten getoond; *De eerste 50 worden getoond* betekent dat er meer zijn.

## Problemen oplossen {#troubleshooting}

- **Voeg je eigen AI-sleutel toe** verschijnt in plaats van een antwoord: je hebt nog geen AI-sleutel; zie
  [AI en je sleutel](/help/ai#key).
- **Je AI-vragen van vandaag zijn op**: je kunt de laatste zoekopdracht nog wel aanpassen en draaien.
- **De zoekopdracht kon niet worden uitgevoerd**: een waarde is niet toegestaan; het bericht noemt hem.
- **Er lopen nu veel vragen tegelijk**: wacht even en probeer het opnieuw.
