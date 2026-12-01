# Gewenst gedrag: Oogrust

Status: **goedgekeurd**. Elke regel hieronder heeft een test (OledProtect.Tests/Features/EyeComfort).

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
4. De stand (aan/uit) blijft bewaard: na een herstart van de pc of de app staat Oogrust weer zoals je het liet.
5. Sluit of crasht de app terwijl Oogrust aanstaat, dan blijven de schermen warm tot de app weer start (de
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
