---
title: De hemel verkennen
summary: Zoek een artiest, lees de hemel eromheen, reis van ster naar ster en vind alles over de artiest in het paneel.
---

## Wat het is {#what-it-is}

Sonstellation toont de muziekwereld als een nachthemel. Elke artiest is een ster; elke bekende verbinding tussen twee artiesten — een
lidmaatschap, een zijproject, een samenwerking, een credit, een invloed — is een lijn tussen hun sterren. Je begint met één artiest in het
midden en reist naar buiten, klik voor klik. Voor verkennen heb je nooit een account nodig.

Elk feit komt uit een open bron (MusicBrainz, Wikidata, Wikipedia, Discogs) en draagt die bron en de licentie. AI voegt nooit feiten aan de
hemel toe.

## Zoeken {#search}

Het zoekvak staat in het midden van de startpagina en in de kop van elke artiestpagina.

- Typ minstens een deel van een naam. Tijdens het typen verschijnen suggesties, met de soort artiest (persoon, groep, orkest …)
  en de herkomst.
- **↑** en **↓** kiezen, **Enter** reist, **Esc** sluit de lijst.
- De zoekfunctie doorzoekt de hele MusicBrainz-catalogus, ook aliassen en andere schrijfwijzen. Bekende artiesten komen eerst als namen op
  elkaar lijken (regel `search-ranking-v2`).
- Onder het zoekvak op de startpagina biedt **Probeer** een paar startpunten.

## De hemel {#sky}

