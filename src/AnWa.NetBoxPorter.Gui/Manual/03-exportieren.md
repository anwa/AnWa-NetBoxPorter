# Exportieren

„Exportieren …“ im Hauptfenster öffnet den Export für das gewählte Profil als Quelle.

## Endpunkte

Links steht der Baum der Endpunkte. Über dem Baum wählt „NetBox-Menü“ oder „API“ die Ansicht:

- **NetBox-Menü** zeigt die Objekttypen wie das Menü der NetBox-Oberfläche, zum Beispiel „Geräte › Gerätekomponenten › Schnittstellen“. Objekttypen, die das Menü nicht kennt, stehen unter „Weitere“.
- **API** zeigt die Apps der REST-API (`dcim`, `ipam`, …) mit ihren Endpunkten.

Beim Umschalten bleiben die Häkchen erhalten, und die Wahl wird für das nächste Mal gespeichert. Ein Häkchen an einem Menü, einer Gruppe oder einer App wählt alle Endpunkte darunter; persönliche Daten wie Lesezeichen oder Benachrichtigungen sind nur einzeln wählbar. Nicht exportierbar sind schreibgeschützte Endpunkte, Plugin-Endpunkte und `users.tokens`.

Die Endpunkte stammen aus dem OpenAPI-Schema der Instanz. Es wird je NetBox-Version zwischengespeichert; „Schema neu laden“ holt es neu.

## Filter

Ein Filter je Zeile, wie bei NetBox in der URL:

- `site=hq` gilt für alle gewählten Endpunkte, die diesen Filter kennen.
- `dcim.devices:status=active` gilt nur für einen Endpunkt.

Ein Filter, den kein gewählter Endpunkt kennt, ist ein Fehler. Endpunkte, die ihn nicht kennen, werden ungefiltert exportiert und mit einer Warnung gemeldet.

## Abhängigkeiten

„Abhängigkeiten mitexportieren“ nimmt jedes Objekt mit, auf das die Auswahl verweist, und die Objekte, auf die diese verweisen. Bei Geräten eines Standorts sind das zum Beispiel der Standort, seine Region, die Gerätetypen und ihre Hersteller, Rollen, Plattformen, Racks und VLANs. Benutzer, Gruppen und Berechtigungen werden nicht mitgenommen.

## Format und Ziel

YAML oder JSON, eine Datei oder ein Ordner mit einer Datei je Objekttyp. Die Datei enthält einen Kopf mit Programm- und NetBox-Version, Profilname, Zeit, Auswahl und Filtern, aber nie die URL oder den Token.

Das Ergebnis zeigt die Objekte je Typ, wie viele davon als Abhängigkeit dazukamen, und die Warnungen. Der Export läuft im Hintergrund und lässt sich abbrechen.
