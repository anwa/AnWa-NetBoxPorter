# Überblick

AnWa NetBoxPorter überträgt Daten zwischen NetBox-Instanzen. Er liest Objekte über die REST-API von NetBox, schreibt sie in JSON- oder YAML-Dateien und importiert diese Dateien in eine andere NetBox.

Verweise zwischen Objekten stehen in den Dateien nicht als numerische ID, sondern als **natürlicher Schlüssel**: ein Standort über seinen Slug, ein Gerät über Standort, Mandant und Namen, eine Schnittstelle über Gerät und Namen. IDs sind in jeder Instanz anders, die Schlüssel nicht. Deshalb lässt sich ein Export in jede Instanz importieren.

## Der Ablauf

1. Für jede NetBox-Instanz ein [Verbindungsprofil](02-profile.md) anlegen und die Verbindung testen.
2. In der Quelle [exportieren](03-exportieren.md): Endpunkte wählen, bei Bedarf filtern und die Abhängigkeiten mitnehmen.
3. Im Ziel [importieren](04-importieren.md): Exportdatei laden, Endpunkte wählen, Plan erstellen, prüfen und übernehmen.

Alles geht auch auf der [Kommandozeile](05-kommandozeile.md) mit `netbox-porter`. Anwendung und Kommandozeile nutzen dieselben Profile.

## Sicherheit

- NetBoxPorter löscht im Ziel nie etwas.
- Ein Plan ändert nichts. Erst „Übernehmen“ schreibt, und auch das erst nach einer Rückfrage.
- Tokens werden nur verschlüsselt gespeichert und erscheinen nie in Exportdateien, Protokollen oder Fehlermeldungen.

## Fenster und Bedienung

In der Titelleiste des Hauptfensters schaltet der Knopf mit dem Sonnen- oder Mondsymbol zwischen hellem, dunklem und dem Windows-Design um; die Wahl wird gespeichert. Das Buchsymbol oder **F1** öffnet dieses Handbuch, das Info-Symbol zeigt Version, Pfade und Lizenz.