De artiest die je koos is de heldere ster in het midden. Eromheen staan de buren: de artiesten die er in de huidige
[lens](/help/lenses#lenses) direct mee verbonden zijn. Samen vormen ze de **omgeving**.

| Wat je ziet | Wat het betekent |
|---|---|
| De kleur van een ster | De **genrefamilie** (rock, jazz, elektronisch …). De nevel van de hemel krijgt de kleur van het genre van het middelpunt. |
| De grootte van een ster | De **bekendheid**: hoe breed de artiest verbonden en vermeld is, van 0 tot 1 (maat v1). |
| De afstand tot het middelpunt | De soort verbinding: leden staan op de binnenste ring, andere verbindingen verder weg (`sky-layout-v2`). |
| Een doorgetrokken lijn met bewegend licht | Een feit met bron, zoals een lidmaatschap of een credit. |
| Een zacht lint van licht | *Klinkt als*: een signaal van gelijkenis, een mening en geen feit. |
| Een roze stippellijn | Een van [je eigen links](/help/notes#personal-links), alleen voor jou zichtbaar. |
| Een gouden lijn | De weg die je kwam: *hier kwam je vandaan*. |
| Een ster met "+N meer …" | Meer buren van één soort dan er passen; zie [clusters](/help/lenses#clusters). |

De indeling ligt vast: dezelfde artiest met dezelfde gegevens en filters geeft altijd dezelfde hemel, dus een link die je deelt toont precies
wat jij zag.

## Het middelpunt {#centre}

Het middelpunt is de artiest waar de hemel om draait. De naam is de paginatitel, en het [paneel](#panel) rechts gaat over deze artiest. De
middelste ster pulseert zachtjes; als je **Speel door de tijd** kiest of reist, beweegt de hemel eromheen.

## Reizen {#travel}

- **Klik op een ster** om erheen te reizen: de hemel vliegt naar de nieuwe artiest, die het middelpunt wordt.
- **Wijs een lijn aan of geef hem focus** om te zien wat hij is: de soort, de periode, de bron en de betrouwbaarheid.
- **Zoek een route vanaf hier** onder de naam van de artiest start een [route](/help/paths#find-route) met deze artiest als start.
- De terugknop van je browser gaat terug naar de vorige artiest; elke weergave heeft een eigen adres (lens, jaar, filters, tabblad), dus je
  kunt hem als bladwijzer bewaren of delen.

## Het artiestpaneel {#panel}

Op een breed scherm staat het paneel rechts van de hemel. De **×** sluit het; **Details tonen** opent het weer. Het heeft deze tabbladen:

| Tabblad | Wat erin staat |
|---|---|
| **Luisteren** | Officiële spelers (YouTube, Spotify, Deezer), alleen geladen als je erom vraagt. Zie [Luisteren](/help/listen#listen-tab). |
| **Over** | Een korte introductie uit Wikipedia met de revisie en de licentie. Ingelogd: **Van jou** (favoriet en tags) en je notitie. |
| **Feiten** | Actieve jaren of levensjaren, herkomst, soort, genres en bekendheid, elk met de bron; daarna de lijst **Bronnen**. |
| **Bezetting** | Alleen groepen: de leden door de jaren. Zie [Tijd en bezetting](/help/time#lineup). |
| **Discografie** | Releases uit MusicBrainz, gegroepeerd als albums, ep's, singles en meer; de titels linken naar MusicBrainz. |
| **Links** | Ingelogd: **Je eigen links**. Daarna de pagina's van de artiest elders (officiële site, Wikipedia, streamingdiensten). |

Het gekozen tabblad hoort bij het adres van de pagina, dus een link opent hetzelfde tabblad. De discografie toont de eerste 100 releases in
een vaste volgorde (`discography-order-v1`): albums en ep's open, de lange staart ingeklapt.

## Feiten en bronnen {#facts-sources}

Elk feit noemt de **bron** met een klein chipje, en de lijst **Bronnen** op het tabblad **Feiten** geeft elke bron met de **licentie** en een
link. Sonstellation gebruikt MusicBrainz (CC0) voor artiesten, groepen, lidmaatschappen en releases, Wikidata (CC0) voor invloeden en
links, Wikipedia (CC BY-SA) voor introducties en Discogs (CC0) voor credits op releases.

De **betrouwbaarheid** van een verbinding (hoog, middel, laag) volgt vaste regels per bron. Een verbinding met **Afgeleid** heeft
Sonstellation zelf uit lidmaatschappen in MusicBrainz afgeleid; zie [Afgeleide verbindingen](/help/lenses#derived).

## Lijstweergave {#list-view}

De lijstweergave toont dezelfde verbindingen als de hemel, als een tabel die je met het toetsenbord of een schermlezer kunt gebruiken.

- Open hem met **L** of de knop **Lijstweergave** in de kop; **Esc** of **Terug naar de hemel** sluit hem.
- **↑** **↓** bewegen, **Home** en **End** springen, **Enter** reist naar de artiest in die rij.
- De chips bij **Toon** beperken de lijst tot een paar soorten verbinding; de minikaart licht de rij met focus in de hemel op.
- Zonder JavaScript staat de tabel op de pagina onder de hemel.

## Toetsenbord {#keyboard}

| Toets | Waar | Wat het doet |
|---|---|---|
| **Tab** | overal | Gaat naar het volgende element; de eerste stop is **Naar de inhoud**. |
| **Pijltjestoetsen** | de hemel | Verplaatsen de focusring van ster naar ster. |
| **Enter** | de hemel, de lijst | Reist naar de artiest met focus. |
| **Escape** | de hemel, lijsten, menu's | Verlaat de hemel, sluit de lijstweergave, een menu of de zoeksuggesties. |
| **L** | een artiestpagina | Opent of sluit de lijstweergave (niet tijdens het typen). |

## Op een telefoon {#phones}

- De kop is één rij: het logo, de zoekfunctie, een lensknop en een menuknop met de lijstweergave, **Help**, de taal en je account.
- De hemel vult het bovenste deel van het scherm; de focuskaart onder de titel toont één verbinding tegelijk — veeg of gebruik de pijlen, en
  **Reis naar …** gaat erheen.
- Het paneel is een blad onderaan: tik op een tabblad of de greep om het te openen, **Esc** of de greep om het te sluiten.
- Vraagt je apparaat om minder beweging, dan staat de hemel stil en is reizen een snelle overgang.

## Verras me {#surprise}

**Verras me** in de kop springt naar een minder bekende artiest twee tot vier stappen van het middelpunt in de huidige lens.

- De sprong wordt gekozen uit de minder bekende helft van de artiesten op die afstand, met een startgetal (regel `surprise-v1`). Hetzelfde
  startgetal vanaf dezelfde artiest met dezelfde gegevens komt altijd bij dezelfde artiest uit.
- **Zelfde sprong (deelbare link)** houdt dat startgetal in het adres; **Nog een verrassing** trekt een nieuw.
- Heeft een artiest in deze lens niemand op twee tot vier stappen, dan zegt de pagina dat: probeer een andere lens of reis eerst verder.

## Jouw spoor {#trail}

**Jouw spoor** onder aan een artiestpagina toont de artiesten die je in deze sessie bezocht, de nieuwste als laatste; klik er een aan om terug
te gaan. In de hemel markeert de gouden lijn waar je vandaan kwam. Ingelogd wordt je spoor ook bewaard als een [spoor](/help/maps#trails)
dat je tot kaart kunt maken.

## Problemen oplossen {#troubleshooting}

- **De hemel blijft donker of zegt dat hij WebGL nodig heeft**: je browser biedt geen WebGL. De lijst met verbindingen onder de hemel toont
  dezelfde informatie; de [lijstweergave](#list-view) werkt ook.
- **Een artiest ontbreekt**: Sonstellation toont wat MusicBrainz heeft. Een samengevoegde artiest stuurt door; een verwijderde toont *Deze
  ster staat niet aan onze hemel*.
- **Weinig of geen verbindingen**: probeer een andere [lens](/help/lenses#lenses), wis de [filters](/help/lenses#filters) of zet het jaar
  op **Alle jaren**.
- **Een feit lijkt fout**: open de bron via het tabblad **Feiten**; correcties horen in de bron (bijvoorbeeld MusicBrainz) en verschijnen
  hier na de volgende data-update.
