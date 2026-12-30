## Wie kommen Daten von einer NetBox in eine andere?

Du willst Geräte aus dem Testsystem in die Produktion übernehmen, zwei Instanzen zusammenführen oder einen Standort in eine neue NetBox umziehen? In jeder Instanz haben die Objekte andere IDs. AnWa NetBoxPorter liest sie über die REST-API, schreibt sie in JSON- oder YAML-Dateien und importiert diese in eine andere NetBox. Verweise stehen dort als natürliche Schlüssel, zum Beispiel ein Standort über seinen Slug. Deshalb passt ein Export zu jeder Instanz. Vor dem Import siehst du jede Änderung.

## Was das Programm kann

**Verbinden**

- **Verbindungsprofile:** Für jede NetBox ein Profil mit Adresse und Token. Dasselbe Profil kann Quelle und Ziel sein.
- **Verbindungstest:** Zeigt die Version der NetBox, installierte Plugins, den Benutzer, seine Gruppen und die ihm direkt zugewiesenen Berechtigungen.
- **Sicherer Zugang:** Tokens werden verschlüsselt gespeichert, alte und v2-Tokens. Das Zertifikat einer eigenen Zertifizierungsstelle lässt sich angeben. Für Testsysteme kannst du die Prüfung abschalten.

**Exportieren**

- **Objekttypen wählen:** Der Baum ist geordnet wie das Menü von NetBox oder wie die API. Du wählst ganze Bereiche oder einzelne Typen.
- **Filter:** Dieselben Filter wie in der API von NetBox, für alle gewählten Typen oder nur für einen.
- **Abhängigkeiten:** Nimmt auf Wunsch alles mit, worauf die Auswahl verweist, bei Geräten etwa Standort, Gerätetyp und Hersteller.
- **JSON oder YAML:** Als eine Datei oder als Ordner mit einer Datei je Objekttyp.

**Importieren**

- **Plan ohne Schreibzugriff:** Zeigt für jedes Objekt, ob es angelegt, geändert oder übersprungen wird oder einen Fehler hat, bei Änderungen jedes Feld mit altem und neuem Wert.
- **Drei Arten:** Neue anlegen und vorhandene ändern, nur neue anlegen oder nur vorhandene ändern.
- **Auswahl:** Du wählst Objekttypen und einzelne Objekte. Neue Objekte, die eines braucht, kommen von selbst mit.
- **Richtige Reihenfolge:** Jedes Objekt kommt nach denen, auf die es verweist. Verweise im Kreis, etwa die primäre IP-Adresse eines Geräts, setzt das Programm in einem zweiten Schritt.
- **Keine doppelten Komponenten:** Schnittstellen und andere Teile, die NetBox aus dem Gerätetyp erzeugt, werden angepasst statt ein zweites Mal angelegt.
- **Sammelanfragen:** Viele Objekte gehen in einer Anfrage zur NetBox. Lehnt sie eine ab, wiederholt das Programm die Objekte einzeln, damit nur die abgelehnten scheitern.
- **Ergebnis und Protokoll:** Zu jedem Objekt steht, was geschehen ist und welche ID es im Ziel hat. Das Protokoll speicherst du als JSON.

**Kommandozeile**

- **`netbox-porter`** verwaltet und testet Profile, exportiert, plant und importiert, auch in Skripten: mit JSON-Ausgabe, festen Exitcodes und ohne Rückfrage, wenn du es willst. Ohne `--apply` schreibt ein Import nichts.
- **Endpunkte und Schema:** Listet die exportierbaren Endpunkte einer Instanz auf und speichert ihr API-Schema.
- **Gemeinsame Profile:** Fenster und Kommandozeile verwenden dieselben Profile und Einstellungen. Einzelne Objekte wählst du nur im Fenster aus.

**Außerdem**

- **Deutsch und Englisch**, im Programm umschaltbar, im Fenster wie auf der Kommandozeile.
- **Handbuch im Programm:** F1 öffnet das passende Thema, mit Suche im ganzen Text.
- **Helles und dunkles Design**, auf Wunsch nach der Einstellung von Windows.

## Erste Schritte

1. Lade das Setup herunter und starte es. Du brauchst Windows 10 oder 11 (x64) und Administratorrechte; .NET ist enthalten. Das Setup ist nicht signiert, deshalb warnt Windows vor einem unbekannten Herausgeber. Vergleiche die Prüfsumme auf dieser Seite.
2. Erstelle in jeder NetBox einen API-Token. Für den Export reichen Leserechte, der Import braucht Schreibrechte für die importierten Objekttypen.
3. Lege für Quelle und Ziel je ein Profil an und teste die Verbindung.
4. Exportiere aus der Quelle, lade die Datei im Ziel, erstelle den Plan, prüfe ihn und übernimm ihn.

Auf der Kommandozeile sieht das so aus:

```text
netbox-porter export -p prod -s dcim.devices,dcim.interfaces -f site=berlin --with-dependencies -o berlin.yaml
netbox-porter import -p lab -i berlin.yaml --details
netbox-porter import -p lab -i berlin.yaml --apply
```

Eine neuere Version ersetzt die installierte und behält deine Profile und Einstellungen.

## Daten und Netzwerk

- Profile und Einstellungen liegen in `%APPDATA%\AnWa\NetBoxPorter`, zwischengespeicherte API-Schemas in `%LOCALAPPDATA%\AnWa\NetBoxPorter`. Beides bleibt beim Deinstallieren erhalten.
- Die Tokens sind mit Windows verschlüsselt. Nur dein Benutzer auf diesem Computer kann sie lesen. In Exportdateien, Protokollen und Fehlermeldungen stehen sie nie.
- Das Programm verbindet sich nur mit den NetBox-Instanzen aus deinen Profilen. Links öffnet dein Browser.
- Exportdateien enthalten, was in den Objekten steht, auch Kommentare und Kontaktdaten. Gib sie entsprechend vorsichtig weiter.

## Grenzen

- Quelle und Ziel brauchen NetBox 4.5 oder neuer. Daten von Plugins werden nicht übertragen.
- Im Ziel wird nie etwas gelöscht, auch keine Objekte, die im Export fehlen.
- Einen Import kann das Programm nicht rückgängig machen. Was geändert wurde, zeigt das Änderungsprotokoll von NetBox.
- Ein Objekt, das im Ziel umbenannt wurde, gilt als neu.
- Dateien wie Bilder von Gerätetypen und Bildanhänge sowie API-Tokens werden nicht exportiert.
- Ob Pflichtfelder und Auswahlwerte stimmen, prüft NetBox erst beim Schreiben, nicht der Plan.
