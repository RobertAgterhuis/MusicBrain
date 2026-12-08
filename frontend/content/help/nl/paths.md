---
title: Routes en verhalen
summary: Vind de kortste route tussen twee artiesten, stuur hem bij, vergelijk hem met andere routes van dezelfde lengte en hoor zijn verhaal, verteld vanuit de bronnen.
---

## Een route vinden {#find-route}

1. Open de routepagina via **Zoek een route vanaf hier** op een artiestpagina, of via een link.
2. Kies de **Startartiest** en de **Bestemmingsartiest** in de twee zoekvakken in de kop. De knop ertussen verwisselt ze.
3. De route wordt over het scherm getekend van start naar bestemming. Het paneel rechts bevat het verhaal en **De route, stap voor stap**:
   elke stap noemt de twee artiesten, de verbinding, de periode, de bron en de betrouwbaarheid. Ingelogd kun je een notitie
   bij een stap zetten.
4. Een strook onderaan toont de stappen ook; klik op een ster of een stap om die artiest te openen.

De samenvatting onder de titel zegt hoeveel stappen en artiesten de route heeft, en hoeveel andere routes van dezelfde lengte er zijn.

## Hoe de route gekozen wordt {#rule}

Routes volgen regel `path-rule-v2`, dus dezelfde vraag geeft altijd dezelfde route:

1. Eerst de **minste stappen** (hoogstens zes).
2. Dan de **zekerste** verbindingen: de route met de zekerste stappen wint.
3. Dan een vaste volgorde van artiesten en verbindingen, zodat een gelijkspel altijd op dezelfde manier wordt beslist.

Elke stap is één verbinding met bron (een **stap**, of *hop*). De **betrouwbaarheid** van een verbinding (hoog, middel, laag) volgt vaste
regels per bron. De regel en de dataversie staan onder de stappen.

Liggen twee artiesten in een heel dicht deel van de kaart, dan kan het zoeken stoppen bij zijn grens: de pagina zegt dan dat er misschien toch
een route is en stelt minder soorten relatie voor. *Geen route* staat er alleen als er binnen zes stappen over de gekozen soorten geen is.

## Reizen via {#travel-via}

De chips bij **Reizen via** zetten soorten relatie aan en uit voor de route. Een soort die uit staat wordt nooit gebruikt; er blijft er
minstens één aan. Gebruik ze om een route bij mensen te houden (leden en zijprojecten) of om credits toe te staan.

## Schrijverscredits {#writer-credits}

Staat **Credit** aan, dan verschijnt een tweede chip **Schrijverscredits**. Schrijverscredits op covers verbinden een songschrijver met elke
act die het nummer opnam; dat maakt routes kort maar weinig zeggend, dus ze staan uit tenzij je ze aanzet. Credits als uitvoerende, producer
en technicus worden altijd gebruikt als **Credit** aan staat. Elke stap toont de rol van de credit.

## Andere routes van gelijke lengte {#other-routes}

Hebben meer routes hetzelfde aantal stappen, dan toont de kaart **Andere routes van gelijke lengte** er een paar (regel
`path-alternatives-v1`). Elke route heet naar de artiest die haar onderscheidt (**Via …**), of naar de verbinding waar routes over dezelfde
artiesten verschillen (`route-label-v1`). **Toon** tekent die route; het adres van de pagina onthoudt de keuze. Het verhaal wordt alleen voor
route 1 verteld.

## Het verhaal van een route {#narration}

**Vertel het verhaal** vraagt een AI-model de route in een paar korte delen te vertellen. Het begint alleen als je erom vraagt, en de tekst
verschijnt terwijl hij geschreven wordt.

- Elk deel eindigt met **Gebaseerd op** en de stappen waarop het rust; klik op een stap om ernaar te springen.
- **Elk deel is aan een stap gekoppeld** bevestigt dat er niets is weggelaten; anders zegt het paneel hoeveel delen zijn weggelaten.
- **Stop** breekt het verhaal af. **Eerder verteld** markeert een verhaal dat al eerder is bewaard en meteen terugkomt.
- Het verhaal wordt in het Engels verteld, wat de taal van de pagina ook is.
- Ben je ingelogd, heb je [AI-gebruik van je notities](/help/ai#consent) toegestaan en een eigen AI-sleutel ingesteld, dan mag het verhaal je eigen notities en links
  gebruiken; het is dan gemarkeerd met **Met je eigen notities — alleen voor jou bewaard**.

## Hoe verhalen waar blijven {#grounding}

Het model krijgt alleen de stappen met bron van de route (artiesten, verbindingen, periodes, bronnen) en moet bij elk deel de stappen noemen
waarop het gebaseerd is. Voordat een deel getoond wordt, controleert Sonstellation dat het echte stappen van deze route noemt en geen links,
opmaak of getallen bevat die de stappen niet ondersteunen. Delen die niet slagen worden weggelaten, nooit gerepareerd. De stappen in de lijst
zijn de bron: het verhaal kan nog steeds fout zijn, de stappen niet.

## Grenzen {#limits}

Een nieuw verhaal wordt met **je eigen AI-sleutel** verteld, op je eigen kosten: Sonstellation heeft geen eigen sleutel en gebruikt nooit
die van een andere gebruiker. Voer de jouwe in onder [AI en je sleutel](/help/ai#key). Een verhaal dat al eerder verteld is, ziet
iedereen, met of zonder sleutel, en telt niet opnieuw. Een beheerder stelt een aantal nieuwe verhalen per persoon per dag in (standaard
50); je eigen maandlimiet stel je zelf in.

| Bericht | Wat het betekent |
|---|---|
| *…je hebt er nog geen toegevoegd.* met **Voeg je eigen AI-sleutel toe** | Je hebt geen AI-sleutel. De knop opent de pagina waar je hem invoert. |
| *Je AI-sleutel is ingevoerd voor een andere AI-dienst…* | De beheerder heeft de AI-dienst gewijzigd; voer een sleutel voor de huidige in. |
| *De AI-dienst weigerde je sleutel.* | De sleutel is onjuist, ingetrokken of zonder tegoed bij de dienst. |
| *Het aantal verhalen voor vandaag is op.* | Je daglimiet is bereikt; eerder vertelde verhalen werken nog. |
| *Je eigen maandlimiet voor AI is bereikt…* | De geschatte kosten van deze maand bereikten [je limiet](/help/ai#usage); verhoog hem of wacht tot de volgende maand. |
| *De beheerder heeft voor dit AI-model geen prijs ingesteld…* | Een model zonder prijs wordt nooit aangeroepen. |
| *Het AI-model was niet bereikbaar.* | De aanbieder antwoordde niet; probeer het zo opnieuw. |
| *Het AI-antwoord was niet aan de bronnen van de route te koppelen.* | Niets kwam door de controle, dus er wordt niets getoond. |

## Problemen oplossen {#troubleshooting}

- **Geen route gevonden**: zet meer soorten relatie aan onder **Reizen via**, of sta **Schrijverscredits** toe.
- **De route loopt via een onverwachte artiest**: open de bron van de stap; een producer- of sessiecredit verklaart het vaak.
- **Vertel het verhaal doet niets**: lees het bericht in het paneel; zonder sleutel op de server kan er geen verhaal verteld worden.
