# Sonstellation — releasenotes

Elke release van Sonstellation, nieuwste eerst: wat nieuw is, wat beter werd en wat is opgelost, in de woorden die je op het scherm ziet.
De eerste genummerde versie komt als het project daar klaar voor is; tot dan staat alles onder *Nog niet uitgebracht*.

| Versie | Datum | Hoogtepunten |
|---|---|---|
| Nog niet uitgebracht | Nog niet uitgebracht | De muziekhemel, routes met verhalen, reizen door de tijd, kaarten en notities die naar Obsidian gaan, en deze help |

## Nog niet uitgebracht
*Nog niet uitgebracht*

Alles wat tot nu toe gebouwd is: verken de muziekwereld als een nachtelijke hemel, vind de route tussen twee artiesten en hoor het verhaal
erachter, reis door de tijd en bewaar je ontdekkingstochten als kaarten met je eigen notities en verbindingen — elk feit met een bron,
en de AI legt alleen uit, verzint nooit iets.

### Nieuw
- **De hemel**: typ een artiest en de leden, zijprojecten, samenwerkingen, credits en verwante klanken lichten eromheen op als sterren;
  klik op een ster om verder te reizen.
- **Artiestenpaneel**: de tabs **Luisteren**, **Over**, **Feiten**, **Bezetting**, **Discografie** en **Links**, met bron en licentie
  bij elk feit.
- **Lenzen en filters**: kijk door **Mensen**, **Klank** of **Credits** en beperk de buren op genre, land en tijdperk.
- **Tijdpaneel**: schuif door de jaren of kies **Speel door de tijd** en zie leden komen en gaan; de **Bezetting** toont een groep door
  de jaren heen.
- **Lijstweergave**: dezelfde verbindingen als lijst die goed met het toetsenbord werkt (druk op **L**).
- **Routes**: de kortste route tussen twee artiesten, met de chips **Reizen via**, andere routes van dezelfde lengte en een bron bij elke
  stap.
- **Het verhaal van deze route**: een door AI verteld verhaal waarin elk deel de stappen noemt waarop het rust.
- **Verras me**: een sprong naar een minder bekende artiest twee tot vier stappen verderop, met een link die je kunt delen.
- **Stel een vraag**: vraag het in gewone taal; je ziet de zoekopdracht en kunt die aanpassen, en het antwoord komt uit de catalogus.
- **Credits uit Discogs**: producers, technici, muzikanten en schrijvers op releases verbinden ook artiesten.
- **Eerst inloggen**: Sonstellation opent nu met een inlogscherm, en elke pagina vraagt een account. Accounts zijn op uitnodiging. Een
  link naar een pagina binnen Sonstellation brengt je na het inloggen terug op die pagina. Deze help en een per link gedeelde kaart
  blijven open zonder account.
- **Aanmelden, kaarten en sporen**: elke artiest die je opent wordt een stap van een spoor; bewaar een spoor als **kaart**, voeg
  artiesten toe en deel de kaart met een **alleen-lezen link**.
- **Notities, verbindingen, tags en favorieten**: je eigen Markdown-notities, je eigen verbindingen gestippeld in roze, tags en favorieten.
- **Obsidian**: **Exporteer naar Obsidian** als vault, en **Notities terughalen uit Obsidian**.
- **Meeluisteren**: een kaart als luisterlijst per streamingdienst.
- **Je gegevens**: download alles wat voor je bewaard wordt, of verwijder je account.
- **AI en je sleutel**: elke gebruiker voert zijn **eigen AI-sleutel** in voor nieuwe verhalen en vragen, ziet het gebruik en de
  geschatte kosten van deze maand en stelt zijn eigen maandlimiet in. De installatie heeft geen eigen AI-sleutel en een sleutel wordt
  nooit voor iemand anders gebruikt; een verhaal dat al is verteld ziet iedereen. Op dezelfde pagina kies je of verhalen je eigen
  notities en eigen links mogen gebruiken.
- **Instellingen voor beheerders**: AI-aanbieder en modellen, daglimieten, prijzen, sleutels die je alleen kunt schrijven, een
  wijzigingslog en de lijst met verwijderde accounts die nog uit de aanmeldservice moeten.
- **Gebruikers en rechten**: een beheerder nodigt mensen vanuit Sonstellation zelf uit op e-mailadres en geeft ieder een rol —
  **Beheerder**, **Databeheerder** (brondata en databaseonderhoud, geen gebruikers of instellingen) of **Gebruiker**. Wie is
  uitgenodigd logt in met een eenmalig tijdelijk wachtwoord en kiest meteen een eigen wachtwoord. Rollen kun je wijzigen, en iemand
  kan worden uitgeschakeld of verwijderd; het scherm toont wat elke rol mag. Inloggen alleen is niet meer genoeg: wie niet op de lijst
  staat of is uitgeschakeld, ziet de pagina **Geen toegang**. De laatste beheerder kan niet worden verwijderd, en niemand wijzigt zijn
  eigen rol. Op een installatie die al in gebruik was wordt niemand buitengesloten: iedereen die een account had, komt één keer op
  de lijst, als Gebruiker, en het e-mailadres verschijnt op de lijst zodra de worker het in de inlogdienst heeft opgezocht.
- **Help**: deze handleidingen, stap-voor-stapinstructies met schermafbeeldingen, een woordenlijst, zoeken en afdrukken, in het Engels
  en het Nederlands.
- **Zelf draaien**: installeer Sonstellation op je eigen computer met Docker; het **installatiescherm** downloadt en importeert de
  muziekdata met zichtbare voortgang, legt uit dat elke gebruiker zijn eigen AI-sleutel meebrengt en maakt je beheerdersaccount aan.
- **Eerder beginnen met verkennen**: **Installatie afronden** werkt zodra MusicBrainz is geïmporteerd en de beheerder bestaat.
  Wikimedia en Discogs gaan op de achtergrond verder, de stap **Afronden** toont hun voortgang, en iedereen die is ingelogd ziet de melding *Er
  worden nog gegevens toegevoegd* tot ze binnen zijn.
- **Brondata**: de worker kijkt elke dag of MusicBrainz, Discogs of Wikimedia nieuwere data heeft gepubliceerd; een beheerder ziet
  **Nieuwe data beschikbaar** en kiest **Nu bijwerken**, na een controle van de vrije schijfruimte.
- **Database**: na elke import draait het onderhoud, en de kaart **Database** toont de grootte, de vrije schijfruimte en de laatste run,
  met **Onderhoud nu uitvoeren**.

### Verbeterd
- **Het uiterlijk van elk scherm** past nu bij de ontwerpen: het zijpaneel over een volledige hemel, de levende hemel op de startpagina,
  de route over het scherm, het tijdpaneel, de telefoonweergave met een uitschuifpaneel en de kaartpagina tussen twee panelen.
- **Snelheid**: artiestpagina's, omgevingen en herhaalde routes antwoorden sneller.
- **Links naar andere websites** openen in een eigen tabblad en zeggen dat ook.
- **De download van Wikimedia laat zien waar hij is**: drie stappen in woorden, met een balk die artiesten en pagina's telt, in plaats
  van een half uur zonder beweging.

### Opgelost
- **De instellingenpagina toonde na het opslaan de vorige aanbieder** — het formulier toont nu wat is opgeslagen, zodat de volgende
  keer opslaan de AI-dienst niet per ongeluk terugzet.
- **Pagina's die op telefoons zijwaarts scrolden** — ze passen nu op het scherm.
