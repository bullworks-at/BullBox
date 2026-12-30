# BullBox

> ## ⬇️ Installieren: [BullBox-Setup.exe](https://github.com/bullworks-at/BullBox/releases/latest/download/BullBox-Setup.exe) herunterladen und ausführen
>
> Mehr ist nicht nötig, auch keine Admin-Rechte. Fehlt .NET 10, lädt das Setup es selbst von Microsoft.
>
> *Windows meldet „Der Computer wurde durch Windows geschützt“? Das ist bei Programmen ohne gekauftes Signaturzertifikat
> normal, siehe [Hinweis zu SmartScreen](#hinweis-zu-windows-smartscreen).*

Windows-Anwendung (C#, WPF, .NET 10), die Laser-Boxen mit Fingerzinken berechnet.

Boxentypen:

- **Geschlossene Kiste:** sechs Platten.
- **Kiste mit Schräge:** sieben Platten, die Vorderseite ist oben abgeschrägt. „Höhe vorne“ und „Tiefe oben“ bestimmen Lage und
  Neigung (15° bis 75°). An den beiden Knickkanten bleibt bei bündigen Zinken außen ein schmaler Keil
  offen, mit „Zinken zum Abschleifen“ nicht.
- **SKÅDIS Lochplatte:** eine Platte im Lochraster von IKEA SKÅDIS mit frei wählbarer, immer ungerader Zahl von Reihen und Spalten. Löcher
  5 × 15 mm, 40 mm Abstand in der Reihe, jede zweite Reihe um 20 mm versetzt, Rand üblicherweise 20 mm bis zur Lochmitte und an jeder Seite
  einstellbar, Ecken ohne Loch,
  Material 5 mm. Diese Maße stammen aus Nachmessungen der 3D-Druck-Gemeinschaft, nicht von IKEA. IKEA und SKÅDIS sind Marken ihrer Inhaber,
  BullBox steht in keiner Verbindung zu IKEA.

- **Schubladen-Organizer:** oben offene Kiste aus Vorne, Hinten, Links, Rechts und Unten mit Zwischenwänden in Spalten und Reihen, siehe
  [Schubladen-Organizer](#schubladen-organizer).

Für BullBox habe ich mich von [boxes.hackerspace-bamberg.de](https://boxes.hackerspace-bamberg.de/) inspirieren lassen.
Der Programmcode ist eigenständig geschrieben.

„Zinken zum Abschleifen“ gibt es bei allen Kisten: Alle Zinken werden 0,3 mm länger und nach dem Kleben bündig geschliffen.

Neben dem Titel links oben zeigt ein Knopf die Materialdicke, ein Klick darauf öffnet die Voreinstellungen.

## Installieren und aktualisieren

Voraussetzung ist Windows 10 oder 11 (64 Bit). Das Setup installiert BullBox nach `%LocalAppData%\Programs\BullBox`, legt einen Eintrag im
Startmenü und auf Wunsch eine Desktop-Verknüpfung an. Fehlt die .NET 10 Desktop Runtime, lädt es sie einmalig in den
Unterordner `dotnet` des Programmordners, nur für BullBox.

**Aktualisieren:** BullBox sieht beim Start nach, höchstens einmal pro Woche. Auf der Startseite stehen oben rechts die Versionsnummer und ein Knopf. Gibt es eine neue Version, hat er einen Punkt:
Ein Klick zeigt beide Versionen, „Aktualisieren“ lädt die neue, installiert sie und startet BullBox neu. Sonst öffnet er dieses Projekt auf GitHub.
Sofort prüfen: Rechtsklick auf den Knopf → „Auf Updates prüfen“. Das Setup
noch einmal auszuführen geht auch. Voreinstellungen und Entwürfe bleiben erhalten.

**Deinstallieren:** *Einstellungen → Apps → Installierte Apps → BullBox*. Gespeicherte Entwürfe bleiben immer erhalten, die
Voreinstellungen nur, wenn du die Rückfrage mit „Nein“ beantwortest.

**Ohne Setup:** An jedem [Release](https://github.com/bullworks-at/BullBox/releases) hängt auch die einzelne `BullBox.exe`. Sie braucht die
installierte [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Auch sie aktualisiert
sich über den Knopf: Sie ersetzt sich in ihrem Ordner selbst und startet neu.

### Hinweis zu Windows SmartScreen

Windows warnt bei Programmen, die nicht mit einem gekauften Zertifikat signiert sind und noch selten heruntergeladen wurden.
Weiter geht es mit „Weitere Informationen“ → „Trotzdem ausführen“, im Browser mit „Beibehalten“. Lade das Setup nur von
der [Release-Seite](https://github.com/bullworks-at/BullBox/releases): Dort baut GitHub es automatisch aus dem Code dieses Repositorys
(`.github/workflows/release.yml`).

## Selbst bauen

Doppelklick auf `build.bat`. Die fertige EXE liegt danach in `publish\BullBox.exe`.
Nötig ist das .NET 10 SDK.

## Bedienung

| Ansicht | Maus |
|---|---|
| 2D-Plan | Mausrad zoomt, Ziehen verschiebt, Doppelklick passt ein |
| 3D-Ansicht | Klick wählt eine Fläche, Kante oder Rundung für den Chat aus, Ziehen dreht, Ziehen mit der rechten Taste verschiebt, Entf oder Rechtsklick entfernt eine markierte Zwischenwand, Mausrad zoomt, Doppelklick setzt zurück |
| Beide Ansichten | Mittlere Maustaste oder Leertaste + Ziehen verschiebt |
| Fußzeile | Zoom für die sichtbare Ansicht: „Ganzer Bildschirm“, „Seitenbreite“ (Strg+0), „100 %“ (Strg+1), Strg+Plus und Strg+Minus, Regler und Prozentfeld. Bei 100 % ist 1 mm etwa 1 mm am Bildschirm. Links stehen Meldungen, zum Beispiel wohin gespeichert wurde. |

„Bemaßung anzeigen“ blendet Innenmaße (blau), Außenmaße (orange) oder beide ein. „Messen“ zeigt den Abstand zwischen
zwei angeklickten Punkten; Ecken, Lochmitten und Kanten werden gefangen. Beides funktioniert im 2D-Plan und in der
3D-Ansicht und kommt nicht in den SVG-Export. Gemessen wird ohne Abbrandkorrektur.

Mit einer 3D-Maus von 3Dconnexion lassen sich beide Ansichten verschieben und zoomen, die 3D-Ansicht auch drehen. Dafür muss
3DxWare 10 installiert sein. Geschwindigkeit, Richtungen und Tasten kommen aus den Einstellungen von 3Dconnexion; dort
erscheint BullBox als eigene Anwendung, wenn es im Vordergrund ist.

Der SVG-Export ist im Maßstab 1:1: Schnittlinien schwarz (Gruppe „Schnitt“),
Schrift grau und als Kontur (Gruppe „Beschriftung“).

„Als STEP speichern“ schreibt das zusammengebaute 3D-Modell für Fusion 360 und andere CAD-Programme. Jede Platte ist
ein eigener Körper, Rundungen sind echte Zylinderflächen. Es gilt das Teilemaß in mm ohne Abbrand und Beschriftung.

## Schubladen-Organizer

Spalten zählen von links, Reihen von hinten. Alle Fachmaße sind lichte Weiten ohne Wände.

Über Breite, Tiefe und Höhe steht jeweils, wie das Maß gemeint ist:

- **fix innen** und **fix außen:** Das Innen- oder Außenmaß bleibt. Fächer mit freiem Maß (`*`) teilen sich den Platz, der nach Abzug der Wände bleibt.
- **variabel** (nur Breite und Tiefe): Das Maß gilt für die Fächer zusammen. Die Wände kommen dazu, die Größe folgt also den Fächern.

Die Maße stehen als Liste in den Feldern, zum Beispiel `50; *` oder `4x60; *`. In der Draufsicht im Detailbereich entfernt ein Klick ein Wandstück
oder setzt es wieder ein. In der 3D-Ansicht markiert ein Klick dasselbe Wandstück (mit Strg mehrere), Entf oder ein Rechtsklick darauf entfernt es. Im Chat geht dasselbe in Worten:

- „Erstelle einen Bereich von links weg, 50 mm über die ganze Länge.“
- „Erstelle von hinten weg 50 mm einen Steg, der nur in der ersten und zweiten Spalte ist.“
- „Erstelle von links weg 4 Spalten mit der Breite von 60 mm und 5 Reihen mit 40 mm.“
- „Entferne in der 3. Reihe die Wand zwischen der 2. und 3. Spalte.“

Der **Detailbereich** im Hauptbereich zeigt Draufsicht und Maße. Er lässt sich wie der Chat an der Titelzeile verschieben und an jeden Rand oder
links andocken, das Menü „…“ bietet dieselben Plätze. Ist er breiter als hoch, stehen Draufsicht und Maße nebeneinander, sonst untereinander.

Die Zwischenwände stecken mit Zinken im Boden und in den Außenwänden, die Schlitze dafür rechnet BullBox nach jeder Änderung neu. Endet eine
Zwischenwand an einer anderen, steckt sie auch dort mit Zinken. An Kreuzungen sind beide zur Hälfte geschlitzt: die Längswand oben, die
Querwand unten. Beim Zusammenbauen zuerst die endenden Wände seitlich einstecken, dann die Querwände von oben auf die Längswände setzen,
danach Boden und Außenwände anbringen. BullBox prüft, ob sich die Zwischenwände so zusammenstecken lassen. Würden sie sich gegenseitig
sperren, werden die betroffenen Verbindungen halb geschlitzt statt gezinkt.

## Entwürfe speichern

„Speichern“ (Strg+S) und „Speichern als“ (Strg+Umschalt+S) legen die Box als `.bullbox`-Datei ab, mit allen Maßen,
Ausschnitten, Material- und Zinkenwerten. Die letzten zwölf Entwürfe stehen mit einem 3D-Bild auf der Startseite. Voreinstellungen
von der Startseite gelten für neue Boxen, im Editor geänderte Werte nur für den offenen Entwurf.

## Chat mit Claude

Über dem 2D-Plan und der 3D-Ansicht kannst du die Box im Chat mit Claude anpassen. Nötig sind ein bezahltes
Claude-Abo (Pro oder höher) und Claude Code; Claude Desktop allein reicht nicht:

1. `winget install Anthropic.ClaudeCode`
2. In einem neuen Terminal `claude auth login`
3. BullBox neu starten

Dieselbe Anleitung mit kopierbaren Befehlen steht in den Voreinstellungen hinter dem Info-Symbol.

**Stellen anklicken:** Ein Klick in der 3D-Ansicht wählt eine Fläche, eine Kante oder eine Rundung aus, mit Strg auch mehrere. Sie wird
hervorgehoben und steht über dem Eingabefeld. Claude weiß dann, was „hier“ oder „diese Kante“ meint, zum Beispiel bei „Mach hier ein
10-mm-Loch“. Ein Klick daneben hebt die Auswahl auf.

Der Chat lässt sich an seiner Titelzeile verschieben: frei schwebend, an jeden Rand der Anzeige oder links unter
„Messen“. An den Ecken ändert man die Größe; angedockt und bis zu beiden Enden gezogen füllt
er den ganzen Rand. Das Menü „…“ bietet dieselben Plätze. Die Breite des linken Bereichs ändert man an dessen rechtem Rand,
helles oder dunkles Aussehen in den Voreinstellungen.

Im Chat lassen sich alle Maße und Zinkenwerte ändern und Ausschnitte in die Platten setzen: rechteckige Öffnungen
(auch mit runden Ecken, zum Beispiel Langlöcher) und runde Löcher. Läuft eine Öffnung aus der Platte heraus,
lassen sich auch die beiden Außenecken am Plattenrand einzeln abrunden: Ecke anklicken und zum Beispiel „mit 5 mm abrunden“ schreiben. Reicht eine Öffnung bis an den Rand, werden die Zinken der
Nachbarplatten dort aufgefüllt oder abgeschnitten; BullBox fragt im Chat nach, voreingestellt ist Auffüllen.
Seiten können auch ganz offen sein („oben offen“): Bei Außenmaßen werden die Zinkenausschnitte der Nachbarplatten
aufgefüllt, das Außenmaß bleibt. Bei Innenmaßen entfallen die Zinken, die Wände enden genau am Innenmaß.
Ausschnitte stehen links im Editor und können dort entfernt werden.

## Datenschutz

Das Mikrofon im Chat öffnet die Spracheingabe von Windows. Dabei verarbeitet Microsoft die Sprache, BullBox bekommt nur den
fertigen Text.

Im Chat gehen deine Nachricht, der bisherige Chat, die Werte der Box und die angeklickten Stellen an Claude, aber erst, wenn du sie absendest.

BullBox fragt beim Start höchstens einmal pro Woche oder nach „Auf Updates prüfen“ bei GitHub nach der neuesten Version. Übertragen werden dabei nur die
üblichen Verbindungsdaten und die installierte Versionsnummer. Geladen und installiert wird ein Update erst nach deinem Klick.

Sonst überträgt BullBox nichts.
Voreinstellungen liegen in `%AppData%\BullBox\settings.json`. Passwörter und
Zugriffstoken speichert BullBox nicht.

## Hochladen

`push.bat` arbeitet wie die von BullDeck: Vergleich mit GitHub samt Versionsnummern, neuere Änderungen auf Wunsch holen,
hochladen, danach auf Wunsch die Version erhöhen und ein Release veröffentlichen (dafür braucht es die GitHub CLI).
Bei jedem Release baut GitHub `BullBox-Setup.exe` und `BullBox.exe` und hängt sie nach einigen Minuten an.

## Design

BullBox verwendet die gemeinsame Vorlage `bullworks-design`. `build.bat` prüft bei jedem Bauen, ob sie sich
geändert hat: zuerst auf GitHub (höhere Version), dann im lokalen Ordner `bullworks-design` (jede Änderung am Inhalt).
Die Vorlage liegt danach als `Design/bullworks-design.css` im Projekt. BullBox liest daraus Farben, Schriften und
Rundungen für Hell und Dunkel. Steuerelemente, Fußzeile, Versionsnummer und Update-Dialog kommen ebenfalls aus der Vorlage und liegen in
`Design/wpf`. Diese Dateien nicht im Projekt ändern, `build.bat` ersetzt sie.

## Aufbau

| Ordner | Inhalt |
|---|---|
| `Assets` | Programmicon (ICO und SVG) |
| `Core` | Berechnung, Auswahl an der Box, Schnittplan, SVG, Voreinstellungen (ohne Oberfläche) |
| `Assistant` | Anfrage und Antwort, Anbindung von Claude |
| `installer` | Setup (Inno Setup) und das Laden von .NET 10 |
| `Design` | Designvorlage und ihre Umsetzung für WPF |
| `Views` | Startseite, Editor, Voreinstellungen, 2D, 3D, Chat |
