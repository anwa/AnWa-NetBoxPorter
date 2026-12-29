# Handbuch AnWa NetBoxPorter

AnWa NetBoxPorter überträgt Daten zwischen NetBox-Instanzen. Er liest Objekte über die REST-API von NetBox, schreibt sie in JSON- oder YAML-Dateien und importiert diese Dateien in eine andere NetBox.

Verweise zwischen Objekten stehen in den Dateien nicht als numerische ID, sondern als natürlicher Schlüssel: ein Standort über seinen Slug, ein Gerät über Standort, Mandant und Namen, eine Schnittstelle über Gerät und Namen. IDs sind in jeder Instanz anders, die Schlüssel nicht. Deshalb lässt sich ein Export in jede Instanz importieren.

> Ein Import ändert die Ziel-NetBox, und NetBoxPorter kann ihn nicht rückgängig machen. Sichere die Datenbank des Ziels vor einem großen Import und prüfe den Plan. Gelöscht wird im Ziel nie etwas.

## Inhalt

- [Installation](#installation)
- [Der Ablauf](#der-ablauf)
- [Fenster und Bedienung](#fenster-und-bedienung)
- [Verbindungsprofile](#verbindungsprofile)
- [Exportieren](#exportieren)
- [Importieren](#importieren)
- [Was geändert und gelöscht wird](#was-geändert-und-gelöscht-wird)
- [Kommandozeile](#kommandozeile)
- [Daten und Einstellungen](#daten-und-einstellungen)
- [Grenzen](#grenzen)
- [Wenn etwas nicht klappt](#wenn-etwas-nicht-klappt)

## Installation

Lade `AnWaNetBoxPorter-Setup-X.Y.Z.msi` von den [Releases](https://github.com/anwa/AnWa-NetBoxPorter/releases/latest) und führe die Datei aus. Das Programm läuft unter Windows 10 und 11 (x64) und bringt .NET mit. Das Setup installiert für alle Benutzer des Rechners; Windows fragt deshalb nach Administratorrechten.

Installiert werden die Windows-Anwendung mit einem Eintrag im Startmenü und die [Kommandozeile](#kommandozeile). Eine neuere Version ersetzt die installierte. Profile und Einstellungen bleiben erhalten, auch bei der Deinstallation.

## Der Ablauf

1. Für jede NetBox-Instanz ein [Verbindungsprofil](#verbindungsprofile) anlegen und die Verbindung testen.
2. In der Quelle [exportieren](#exportieren): Objekttypen wählen, bei Bedarf filtern und die Abhängigkeiten mitnehmen.
3. Im Ziel [importieren](#importieren): Exportdatei laden, Plan erstellen, prüfen und übernehmen.

Alles geht auch auf der [Kommandozeile](#kommandozeile). Anwendung und Kommandozeile nutzen dieselben Profile.

## Fenster und Bedienung

![Hauptfenster mit zwei Profilen und einem erfolgreichen Verbindungstest](images/main.de.png)

Das Hauptfenster zeigt links die Profile und rechts das gewählte Profil mit dem Verbindungstest. In der Titelleiste stehen vier Knöpfe:

- Das Design wechselt zwischen der Windows-Einstellung, hell und dunkel. Am Anfang gilt die Windows-Einstellung.
- Die Sprache wechselt zwischen Deutsch und Englisch, auch für die Kommandozeile. Am Anfang ist sie Deutsch. Fenster für Export und Import müssen dafür geschlossen sein.
- Das Fragezeichen öffnet dieses Handbuch.
- Das Info-Symbol zeigt Version, Ordner und Lizenz.

Design und Sprache werden gespeichert.

`F1` öffnet das Handbuch in jedem Fenster, auch in Dialogen, und zwar bei dem Thema, zu dem das Feld mit dem Eingabefokus gehört. Im Handbuch springt `Strg+F` in die Suche, `Alt+Pfeil links` geht nach einem Link zurück und `Esc` schließt das Fenster. Die Suche findet Themen, die alle eingegebenen Wörter enthalten.

## Verbindungsprofile

Ein Profil beschreibt eine NetBox-Instanz: ihre Adresse, den API-Token und die Art der Verbindung. Dasselbe Profil kann Quelle eines Exports und Ziel eines Imports sein.

- **Neu** legt ein Profil an.
- **Bearbeiten** oder ein Doppelklick ändert das gewählte Profil.
- **Entfernen** löscht das Profil mit seinem gespeicherten Token nach einer Rückfrage. Das lässt sich nicht rückgängig machen; die NetBox selbst bleibt unberührt.

### Profil anlegen und ändern

![Dialog zum Anlegen eines Profils](images/profile.de.png)

| Feld | Bedeutung |
|---|---|
| **Name** | Eindeutiger Name aus Buchstaben, Ziffern, Punkt, Binde- und Unterstrich |
| **Basis-URL** | Zum Beispiel `https://netbox.example.com`; ein `/api` am Ende wird entfernt |
| **API-Token** | Alter Token (40 Zeichen) oder v2-Token (`nbt_…`); das Format wird erkannt |
| **TLS-Zertifikat nicht prüfen (nur für Testsysteme)** | Schaltet die Prüfung des Zertifikats ab; am Anfang ist sie an |
| **Eigenes CA-Zertifikat (optional, PEM oder DER)** | Zertifikat einer eigenen Zertifizierungsstelle, der das Programm vertrauen soll |
| **Timeout in Sekunden (optional, Standard 30)** | Wartezeit je Anfrage, 1 bis 3600 Sekunden |

Beim Bearbeiten behält ein leeres Tokenfeld den gespeicherten Token.

Für einen Export reicht ein Token mit Leserechten. Ein Import braucht Schreibrechte für die importierten Objekttypen. Der Token wird verschlüsselt gespeichert und erscheint nie in Exportdateien, Protokollen oder Fehlermeldungen.

> Mit unverschlüsseltem `http://` gehen Token und Daten im Klartext über das Netz. Ohne Zertifikatsprüfung kann sich ein anderer Server als deine NetBox ausgeben. Beides ist erlaubt, aber nur für Testsysteme gedacht; das Programm warnt davor.

### Verbindung testen

**Verbindung testen** liest die Version der NetBox, die installierten Plugins, den Benutzer des Tokens, seine Gruppen und die ihm direkt zugewiesenen Berechtigungen. Der Test ändert nichts. NetBox 4.5 oder neuer ist nötig.

Ob der Benutzer Superuser ist und ob der Token schreiben darf, gibt die API nicht preis. Ein bestandener Test heißt deshalb nicht, dass ein Import alle Rechte hat.

## Exportieren

![Exportfenster mit gewählten Objekttypen, Filter und Ergebnis](images/export.de.png)

**Exportieren …** im Hauptfenster öffnet den Export mit dem gewählten Profil als Quelle. Wähle links die Objekttypen, rechts Filter, Format und Ziel und starte mit **Exportieren**. Ein Export liest nur; in der NetBox ändert er nichts.

Der Export läuft im Hintergrund. **Abbrechen** beendet ihn, ohne eine Datei zu schreiben. Danach zeigt das Fenster die Zahl der Objekte je Typ, wie viele davon als Abhängigkeit dazukamen, und die Warnungen.

### Objekttypen wählen

Links steht der Baum der Objekttypen in einer von zwei Ansichten:

- **NetBox-Menü** ordnet sie wie das Menü der NetBox-Oberfläche. Was das Menü nicht kennt, steht unter **Weitere**.
- **API** ordnet sie nach den Apps der REST-API (`dcim`, `ipam`, …) und ihren Endpunkten.

Beim Umschalten bleiben die Häkchen erhalten, und die Ansicht wird gespeichert. Ein Häkchen an einem Menü, einer Gruppe oder einer App wählt alle Objekttypen darunter. Persönliche Daten wie Lesezeichen oder Benachrichtigungen sind nur einzeln wählbar. API-Tokens, Plugin-Endpunkte und Endpunkte, die man nur lesen kann, fehlen in der Liste.

Die Liste stammt aus dem API-Schema der Instanz, das je NetBox-Version zwischengespeichert wird. **Schema neu laden** holt es neu, **Auswahl leeren** entfernt alle Häkchen.

### Filter

Ein Filter je Zeile, mit denselben Namen wie in der API von NetBox. Ohne Filter werden alle Objekte der gewählten Typen exportiert.

- `site=hq` gilt für alle gewählten Endpunkte, die diesen Filter kennen.
- `dcim.devices:status=active` gilt nur für einen Endpunkt.

> Endpunkte, die einen Filter nicht kennen, werden ungefiltert exportiert; das Programm meldet das als Warnung. Kennt kein gewählter Endpunkt den Filter, ist das ein Fehler.

### Abhängigkeiten

**Abhängigkeiten mitexportieren (alle Objekte, auf die die Auswahl verweist)** nimmt auch die Objekte mit, auf die diese wieder verweisen. Bei Geräten sind das zum Beispiel der Standort, seine Region, der Gerätetyp und sein Hersteller. Am Anfang ist die Option aus.

Ohne diese Option enthält die Datei nur die Schlüssel der Objekte, auf die verwiesen wird. Der Import findet sie dann nur, wenn es sie im Ziel schon gibt. Benutzer, Gruppen und Berechtigungen kommen nie als Abhängigkeit mit; wähle sie bei Bedarf ausdrücklich.

### Format und Ziel

Wähle **YAML** oder **JSON** und dazu **Eine Datei** oder **Ordner, eine Datei je Typ**. Am Anfang sind YAML und eine Datei gewählt.

Die Datei nennt am Anfang Programm- und NetBox-Version, Profilname, Zeit, Auswahl und Filter, aber nie die Adresse oder den Token. Was in den Objekten steht, zum Beispiel Kommentare und Kontaktdaten, steht auch in der Datei.

> Eine vorhandene Zieldatei wird ohne Rückfrage überschrieben, wenn der Pfad von Hand eingegeben ist. In einem Zielordner bleiben Dateien anderer Objekttypen aus früheren Exporten liegen; nimm für jeden Export einen leeren Ordner, sonst liest der Import sie mit.

## Importieren

![Importfenster mit einem Plan, in dem Objekte neu sind und geändert werden](images/import-plan.de.png)

**Importieren …** im Hauptfenster öffnet den Import mit dem gewählten Profil als Ziel. Der Import läuft in drei Schritten: Exportdatei laden, Plan erstellen, Plan übernehmen. Erst der letzte Schritt schreibt in die NetBox.

### Exportdatei laden

Wähle oben eine Exportdatei mit **Datei …** oder einen Ordner mit **Ordner …**. Aus einem Ordner werden alle Dateien mit der Endung `.json`, `.yaml` oder `.yml` gelesen. Nach der Auswahl wird sofort geladen; einen von Hand geänderten Pfad lädt **Laden**.

Unter dem Pfad steht dann, wie viele Dateien und Objekte geladen wurden und aus welchem Profil und welcher NetBox-Version sie stammen.

### Objekttypen für den Import

Links stehen die Objekttypen der geladenen Dateien mit der Zahl ihrer Objekte, wie beim [Export](#objekttypen-wählen) nach dem NetBox-Menü oder nach der API geordnet. Nur die angehakten kommen in den Plan; am Anfang sind es alle. **Alle** und **Keine** setzen oder entfernen alle Häkchen.

> Verweist ein Objekt auf ein Objekt eines nicht gewählten Typs, wird dieses nur im Ziel gesucht. Fehlt es dort, ist das Objekt im Plan ein Fehler.

### Modus

| Modus | Objekt fehlt im Ziel | Objekt gibt es schon |
|---|---|---|
| **Neue anlegen und vorhandene ändern** | anlegen | abweichende Felder ändern |
| **Nur neue anlegen** | anlegen | überspringen |
| **Nur vorhandene ändern** | überspringen | abweichende Felder ändern |

Am Anfang ist der erste Modus gewählt. Er überschreibt im Ziel jedes Feld, das vom Export abweicht. Sollen vorhandene Objekte bleiben, wie sie sind, wähle **Nur neue anlegen**.

Jedes Objekt wird im Ziel über seinen natürlichen Schlüssel gesucht. Ein Objekt, das im Ziel umbenannt wurde, gilt deshalb als neu.

### Plan erstellen und lesen

**Plan erstellen** vergleicht die gewählten Objekte mit dem Ziel und ändert dabei nichts. Die Tabelle zeigt je Objekt:

- **Schritt**: die Reihenfolge. Jedes Objekt kommt nach den Objekten, auf die es verweist.
- **Aktion**: **Neu**, **Ändern**, **Unverändert**, **Übersprungen** oder **Fehler**.
- **Typ** und **Objekt**.
- **Details**: die geänderten Felder mit altem und neuem Wert, zum Beispiel `status: planned → active`, und die Fehlermeldungen.

**Anzeigen** filtert die Tabelle: **Neu, Ändern und Fehler**, **Nur Fehler** oder **Alle Objekte**.

Verweisen Objekte im Kreis aufeinander, etwa ein Gerät auf seine primäre IP-Adresse und diese auf eine Schnittstelle des Geräts, wird das Feld in einem zweiten Schritt gesetzt.

Eine Änderung an Datei, Objekttypen oder Modus verwirft den Plan. Er zeigt das Ziel zum Zeitpunkt seiner Erstellung; erstelle ihn neu, wenn sich dort inzwischen etwas geändert hat.

### Objekte auswählen

Jedes Objekt, das angelegt oder geändert würde, hat in der Spalte **Übern.** ein Häkchen; am Anfang sind alle gesetzt. **Alle übernehmen** und **Keine übernehmen** setzen oder entfernen alle.

Ein neues Objekt braucht die neuen Objekte, auf die es verweist. Deshalb gilt:

- Wer ein Objekt anhakt, hakt die neuen Objekte mit an, die es braucht.
- Wer ein neues Objekt abwählt, wählt die Objekte mit ab, die es brauchen.

Über der Tabelle steht, wie viele Objekte ausgewählt sind und was dabei mitgezogen wurde.

### Plan übernehmen

**Übernehmen** schreibt die ausgewählten Objekte nach einer Rückfrage ins Ziel.

> Das lässt sich nicht rückgängig machen. Welche Felder NetBoxPorter geändert hat, zeigt danach das Änderungsprotokoll von NetBox.

Hat der Plan Fehler, ist die Schaltfläche gesperrt. Mit **Bei Fehlern im Plan die fehlerfreien Objekte trotzdem übernehmen** werden die fehlerhaften Objekte ausgelassen und alle anderen importiert. Am Anfang ist die Option aus.

- Gleichartige Objekte gehen gesammelt in einer Anfrage. Lehnt NetBox sie ab, werden ihre Objekte einzeln wiederholt, damit nur die abgelehnten scheitern.
- Komponenten, die NetBox beim Anlegen eines Geräts aus dem Gerätetyp erzeugt, werden nicht doppelt angelegt, sondern angepasst.
- Lehnt NetBox ein Objekt ab, scheitern auch die Objekte, die davon abhängen; alle anderen werden trotzdem importiert.
- **Abbrechen** hält vor der nächsten Anfrage an. Was bis dahin geschrieben ist, bleibt im Ziel.

### Ergebnis und Protokoll

![Ergebnis eines Imports mit den IDs der angelegten Objekte](images/import-result.de.png)

Nach dem Import zeigt dieselbe Tabelle je Objekt das Ergebnis und seine ID im Ziel. **Protokoll speichern …** schreibt das Ergebnis als JSON-Datei; das geht nur, solange das Fenster offen ist.

Ein Import lässt sich wiederholen: Schon geschriebene Objekte werden gefunden und sind dann unverändert.

## Was geändert und gelöscht wird

| Aktion | Wirkung |
|---|---|
| Verbindung testen, exportieren, Plan erstellen | Liest nur; keine NetBox wird geändert |
| Plan übernehmen | Legt Objekte im Ziel an und überschreibt abweichende Felder; nicht rückgängig zu machen |
| Export in eine vorhandene Datei | Überschreibt die Datei |
| Profil entfernen | Löscht das Profil und seinen Token auf diesem Rechner; nicht rückgängig zu machen |

NetBoxPorter löscht in NetBox nie ein Objekt, auch keines, das im Export fehlt.

## Kommandozeile

Das Setup nimmt `netbox-porter` in den Systempfad auf; in jedem neu geöffneten Terminal steht der Befehl zur Verfügung. `netbox-porter --help` und `netbox-porter import --help` zeigen die Optionen.

### Beispiel

```text
netbox-porter profile add --name prod --url https://netbox.example.com
netbox-porter profile add --name lab --url https://netbox-lab.example.com
netbox-porter profile test lab

netbox-porter export -p prod -s dcim.devices,dcim.interfaces -f site=hq --with-dependencies -o hq.yaml

netbox-porter import -p lab -i hq.yaml --details
netbox-porter import -p lab -i hq.yaml --apply --log hq-import.json
```

Den Token fragt `profile add` verdeckt ab. Gib ihn nicht mit `--token` an: Er landet sonst im Verlauf der Shell. Für Skripte gibt es `--token-stdin`.

### Befehle

| Befehl | Zweck |
|---|---|
| `profile list`, `add`, `edit`, `remove`, `test` | Profile verwalten und testen |
| `endpoints` | Exportierbare Endpunkte einer Instanz auflisten |
| `schema` | API-Schema einer Instanz in eine Datei speichern |
| `export` | Objekte exportieren |
| `import` | Plan zeigen; mit `--apply` ausführen |
| `language` | Sprache anzeigen oder mit `language en` und `language de` speichern, auch für die Windows-Anwendung |

- `import` schreibt ohne `--apply` nichts. Mit `--apply` fragt es nach; `--yes` schaltet die Rückfrage ab.
- `--skip-errors` übernimmt die fehlerfreien Objekte, auch wenn der Plan Fehler hat.
- Die Kommandozeile übernimmt immer den ganzen Plan; einzelne Objekte wählen kann nur das Fenster.
- `--json` gibt das Ergebnis als JSON aus.
- `--language en` gilt nur für einen Aufruf.

### Exitcodes

| Code | Bedeutung |
|---|---|
| 0 | Erfolg |
| 1 | Unerwarteter Fehler |
| 2 | Ungültige Eingabe: Option, Profil, Wert, Endpunkt, Filter oder nicht schreibbare Datei |
| 3 | NetBox nicht nutzbar: keine Verbindung, TLS, Zeitüberschreitung, Token abgelehnt, Version zu alt |
| 4 | Der Importplan enthält Fehler |
| 5 | Ein Import mit `--apply` ist für einige Objekte gescheitert oder wurde abgebrochen |

## Daten und Einstellungen

| Was | Wo |
|---|---|
| Profile, Design, Sprache | `%APPDATA%\AnWa\NetBoxPorter\settings.json` |
| Zwischengespeicherte API-Schemas | `%LOCALAPPDATA%\AnWa\NetBoxPorter` |

Das Info-Fenster zeigt die genauen Pfade. Der Token ist mit Windows (DPAPI) für den angemeldeten Benutzer verschlüsselt: Nur dieser Benutzer auf diesem Rechner kann ihn entschlüsseln. Wer die Datei auf einen anderen Rechner kopiert, muss die Tokens dort neu eingeben.

Die Umgebungsvariable `ANWA_NETBOXPORTER_DATA` ersetzt beide Orte durch einen eigenen Ordner, zum Beispiel für Versuche ohne die echten Profile. Sie gilt für die Anwendung und die Kommandozeile. Auch dort sind die Tokens verschlüsselt.

## Grenzen

- Plugin-Endpunkte werden ignoriert; installierte Plugins meldet der Verbindungstest als Hinweis.
- Dateien wie Bilder von Gerätetypen und Bildanhänge werden nicht exportiert.
- API-Tokens werden nie exportiert.
- Auswahlwerte und Pflichtfelder prüft NetBox erst beim Schreiben, nicht der Plan.

## Wenn etwas nicht klappt

Meldungen nennen den Grund. **Verbindung testen** im Hauptfenster zeigt zuerst, ob die NetBox erreichbar ist und den Token annimmt.

### Ein Objekt ist im Plan ein Fehler

Meist fehlt ein Objekt, auf das es verweist, im Export und im Ziel, oder sein Schlüssel passt im Ziel auf mehrere Objekte. Die Details nennen den Grund. Exportiere noch einmal mit [Abhängigkeiten](#abhängigkeiten) oder hake den fehlenden Objekttyp im Import an.

### Ein Feld wird nicht übernommen

Felder, die das Ziel nicht kennt, etwa aus einer neueren NetBox-Version, meldet der Plan einmal als Warnung und lässt sie weg.

### Der gespeicherte Token kann nicht entschlüsselt werden

Die Einstellungsdatei stammt von einem anderen Windows-Benutzer oder Rechner. Bearbeite das Profil und gib den Token neu ein.

### Das TLS-Zertifikat ist nicht vertrauenswürdig

Verwendet deine NetBox ein Zertifikat einer eigenen Zertifizierungsstelle, gib deren Zertifikat im [Profil](#profil-anlegen-und-ändern) an. Die Prüfung abzuschalten ist nur für Testsysteme gedacht.
