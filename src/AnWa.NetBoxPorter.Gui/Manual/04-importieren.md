# Importieren

„Importieren …“ im Hauptfenster öffnet den Import mit dem gewählten Profil als **Ziel**. Der Import läuft in drei Schritten: Exportdatei laden, Plan erstellen, Plan übernehmen.

## Exportdatei laden

Oben eine Exportdatei („Datei …“) oder einen Ordner mit Exportdateien („Ordner …“) wählen. Aus einem Ordner werden alle `.json`-, `.yaml`- und `.yml`-Dateien gelesen. Nach der Auswahl wird geladen; nach einer Änderung des Pfads von Hand lädt „Laden“.

Danach steht unter dem Pfad, wie viele Dateien und Objekte geladen wurden und aus welchem Profil und welcher NetBox-Version sie stammen.

## Endpunkte

Links stehen die Objekttypen der geladenen Dateien mit der Zahl ihrer Objekte, wie beim [Export](03-exportieren.md) wahlweise nach dem NetBox-Menü oder nach API-Apps geordnet. Nur die angehakten Typen kommen in den Plan; am Anfang sind alle angehakt. „Alle“ und „Keine“ wählen alle oder keinen.

> Verweist ein Objekt auf ein Objekt eines nicht gewählten Typs, wird dieses nur im Ziel gesucht. Fehlt es dort, ist das Objekt im Plan ein Fehler.

## Modus

| Modus | Objekt fehlt im Ziel | Objekt gibt es schon |
|---|---|---|
| Neue anlegen und vorhandene ändern | anlegen | geänderte Felder ändern, sonst unverändert |
| Nur neue anlegen | anlegen | überspringen |
| Nur vorhandene ändern | überspringen | geänderte Felder ändern, sonst unverändert |

Jedes Objekt wird im Ziel über seinen natürlichen Schlüssel gesucht.

## Plan

„Plan erstellen“ vergleicht die gewählten Objekte mit dem Ziel. Dabei wird nichts geändert. Die Tabelle zeigt je Objekt den Schritt, die Aktion, den Typ, das Objekt und Details: geänderte Felder (`status: planned → active`), Felder für den zweiten Schritt und Fehlermeldungen. „Anzeigen“ filtert auf neue, geänderte und fehlerhafte Objekte, nur Fehler oder alle.

Die Reihenfolge folgt den Verweisen: Jedes Objekt kommt nach den Objekten, auf die es verweist. Zyklen, etwa ein Gerät, dessen primäre IP auf einer seiner eigenen neuen Schnittstellen liegt, werden in zwei Schritten aufgelöst: Das Feld wird nach dem Anlegen gesetzt.

Eine Änderung an Datei, Endpunkten oder Modus verwirft den Plan; er muss neu erstellt werden.

## Auswählen, was übernommen wird

Jedes Objekt, das angelegt oder geändert würde, hat in der Spalte „Übern.“ ein Häkchen; am Anfang sind alle gesetzt. „Alle übernehmen“ und „Keine übernehmen“ über der Tabelle setzen oder löschen alle.

Ein neues Objekt braucht die neuen Objekte, auf die es verweist, denn erst beim Anlegen bekommen sie ihre ID im Ziel. Deshalb gilt:

- Wer ein Objekt anhakt, hakt die neuen Objekte mit an, die es braucht.
- Wer ein neues Objekt abwählt, wählt die Objekte mit ab, die es brauchen.

Unter der Tabelle steht, wie viele Objekte ausgewählt sind und was mitgezogen wurde.

## Übernehmen

„Übernehmen“ schreibt die ausgewählten Objekte nach einer Rückfrage ins Ziel. Hat der Plan Fehler, geht das nur mit „Bei Fehlern im Plan die fehlerfreien Objekte trotzdem übernehmen“.

- Gleichartige Objekte, die nicht aufeinander verweisen, gehen gesammelt in einer Anfrage. Lehnt NetBox eine Sammelanfrage ab, werden ihre Objekte einzeln wiederholt, damit nur die abgelehnten scheitern.
- Komponenten, die NetBox beim Anlegen eines Geräts aus der Gerätevorlage erzeugt, werden nicht doppelt angelegt, sondern übernommen und geändert.
- Lehnt NetBox ein Objekt ab, scheitern auch die Objekte, die davon abhängen; alle anderen werden trotzdem importiert.
- „Abbrechen“ hält vor der nächsten Anfrage an.

Danach zeigt dieselbe Tabelle das Ergebnis je Objekt mit seiner ID im Ziel. „Protokoll speichern …“ schreibt das Ergebnis als JSON-Datei. Ein Import lässt sich gefahrlos wiederholen: Geschriebene Objekte werden dann gefunden und sind unverändert.
