# Grenzen und Fragen

## Was NetBoxPorter nicht kann

- Plugin-Endpunkte und Felder von Plugins werden ignoriert; installierte Plugins meldet der Verbindungstest als Warnung.
- Im Ziel wird nie etwas gelöscht, auch keine Objekte, die im Export fehlen.
- Datei-Uploads (Bilder von Gerätetypen, Bildanhänge) werden nicht exportiert.
- Tokens werden nie exportiert. Benutzer, Gruppen und Berechtigungen kommen nicht als Abhängigkeit mit, lassen sich aber ausdrücklich wählen.
- Auswahlwerte und Pflichtfelder prüft NetBox beim Schreiben, nicht der Plan.
- Der Plan zeigt das Ziel zum Zeitpunkt seiner Erstellung.

## Häufige Fragen

**Warum ist ein Objekt im Plan ein Fehler?** Meist fehlt ein Objekt, auf das es verweist, im Export und im Ziel, oder sein Schlüssel passt im Ziel auf mehrere Objekte. Die Details nennen den Grund. Abhilfe: mit „Abhängigkeiten mitexportieren“ erneut exportieren oder den fehlenden Endpunkt im Import anhaken.

**Warum wird ein Feld nicht übernommen?** Felder, die das Ziel nicht kennt, etwa aus einer neueren NetBox-Version, meldet der Plan einmal als Warnung und lässt sie weg.

**Kann ich einen Import wiederholen?** Ja. Schon geschriebene Objekte werden gefunden und sind unverändert; nur Fehlendes oder Geändertes wird geschrieben.

**Wo liegen Daten des Programms?** Die Profile in `%APPDATA%\AnWa\NetBoxPorter`, der Schema-Zwischenspeicher in `%LOCALAPPDATA%\AnWa\NetBoxPorter`. Die Umgebungsvariable `ANWA_NETBOXPORTER_DATA` ersetzt beide Orte durch einen eigenen Ordner. Die Daten bleiben bei Updates und bei der Deinstallation erhalten. Das Info-Fenster zeigt die genauen Pfade.
