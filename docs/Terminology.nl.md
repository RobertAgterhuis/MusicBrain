# Terminologie (Nederlands)

De Nederlandse definities bij `docs/Terminology.md` (D-55): één rij per begrip, met dezelfde API-/codenaam als sleutel. Het begrip in de
UI staat in de kolom *UI (nl)* van `docs/Terminology.md`; dit bestand voegt alleen de definitie toe. De woordenlijst in de help
(`/nl/help/glossary`) wordt uit beide bestanden gebouwd; een test faalt als hier een rij ontbreekt. Na een wijziging:
`npm run help:sources` in `frontend/`.

## Domein

| API / code | Begrip | Definitie |
|---|---|---|
| `artist` | Artiest | Een persoon of een groep die muziek maakt. Herkenbaar aan het MusicBrainz-ID (MBID). |
| `person` | Persoon | Een artiest die één mens is. |
| `group` | Band / groep | Een artiest die uit leden bestaat (band, orkest, koor, duo). |
| `release` | Release | Een uitgebracht product (album, single, ep) zoals in MusicBrainz. |
| `recording` | Opname | Een afzonderlijke geluidsopname; staat op releases. |
| `label` | Label | Een platenlabel. |
| `relation` | Verbinding | Een getypeerde, gedateerde koppeling met bron tussen twee entiteiten uit de brongegevens (R-02). |
| `relationType` | Soort verbinding | Lid van, zijproject, soloproject, samenwerking, gastoptreden, credit, klinkt als, … |
| `member_of` | Lid van | Een persoon hoort (of hoorde) bij een groep, met een periode. |
| `side_project` | Zijproject | Een groep waarin een lid van een andere groep ook speelt. |
| `solo_project` | Soloproject | Eigen werk van een lid onder de eigen naam of een alias. |
| `collaboration` | Samenwerking | Artiesten die samen werk maakten zonder een groep te vormen. |
| `featured_on` | Gastoptreden | Een artiest is te gast op werk van een ander. |
| `credit` | Credit | Producer, technicus, songschrijver of sessiemuzikant op een release of opname. |
| `similar_to` | Klinkt als | Een signaal van gelijkenis (een mening, geen feit); nooit als harde lijn getekend. |
| `neighborhood` | Omgeving | Een artiest en alles wat er direct mee verbonden is (diepte 1, of meer). |
| `center` | Middelpunt | De artiest waar de hemel nu om draait. |
| `prominence` | Bekendheid | De vaste, gedocumenteerde maat die de grootte van een ster bepaalt (FR-012). |
| `genreFamily` | Genrefamilie | De grove genregroep die de kleur van een ster bepaalt (FR-012). |
| `cluster` | "+N meer …" | Buren boven het maximum aantal sterren, samengevoegd tot één ster (FR-013). |
| `lens` | Lens | Een blik op de hemel: Mensen, Klank of Credits (FR-020). |
| `lineup` | Bezetting | De leden van een groep op een bepaald moment (FR-031). |
| `at` | Tijdlijn | Toont de hemel zoals die in een gekozen jaar was (FR-030). |
| `path` | Route | De kortste keten van verbindingen tussen twee artiesten (FR-050). |
| `hop` | Stap | Eén verbinding in een route. |
| `narration` | Verhaal | Door AI geschreven uitleg van een route, gebaseerd op bewijs uit de bronnen (AI-02). |
| `evidence` | Bron | De verbindingen (en hun bronnen) waarop een deel van een verhaal rust. |
| `ownAiKey` | Je AI-sleutel | De sleutel die een gebruiker invoert voor de AI-dienst van de installatie. Alleen de eigen verhalen en vragen van die gebruiker gebruiken hem; de installatie heeft geen AI-sleutel (D-57). |
| `monthlyCapEur` | Je maandlimiet | Het bedrag dat een gebruiker instelt voor zijn eigen AI-aanroepen in een maand; aanroepen stoppen als de geschatte kosten erboven zouden komen (D-57). |
| `source` | Bron | De dataset waar een feit vandaan komt (MusicBrainz, Wikidata, …). |
| `attribution` | Bronvermelding | De zichtbare vermelding van een bron, met de licentie (NFR-07). |
| `license` | Licentie | De voorwaarden waaronder de gegevens van een bron zijn gepubliceerd (CC0, CC BY-SA, …). |
| `confidence` | Betrouwbaarheid | 0–1, volgens vastgelegde regels per bron (R-02). |
| `importRun` | Import | Eén uitvoering van een importstap voor één versie van een bron (R-03). |
| `dataVersion` | Dataversie | De set imports waaruit een antwoord is berekend (NFR-02). |
| `surprise` | Verras me | Een sprong met een vast startgetal naar een minder bekend deel van de kaart (FR-060). |
| `breadcrumbs` | Je spoor | De artiesten die je in deze sessie bezocht (FR-015). |
| `derived` | Afgeleid | Een verbinding die Sonstellation afleidt uit lidmaatschappen in MusicBrainz (een zijproject dat leden delen); gemarkeerd als afgeleid, nooit getoond als feit uit een bron. |
| `writerCredits` | Schrijverscredits | Songschrijverscredits uit Discogs; standaard niet in routes, omdat een cover de schrijver verbindt met elke act die het nummer opnam (`path-rule-v2`). |
| `rule` | Regel | Een benoemde regel met versienummer die een uitkomst elke keer op dezelfde manier bepaalt (`path-rule-v2`, `time-filter-v1`); genoemd waar je het effect ziet. |

