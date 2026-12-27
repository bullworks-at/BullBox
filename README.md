# BullBox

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

Für BullBox habe ich mich von [boxes.hackerspace-bamberg.de](https://boxes.hackerspace-bamberg.de/) inspirieren lassen.
Der Programmcode ist eigenständig geschrieben.

„Zinken zum Abschleifen“ gibt es bei beiden Kisten: Alle Zinken werden 0,3 mm länger und nach dem Kleben bündig geschliffen.

## Bauen und starten

Doppelklick auf `build.bat`. Die fertige EXE liegt danach in `publish\BullBox.exe`.
Nötig ist das .NET 10 SDK.

## Bedienung

| Ansicht | Maus |
|---|---|
| 2D-Plan | Mausrad zoomt, Ziehen verschiebt, Doppelklick passt ein |
| 3D-Ansicht | Ziehen dreht, Ziehen mit der rechten Taste verschiebt, Mausrad zoomt, Doppelklick setzt zurück |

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

Der Chat lässt sich an seiner Titelzeile verschieben: frei schwebend, an jeden Rand der Anzeige oder links unter
„Messen“. An den Ecken ändert man die Größe; angedockt und bis zu beiden Enden gezogen füllt
er den ganzen Rand. Das Menü „…“ bietet dieselben Plätze. Die Breite des linken Bereichs ändert man an dessen rechtem Rand,
helles oder dunkles Aussehen in den Voreinstellungen.

Im Chat lassen sich alle Maße und Zinkenwerte ändern und Ausschnitte in die Platten setzen: rechteckige Öffnungen
(auch mit runden Ecken, zum Beispiel Langlöcher) und runde Löcher. Reicht eine Öffnung bis an den Rand, werden die Zinken der
Nachbarplatten dort aufgefüllt oder abgeschnitten; BullBox fragt im Chat nach, voreingestellt ist Auffüllen.
Seiten können auch ganz offen sein („oben offen“): Bei Außenmaßen werden die Zinkenausschnitte der Nachbarplatten
aufgefüllt, das Außenmaß bleibt. Bei Innenmaßen entfallen die Zinken, die Wände enden genau am Innenmaß.
Ausschnitte stehen links im Editor und können dort entfernt werden.

## Datenschutz

Das Mikrofon im Chat öffnet die Spracheingabe von Windows. Dabei verarbeitet Microsoft die Sprache, BullBox bekommt nur den
fertigen Text.

BullBox überträgt nur etwas, wenn du im Chat eine Nachricht sendest: deine Nachricht, den
bisherigen Chat und die Werte der Box, und zwar an Claude.
Voreinstellungen liegen in `%AppData%\BullBox\settings.json`. Passwörter und
Zugriffstoken speichert BullBox nicht.

## Hochladen

`push.bat` arbeitet wie die von BullDeck: Vergleich mit GitHub samt Versionsnummern, neuere Änderungen auf Wunsch holen,
hochladen, danach auf Wunsch die Version erhöhen und ein Release mit der EXE veröffentlichen (dafür braucht es die GitHub CLI).

## Design

BullBox verwendet die gemeinsame Vorlage `bullworks-design`. `build.bat` prüft bei jedem Bauen, ob sie sich
geändert hat: zuerst auf GitHub (höhere Version), dann im lokalen Ordner `bullworks-design` (jede Änderung am Inhalt).
Die Vorlage liegt danach als `Design/bullworks-design.css` im Projekt. BullBox liest daraus Farben, Schriften und
Rundungen für Hell und Dunkel. Die Steuerelemente dazu stehen in `Design/Theme.xaml`.

## Aufbau

| Ordner | Inhalt |
|---|---|
| `Assets` | Programmicon (ICO und SVG) |
| `Core` | Berechnung, Schnittplan, SVG, Voreinstellungen (ohne Oberfläche) |
| `Assistant` | Anfrage und Antwort, Anbindung von Claude |
| `Design` | Designvorlage und ihre Umsetzung für WPF |
| `Views` | Startseite, Editor, Voreinstellungen, 2D, 3D, Chat |
