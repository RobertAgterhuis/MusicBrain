---
title: AI en je sleutel
summary: Voer je eigen AI-sleutel in voor verhalen en vragen, bekijk wat je hebt gebruikt en stel je maandlimiet in; en kies of een verhaal je eigen notities en eigen links mag gebruiken.
---

## Wat het doet {#what-it-does}

[Het verhaal van een route](/help/paths#narration) en [een vraag in gewone taal](/help/ask) worden door een AI-model gemaakt.
Sonstellation heeft geen eigen AI-sleutel: wat jij vraagt draait op **je eigen sleutel**, op je eigen kosten, en je sleutel wordt nooit
voor iemand anders gebruikt — niet voor een andere gebruiker, niet voor een beheerder, niet voor een achtergrondtaak. Zonder sleutel werkt
al het andere, en een verhaal dat al eens is verteld over openbare muziekgegevens ziet iedereen.

Open **Je gegevens** in het accountmenu en kies **AI en je sleutel** (of de link in het verhaalpaneel).

![AI en je sleutel: je sleutel, het gebruik van deze maand, je limiet, en een schakelaar voor je notities en een voor je eigen links](shot:ai-consent)

## Je AI-sleutel {#key}

De pagina noemt de AI-dienst die deze installatie gebruikt (een beheerder kiest die) en de modellen voor verhalen en vragen. Je sleutel
gaat alleen naar die dienst.

1. Maak een sleutel aan in je eigen account bij die dienst. Voor Anthropic doe je dat in de Anthropic Console; vraag het voor een andere
   dienst aan de beheerder van deze installatie.
2. Plak hem onder **Je sleutel** en kies **Sleutel opslaan**.

| Wat je ziet | Betekenis |
|---|---|
| **Geen sleutel ingesteld.** | Er wordt geen nieuw verhaal of antwoord voor je gemaakt. |
| **Er is een sleutel ingesteld, sinds …** en *Hij eindigt op …* | Je sleutel wordt gebruikt vanaf je volgende verhaal of vraag. Alleen de laatste tekens worden ooit getoond. |
| *Je sleutel is ingevoerd voor een andere AI-dienst…* | De beheerder heeft de dienst gewijzigd. Je sleutel wordt niet gebruikt en nergens heen gestuurd; voer een sleutel voor de huidige dienst in, of verwijder hem. |

- De sleutel wordt versleuteld opgeslagen voor alleen jouw account en wordt **nooit meer getoond** — niet aan jou, niet aan een
  beheerder. Wil je hem wijzigen, voer dan een nieuwe in (**Sleutel vervangen**); **Sleutel verwijderen** wist hem.
- Regel `own-ai-key-v1`: een sleutel hoort bij de dienst en het adres waarvoor hij is ingevoerd; 1 tot 500 tekens zonder spaties.
- De AI-dienst rekent rechtstreeks met jou af. Sonstellation ziet je factuur nooit.
- [Je gegevens downloaden](/help/privacy#download) vermeldt alleen of er een sleutel is ingesteld en sinds wanneer — nooit de sleutel. Als
  je je account verwijdert, wordt de sleutel verwijderd.

## Je gebruik en je limiet {#usage}

**Je gebruik** toont, voor verhalen en voor vragen: de aanroepen van vandaag tegenover de daglimiet die de beheerder instelde, de
aanroepen van deze maand, de tokens in en uit, en de **geschatte kosten**. De schatting gebruikt de prijzen die de beheerder voor de
modellen invoerde; de factuur van je AI-dienst is leidend. Een verhaal uit de gedeelde verzameling kost niets en wordt niet geteld.

**Je maandlimiet** stopt nieuwe aanroepen als de geschatte kosten van deze maand erboven zouden komen, tot de volgende maand of tot je de
limiet verhoogt. Tot je er een kiest geldt de standaard van 5 euro; 0 stopt elke aanroep; de hoogste is 1.000 euro.

## Je notities en links in een verhaal {#consent}

Vraag je om een verhaal, dan krijgt de AI normaal alleen de stappen van de route met hun bronnen. Met jouw toestemming mag hij ook
gebruiken wat je zelf over de artiesten van die route hebt geschreven. Dit staat uit tot je het aanzet, per soort inhoud, en je kunt het
op elk moment weer uitzetten.

| Soort inhoud | Wat er wordt verstuurd als het mag |
|---|---|
| **Je notities** | De laatste tekst van je notities over de artiesten van een route waarvan je het verhaal vraagt, maximaal 2.000 tekens per notitie. |
| **Je eigen links** | De labels van je eigen links tussen twee artiesten van die route. |

**Toestaan** zet een soort aan; de pagina zegt dan **Aan sinds** en de datum. **Uitzetten** stopt het. Je keuzes volgen regel
`personal-data-consent-v2`: er wordt niets persoonlijks verstuurd, tenzij je bent ingelogd, het je eigen inhoud is, die soort aan staat en
je een bruikbare eigen AI-sleutel hebt — een verhaal wordt alleen met je eigen sleutel verteld.

## Wat er wel en niet wordt verstuurd {#what-is-sent}

- Alleen voor routes waarvan je ingelogd het verhaal vraagt, en alleen via je eigen sleutel.
- Nooit je naam, e-mailadres of account.
- Een verhaal dat met jouw inhoud is gemaakt, wordt alleen voor jou bewaard en gemarkeerd met **Met je eigen notities — alleen voor jou
  bewaard**; andere luisteraars zien het nooit.
- Je bent zelf verantwoordelijk voor wat je schrijft: houd persoonlijke gegevens van anderen buiten je notities.

## De aanbieder {#provider}

De pagina noemt waar je inhoud naartoe zou gaan: Anthropic (Claude), of de AI-dienst die de beheerder koos — in beide gevallen met je
eigen sleutel en onder de voorwaarden van je eigen account daar. Lees die voorwaarden voordat je toestaat dat je notities worden verstuurd:
de overeenkomst is tussen jou en die dienst. Zolang je geen bruikbare sleutel hebt, zegt de pagina *Nog niet actief* en wordt er niets
van jou verstuurd, wat je ook kiest.

## Uitzetten {#withdraw}

**Uitzetten** werkt meteen: verhalen die met jouw inhoud zijn gemaakt, worden verwijderd. Wijzig of verwijder je een notitie of een link,
dan worden de verhalen die daarmee zijn gemaakt ook verwijderd, zodat een verhaal nooit langer bestaat dan waar het op gebaseerd was. Als
je je account verwijdert, worden ze allemaal verwijderd.

## Problemen oplossen {#troubleshooting}

- **Voeg je eigen AI-sleutel toe** verschijnt in plaats van een verhaal of een antwoord: je hebt nog geen sleutel. De sleutel van iemand
  anders wordt nooit gebruikt.
- **De AI-dienst weigerde je sleutel**: de sleutel is onjuist, ingetrokken of zonder tegoed bij de dienst. Controleer hem daar, of voer
  een nieuwe in. Een geweigerde aanroep kost niets, maar telt mee voor de limiet van vandaag.
- **Je eigen maandlimiet voor AI is bereikt**: verhoog de limiet, of wacht tot de volgende maand.
- **De beheerder heeft voor dit AI-model geen prijs ingesteld**: zonder prijs wordt het model niet aangeroepen; vraag het de beheerder.
- **Het label verschijnt niet in een verhaal**: geen van de artiesten van de route heeft een notitie of link van jou, die soort staat
  uit, of je hebt geen bruikbare sleutel.
- **Je AI-instellingen zijn nu niet beschikbaar**: probeer het zo opnieuw; er wordt niets verstuurd zolang de pagina je keuze niet kan
  bevestigen.