## Persoonlijke laag

| API / code | Begrip | Definitie |
|---|---|---|
| `trail` | Spoor | Een automatisch bewaarde verkenning (FR-091). |
| `map` | Kaart | Een benoemde, bewaarde verzameling artiesten, notities en eigen verbindingen (FR-091). |
| `note` | Notitie | Je eigen Markdown-tekst bij een artiest, release of verbinding (FR-092). |
| `personalLink` | Eigen link | Een verbinding die je zelf tussen twee artiesten legt, met je eigen label; nooit deel van de brongegevens (FR-093). |
| `tag` | Tag | Je eigen label op een artiest (FR-094). |
| `favorite` | Favoriet | Een artiest met een ster (FR-094). |
| `aiConsent` | Mijn notities gebruiken voor AI | Toestemming om je notities en eigen verbindingen in AI-opdrachten mee te sturen (FR-111). |
| `shareToken` | Alleen-lezen link | Een geheime link die je kunt intrekken en die één kaart toont, zonder account en zonder wijzigingen (D-41). |
| `playlist` | Meeluisteren | Een kaart als lijst per streamingdienst met links naar de pagina van elke artiest, in de volgorde van de kaart (FR-095). |
| `vault` | Obsidian-vault | Een ZIP met Markdown-notities, één per artiest van een kaart, die je in Obsidian als vault opent en waarmee bewerkte notities terug kunnen komen (FR-096, FR-097). |

## Toegang en beheer

Slice 4.9 (D-60, D-64). Nog niet in de woordenlijst van de help: die leest de twee secties hierboven.

| API / code | Begrip | Definitie |
|---|---|---|
| `userList` | Gebruikers en rechten | De eigen lijst van de installatie met wie haar mag gebruiken, elk met een status en een rol. Inloggen geeft geen toegang zonder actieve regel (D-64). |
| `userEntry` | Regel | Eén persoon op de gebruikerslijst: het uitgenodigde e-mailadres, de status, de rol en, na de eerste keer inloggen, de identificatie van de inlogdienst. |
| `role` | Rol | Wat iemand mag: gebruiker, databeheerder of beheerder (D-60). |
| `administrator` | Beheerder | Mag alles, ook gebruikers en rechten, instellingen, het wijzigingslog en verwijderde accounts. |
| `data-manager` | Databeheerder | Mag Sonstellation gebruiken, de brondata bijwerken en databaseonderhoud uitvoeren; geen gebruikers, geen instellingen. |
| `user` | Gebruiker | Mag Sonstellation gebruiken: verkennen en eigen kaarten, notities, links en AI-sleutel bijhouden. |
| `right` | Recht | Eén benoemd ding dat een rol mag (Sonstellation gebruiken, gebruikers beheren, instellingen wijzigen, data bijwerken, onderhoud uitvoeren, het wijzigingslog zien, verwijderde accounts afhandelen). |
| `rights-matrix-v1` | Wat elke rol mag | De tabel rol × recht; wat er niet in staat, wordt geweigerd. Het scherm toont hem alleen-lezen. |
| `status` | Status | Waar een regel staat: uitgenodigd, actief of uitgeschakeld. |
| `invited` | Uitgenodigd | Op de lijst, nog nooit ingelogd. |
| `active` | Actief | Minstens één keer ingelogd en toegelaten. |
| `disabled` | Uitgeschakeld | Geen toegang; de regel en de eigen gegevens van de persoon blijven bewaard. |
| `invite` | Uitnodiging | Een regel die een beheerder maakt voor een e-mailadres met een rol; bij de eerste keer inloggen wordt hij van de persoon zelf. |
| `temporaryPassword` | Tijdelijk wachtwoord | Het eenmalige wachtwoord dat de uitnodigende beheerder één keer te zien krijgt; de inlogdienst laat de persoon het bij de eerste keer inloggen vervangen (`temporary-password-v1`). |
| `no_access` | Geen toegang | De pagina die iemand ziet die is ingelogd maar van de gebruikerslijst niets krijgt: niet op de lijst, of uitgeschakeld — de pagina zegt niet welke van de twee. |
| `sonstellation-admin` | Noodaccount | Het enige account waarvan de beheerdersrechten uit de inlogdienst komen in plaats van van de gebruikerslijst: de weg terug als er geen beheerder meer is. |
| `last_administrator` | Laatste beheerder | De enige actieve beheerder: kan niet worden verwijderd, uitgeschakeld of een andere rol krijgen en kan het eigen account niet verwijderen (`access-guard-v1`). |
