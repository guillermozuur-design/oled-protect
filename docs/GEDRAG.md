# Gewenst gedrag: Oogrust

Status: **goedgekeurd**. Elke regel heeft een test met het regelnummer in de naam (Rule01_..., Rule17_...). Regels 1-16
en 23-27: OledProtect.Tests/Features/EyeComfort (en Infrastructure/Hosting voor het afsluiten). De testmappen van de
andere blokken staan bij die blokken.

## Wat het is
Een stand die het beeld warmer (minder blauw) en minder fel maakt, prettiger voor de ogen. Het werkt via de
monitoren zelf (DDC/CI: helderheid en de rood/groen/blauw-versterking), dus ook over spellen en video op volledig
scherm, zonder dat het beeld grover wordt.

Getest op 30-11 op beide LG 27GX704A's (kleurstand "Gebruiker"): stand 3 voelde goed.

## Regels

### Aan en uit
1. In het snelmenu staat de rij **Oogrust**, direct onder Werkmodus. Eén klik zet het aan, nog een klik zet het uit.
   Staat het aan, dan is de rij gemarkeerd zoals Werkmodus.
2. Aan: alle schermen die DDC/CI kunnen, krijgen de oogrust-helderheid en -kleur. Een scherm zonder DDC/CI
   (bijvoorbeeld de tv) wordt overgeslagen.
3. Uit: elk scherm krijgt precies de kleur terug die het had vóór Oogrust aanging, en de helderheid die op dat
   moment hoort (je helderheidsschema, of je laatste handmatige helderheid).
4. *(Vervangen door regels 23–27.)* De stand (aan/uit) blijft bewaard: na een herstart van de pc of de app staat Oogrust weer zoals je het liet.
5. *(Vervangen door regels 23–27.)* Sluit of crasht de app terwijl Oogrust aanstaat, dan blijven de schermen warm tot de app weer start (de
   monitor onthoudt het). Bij **Afsluiten** via het menu gaat de normale kleur eerst terug.

### Instellingen (tabblad Oogrust in de instellingen)
6. **Warmte**: schuif van 0 tot 100 %. Standaard **60 %** (= proefstand 3: blauw 25, groen 42, rood 50).
   100 % = blauw 10, groen 38. 0 % = geen kleurverandering, alleen minder fel.
7. **Helderheid**: schuif van 5 tot 100 %. Standaard **35 %**.
8. Schuif je terwijl Oogrust aanstaat, dan zie je het na een halve seconde meteen op de schermen.
9. **Vanzelf aan op tijden**: aan/uit, met een begin- en eindtijd (standaard uit; 21:00 tot 07:00).
   Op de begintijd gaat Oogrust aan, op de eindtijd uit. Zet je het met de hand anders, dan blijft dat zo tot de
   volgende begin- of eindtijd.
10. **Zacht overgaan**: aan/uit (standaard aan). Aan: in ongeveer 3 seconden geleidelijk naar de nieuwe stand,
    in kleine stapjes. Uit: in één keer.

### Samen met wat er al is
11. Zolang Oogrust aanstaat, wint de oogrust-helderheid van het helderheidsschema. Gaat het uit, dan geldt het
    schema weer.
12. Het muiswiel op **Helderheid** in het snelmenu verandert, zolang Oogrust aanstaat, de oogrust-helderheid
    (en die wordt bewaard). Staat Oogrust uit, dan werkt het zoals nu.
13. Een stil scherm dat dimt of op zwart gaat, komt bij wakker worden terug op de oogrust-helderheid, niet op de
    normale.
14. Pas je de kleur zelf aan in het menu van de monitor terwijl Oogrust aanstaat, dan wordt bij uitzetten de
    kleur van vóór Oogrust teruggezet (wat je in het monitormenu deed, gaat dan verloren). Dit staat als tip op
    het tabblad.

### Wat het niet doet
15. Geen kleurverandering via Windows (gamma of Nachtlampje): dat werkt slecht in spellen en botst met Nachtlampje.
16. De tv krijgt geen Oogrust.

---

# Gewenst gedrag: snelmenu, Werkmodus als schakelaar

Status: **goedgekeurd** (01-12, "Ja, bouwen"). Tests: OledProtect.Tests/UI/Views (QuickPanelRulesTests) en
OledProtect.Tests/UI/Services (regel 22). Feedback van 01-12: "bewaking of werken samenvoegen, schakelen net als
oogrust aan/uit".

17. De twee rijen **Bescherming** en **Werkmodus** worden één rij **Werkmodus**, een aan/uit-rij zoals Oogrust.
    Aan = alle schermen blijven aan. Uit = de bescherming werkt (zoals de rij Bescherming nu).
18. Staat Werkmodus aan, dan is de rij gemarkeerd en staat erachter "tot HH:mm" als er een eindtijd is (zoals nu).
19. Volgorde in het snelmenu: Werkmodus, Oogrust, streep, Sterrenzicht, Vliegtuigradar, (TV), streep,
    Helderheid, Instellingen.
20. Het snelmenu opent met de markering op de bovenste rij (Werkmodus). Sneltoets vasthouden en tikken gaat naar
    de volgende rij; loslaten kiest de rij alleen als je de markering verplaatst hebt (zoals nu). Een aan/uit-rij
    die je kiest, slaat om.
21. Na klikken op een aan/uit-rij blijft het snelmenu even open zodat je de nieuwe stand ziet, en sluit dan (zoals
    nu bij Werkmodus).
22. Het rechtsklikmenu van het pictogram en de werkmodus-melding blijven zoals ze zijn.

---

# Wijziging Oogrust bij uitzetten (vervangt regels 4 en 5)

Status: **goedgekeurd** (01-12, "Ja, bouwen"). Tests: OledProtect.Tests/Features/EyeComfort en
OledProtect.Tests/Infrastructure/Hosting (afsluiten). Feedback van 01-12: "als ik pc uitzet oogrust uit gaat, en volgende keer
zelf weer moet activeren".

23. Zet je de pc uit, start je hem opnieuw of meld je je af terwijl Oogrust aanstaat, dan zet de app eerst de
    normale kleur en helderheid terug en zet Oogrust **uit**. Ook **Afsluiten** via het menu zet Oogrust uit.
24. Na het opstarten staat Oogrust dus altijd uit; je zet het zelf weer aan.
25. Lukte het terugzetten niet (crash, stroom eraf, Windows was te snel), dan zet de app bij de volgende start
    alsnog de normale kleur terug en staat Oogrust uit.
26. Uitzondering: staat **Vanzelf aan op tijden** aan en start je de pc binnen die tijden (bijvoorbeeld om 22:00
    bij 21:00–07:00), dan gaat Oogrust wel vanzelf aan, omdat je dat zelf zo hebt ingesteld.
27. Slaapstand of schermen die uitgaan zijn geen "uitzetten": daarna staat Oogrust nog zoals het stond.

---

# Sneller starten met Windows

Status: **goedgekeurd** (01-12, "Ja, bouwen"). Tests: OledProtect.Tests/Infrastructure/Autostart en
OledProtect.Tests/UI/Services. Feedback van 01-12: het duurt even voordat OLED Protect start. Gemeten op
30-11: aangemeld 09:45:08, OLED Protect gestart 09:47:05 (bijna 2 minuten), daarna binnen 0,3 s klaar. De
vertraging zit in Windows: programma's in de Run-lijst start Windows bewust later, en er staan er zes in
(OneDrive, Steam, Epic, Discord, LG HUB, OLED Protect).

28. "Starten met Windows" gebruikt een taak in Taakplanner ("bij aanmelden", alleen voor jouw account, zonder
    beheerdersrechten) in plaats van de Run-lijst, zodat OLED Protect binnen enkele seconden na aanmelden draait.
    De oude Run-regel wordt dan weggehaald, zodat hij niet twee keer start.
29. Lukt het maken van die taak niet, dan valt de app terug op de Run-lijst (zoals nu) en schrijft dat in het log.
30. Het vinkje "Starten met Windows" (rechtsklikmenu en instellingen) en het verwijderen via de installer werken
    met de taak net zoals nu met de Run-regel.

---

# Taakbalk dimmen: altijd betrouwbaar

Status: **goedgekeurd** (15-12, "Ja, bouwen"). Tests: OledProtect.Tests/Features/TaskbarDim. Feedback van 15-12: "het dimmen van de taakbalk werkt niet zo consistent,
soms dimt hij niet". Gemeten op 15-12 (20 minuten): twee keer bleef de taakbalk van het rechterscherm fel nadat
dat scherm terugkwam van zwart (18:46 en 18:49, 10 tot 20 s, tot de muis erlangs ging). Oorzaak: de taakbalk
schoof over de dimlaag heen, en die laag werd alleen bovenaan gelegd op het moment dat het dimmen begon.

31. Zolang een taakbalk gedimd hoort te zijn, ligt de dimlaag erboven. Schuift de taakbalk er toch overheen
    (scherm terug van zwart of screensaver, Windows-toets, melding, klik), dan is hij binnen 1 seconde weer gedimd.
32. Ligt er een programma op volledig scherm over een taakbalk (spel, video), dan komt daar geen dimlaag over
    het beeld, ook niet als je op het andere scherm klikt. De taakbalk op het andere scherm dimt gewoon.
33. Wat al gold, blijft: na 5 seconden zonder muis bij een taakbalk worden ze donker; de muis bij één taakbalk
    laat ze allemaal tegelijk oplichten; klikken gaat er gewoon doorheen.
