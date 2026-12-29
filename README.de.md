# AnWa NetBoxPorter

[English](README.md) | **Deutsch**

AnWa NetBoxPorter überträgt Daten zwischen NetBox-Instanzen. Es liest Objekte über die REST-API von NetBox, schreibt sie in JSON- oder YAML-Dateien und importiert diese Dateien in eine andere NetBox. Verweise zwischen Objekten stehen als natürliche Schlüssel in der Datei (zum Beispiel ein Standort mit seinem Slug) statt als numerische IDs, weil sich IDs zwischen Instanzen unterscheiden.

Es gibt eine Kommandozeile (`netbox-porter`) und eine Windows-Anwendung (`NetBoxPorter`). Die Oberfläche gibt es auf Deutsch (Standard) und Englisch. Das [Handbuch](docs/manual/manual.de.md) ist auch in der Anwendung enthalten.

## Funktionen

- Verbindungsprofile mit Tokens, die für den Windows-Benutzer verschlüsselt sind, Legacy- und v2-Tokens, Verbindungstest mit Version, Plugins und Berechtigungen.
- Export von Apps, Endpunkten oder Objekttypen in eine JSON- oder YAML-Datei oder einen Ordner, mit NetBox-Filtern und auf Wunsch mit allen Objekten, auf die die Auswahl verweist.
- Verweise als natürliche Schlüssel (ein Standort mit seinem Slug, ein Gerät mit Standort, Mandant und Name, …), sodass sich ein Export in jede Instanz importieren lässt.
- Importplan ohne Schreiben: Jedes Objekt wird über seinen natürlichen Schlüssel zugeordnet und angelegt, mit Feldvergleich geändert, unverändert gelassen oder übersprungen (`create-only`, `upsert`, `update-only`); fehlende Verweise sind Fehler; die Reihenfolge folgt den Verweisen, Zyklen werden in zwei Schritten aufgelöst.
- Import mit Sammelanfragen und Rückfall auf Einzelanfragen, Übernahme der Komponenten, die NetBox aus den Vorlagen der Gerätetypen anlegt, Ergebnis je Objekt und als Protokolldatei.
- Alles in der Kommandozeile und in der Windows-Anwendung.

Unterstützte NetBox-Versionen: 4.5 und neuer, als Quelle und als Ziel. Plugin-Endpunkte werden nicht unterstützt. NetBoxPorter löscht nie Objekte im Ziel. Die Änderungen jeder Version stehen in [CHANGELOG.md](CHANGELOG.md) (englisch).

## Voraussetzungen

- Windows 10 oder 11 (x64). Tokens werden mit Windows DPAPI verschlüsselt gespeichert; auf anderen Plattformen lassen sich keine Tokens speichern.
- Die MSI braucht keine eigene .NET-Installation. Zum Bauen aus dem Quellcode ist das .NET 11 SDK nötig.
- Ein API-Token von NetBox. Für einen Export reicht ein Token mit Leserechten; ein Import braucht Schreibrechte für die importierten Objekttypen.

## Installation

Ab Version 0.4.0 erscheint jede Nebenversion auf GitHub (https://github.com/anwa/AnWa-NetBoxPorter/releases) mit der MSI `AnWaNetBoxPorter-Setup-X.Y.Z.msi` und ihrem SHA-256. Die MSI installiert für den ganzen Rechner nach `C:\Program Files\AnWa NetBoxPorter`:

- die Windows-Anwendung `NetBoxPorter.exe` mit einer Verknüpfung im Startmenü,
- die Kommandozeile im Unterordner `cli`, den das Setup an den Systempfad `PATH` anhängt, sodass `netbox-porter` in jedem neu geöffneten Terminal läuft.

Beide bringen .NET mit. Eine neuere MSI ersetzt die installierte Version; die Profile in `%APPDATA%\AnWa\NetBoxPorter` und der Schema-Cache in `%LOCALAPPDATA%\AnWa\NetBoxPorter` bleiben erhalten, auch bei der Deinstallation. Wie die MSI gebaut wird, steht in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) (englisch).

## Schnellstart

```powershell
# 1. Ein Profil je Instanz; der Token wird verdeckt abgefragt.
netbox-porter profile add --name prod --url https://netbox.example.com
netbox-porter profile add --name lab --url https://netbox-lab.example.com
netbox-porter profile test lab

# 2. Geräte und Schnittstellen eines Standorts mit allem exportieren, worauf sie verweisen.
netbox-porter export -p prod -s dcim.devices,dcim.interfaces -f site=hq --with-dependencies -o hq.yaml

# 3. Ansehen, was ein Import in lab tun würde, dann ausführen.
netbox-porter import -p lab -i hq.yaml --details
netbox-porter import -p lab -i hq.yaml --apply --log hq-import.json
```

In der Windows-Anwendung sind das „Neu“ (Profil), „Exportieren …“ und „Importieren …“ mit „Plan erstellen“ und „Übernehmen“.

## Bauen

```text
dotnet build AnWa.NetBoxPorter.slnx
dotnet test
```

Die normalen Tests verbinden sich nie mit einer NetBox. Die Integrationstests laufen gegen eine echte Testinstanz, und nur dann, wenn die Umgebungsvariable `NETBOXPORTER_IT_PROFILE` ein vorhandenes Profil nennt. Sie lesen dort und schreiben auch: Sie legen einen Tag und einen Standort mit dem Slug `porter-it` an oder ändern sie. Nie auf eine produktive Instanz richten.

```powershell
$env:NETBOXPORTER_IT_PROFILE = 'lab'; dotnet test
```

Die Windows-Anwendung verwendet die Designbibliothek `AnWaSoft.Design.Wpf` von AnWa-Soft aus dem lokalen Paketordner `D:\Workspace\Claude\Design\packages` (siehe `nuget.config`).

## Verbindungsprofile

Ein Profil beschreibt eine NetBox-Instanz:

| Feld | Bedeutung |
|---|---|
| Name | Eindeutiger Name (Buchstaben, Ziffern, `.`, `-`, `_`; Groß- und Kleinschreibung egal) |
| Basis-URL | zum Beispiel `https://netbox.example.com`; ein `/api` am Ende wird entfernt |
| API-Token | Legacy-Token (40 Zeichen, gesendet als `Authorization: Token …`) oder v2-Token ab NetBox 4.5 (`nbt_<key>.<secret>`, gesendet als `Authorization: Bearer …`); das Format wird automatisch erkannt |
| TLS nicht prüfen | nur für Testsysteme mit selbst signierten Zertifikaten |
| CA-Zertifikat | optionale eigene Zertifizierungsstelle (PEM oder DER), der diese Verbindung vertraut; der Hostname wird weiterhin geprüft |
| Timeout | je Anfrage, 1–3600 Sekunden, Standard 30 |

Die Profile stehen in `%APPDATA%\AnWa\NetBoxPorter\settings.json`. Der Token ist mit DPAPI für den angemeldeten Windows-Benutzer verschlüsselt: Nur dieser Benutzer auf diesem Rechner kann ihn entschlüsseln. Wer die Datei zu einem anderen Benutzer oder Rechner kopiert, muss den Token dort neu setzen. Tokens erscheinen nie in Ausgaben, Protokollen, Fehlermeldungen oder Exportdateien.

Unverschlüsseltes `http://` und abgeschaltete Zertifikatsprüfung sind erlaubt, aber jedes Speichern und jeder Test zeigt eine Warnung.

### Anderer Datenordner

Die Umgebungsvariable `ANWA_NETBOXPORTER_DATA` ersetzt beide Benutzerordner durch einen Ordner eigener Wahl, für die Windows-Anwendung und die Kommandozeile, zum Beispiel für Testläufe, die die echten Profile nicht berühren dürfen. Der Ordner enthält dann `settings.json` und `schema-cache`; er entsteht, sobald etwas gespeichert wird. Ein relativer Pfad beginnt im aktuellen Ordner, ein leerer Wert bedeutet die Standardordner. Vorhandene Profile werden nicht kopiert.

```powershell
$env:ANWA_NETBOXPORTER_DATA = 'D:\Temp\netbox-porter-test'
netbox-porter profile list
& 'C:\Program Files\AnWa NetBoxPorter\NetBoxPorter.exe'
```

Tokens sind auch in diesem Ordner mit DPAPI verschlüsselt. Die Variable nimmt nur den Ordner auf, nie einen Token.

## Kommandozeile

```text
netbox-porter profile add --name lab --url https://netbox.lab.local
netbox-porter profile list
netbox-porter profile test lab
netbox-porter profile edit lab --url https://netbox2.lab.local --timeout 60
netbox-porter profile remove lab
```

Ohne `--token` fragt `profile add` den Token verdeckt ab. In Skripten kommt er über die Standardeingabe; `--token <wert>` geht auch, landet aber im Verlauf der Shell:

```powershell
$env:NETBOX_TOKEN | netbox-porter profile add --name lab --url https://netbox.lab.local --token-stdin
```

| Befehl | Zweck |
|---|---|
| `profile list` | Listet alle Profile mit URL, Tokenformat, TLS-Modus und Timeout |
| `profile add --name <name> --url <url> [--token <t> \| --token-stdin] [--skip-tls-verify] [--ca-cert <datei>] [--timeout <s>]` | Legt ein Profil an |
| `profile edit <name> [--new-name <n>] [--url <u>] [--token <t> \| --token-stdin] [--skip-tls-verify true\|false] [--ca-cert <datei>] [--timeout <s>]` | Ändert die angegebenen Werte; `--ca-cert ""` entfernt das CA-Zertifikat, `--timeout 0` stellt den Standard wieder her |
| `profile remove <name> [--yes]` | Entfernt ein Profil; ohne `--yes` wird gefragt, in Skripten wird abgelehnt |
| `profile test <name>` | Liest `/api/status/` und `/api/authentication-check/`: NetBox-Version, Plugins, Benutzer, Gruppen und direkt zugewiesene Berechtigungen |
| `schema --profile <name> --out <datei>` | Speichert das OpenAPI-Schema der Instanz als JSON |
| `endpoints --profile <name> [--app <app>] [--refresh-schema]` | Listet die exportierbaren Endpunkte |
| `export --profile <name> --select <auswahl> [--filter <f>] [--with-dependencies] [--format json\|yaml] --out <ziel> [--page-size <n>] [--refresh-schema]` | Exportiert Objekte in eine Datei oder einen Ordner |
| `import --profile <ziel> --in <datei oder ordner> [--mode create-only\|upsert\|update-only] [--details] [--apply [--yes] [--skip-errors] [--batch-size <n>] [--log <datei>]] [--refresh-schema]` | Plant den Import in das Ziel; mit `--apply` wird er ausgeführt |
| `language [de\|en]` | Zeigt oder speichert die Sprache der Kommandozeile und der Windows-Anwendung |

Die Ausgabe ist standardmäßig deutsch. `language en` stellt Kommandozeile und Windows-Anwendung auf Englisch um; JSON-Eigenschaften, Exitcodes und die Namen von Befehlen und Optionen sind in beiden Sprachen gleich.

Globale Optionen:

- `--language de|en` setzt die Sprache nur für diesen Aufruf.
- `--json` schreibt das Ergebnis als JSON auf die Standardausgabe (Fehler als `{"error": …, "exitCode": …}`).
- `--verbose` / `-v` protokolliert die HTTP-Anfragen (Methode, Pfad, Status, Dauer; nie Header) auf die Fehlerausgabe.
- `--help` und `--version`.

`profile test` zeigt, was die API über den Token verrät: den Benutzer, die Gruppen und die dem Benutzer direkt zugewiesenen Objektberechtigungen. Ob der Benutzer Superuser ist oder der Token schreiben darf, meldet NetBox über die API nicht; das Ergebnis sagt das, wenn sonst nichts sichtbar ist.

### Exitcodes

| Code | Bedeutung |
|---|---|
| 0 | Erfolg |
| 1 | Unerwarteter Fehler |
| 2 | Ungültige Kommandozeile oder Eingabe: unbekannte Option oder unbekanntes Profil, ungültiger Wert oder ungültiges Tokenformat, unbekannter Endpunkt, Filter ohne Wirkung, Exportdatei oder Protokoll nicht schreibbar |
| 3 | NetBox nicht nutzbar: keine Verbindung, TLS-Fehler, Zeitüberschreitung, Token abgelehnt oder NetBox älter als 4.5 |
| 4 | Der Importplan enthält Fehler oder nicht aufgelöste Abhängigkeiten |
| 5 | Ein Import mit `--apply` ist für einige Objekte gescheitert oder wurde abgebrochen |

## Endpunkte und Schema

NetBoxPorter liest die Endpunkte und Felder aus dem OpenAPI-Schema jeder Instanz (`/api/schema/`); nichts am Datenmodell von NetBox ist fest eingebaut. Ein Endpunkt ist exportierbar, wenn er Objekte auflistet und neue annimmt. Nicht exportierbar sind schreibgeschützte Endpunkte (Jobs, Objektänderungen, …), Plugin-Endpunkte und `users.tokens`, das Geheimnisse enthält.

NetBox erzeugt das Schema bei jeder Anfrage; das dauert Sekunden und liefert etwa 15 MB. NetBoxPorter bewahrt es deshalb je NetBox-Version und Pluginliste in `%LOCALAPPDATA%\AnWa\NetBoxPorter\schema-cache` auf. `--refresh-schema` (oder „Schema neu laden“ in der Anwendung) lädt es neu.

```text
netbox-porter endpoints --profile lab
netbox-porter endpoints --profile lab --app dcim --json
```

## Export

```text
netbox-porter export --profile prod --select dcim.sites --out sites.yaml
netbox-porter export -p prod -s dcim,ipam -f site=hq -f dcim.devices:status=active -o ./export
netbox-porter export -p prod -s tenancy.tenants,extras.tags --format json -o ./export
netbox-porter export -p prod -s dcim.devices -f site=hq --with-dependencies -o hq.yaml
```

- `--select` nimmt Apps (`dcim`), Endpunkte (`dcim.sites`) oder Objekttypen (`dcim.site`), mehrfach oder durch Kommas getrennt. Eine App wählt alle ihre exportierbaren Endpunkte außer persönlichen Daten (Lesezeichen, Benachrichtigungen, Abonnements, Tabellenkonfigurationen); diese lassen sich weiterhin als Endpunkt wählen.
- `--filter name=wert` gibt einen NetBox-Abfrageparameter an jeden gewählten Endpunkt weiter, der ihn kennt und den Wert annimmt (ein ID-Filter wie `site_id` nimmt keinen Slug); die übrigen werden mit einer Warnung ungefiltert exportiert. `--filter endpunkt:name=wert` gilt nur für einen Endpunkt. Ein Filter, der nirgends gilt, ist ein Fehler.
- `--out` mit der Endung `.json`, `.yaml` oder `.yml` schreibt eine Datei; jeder andere Pfad ist ein Ordner mit einer Datei je Objekttyp, der Objekte hat (`dcim.site.yaml`, …). `--format` ist nur für einen Ordner nötig (Standard YAML) und muss zu einer angegebenen Dateiendung passen.
- `--with-dependencies` / `-d` nimmt jedes Objekt dazu, auf das die Auswahl verweist, und die Objekte, auf die diese verweisen, bis nichts mehr fehlt: bei Geräten eines Standorts zum Beispiel den Standort, seine Region, die Gerätetypen, deren Hersteller, Rollen, Plattformen, Racks und VLANs. Die Zusammenfassung nennt die Zahl der hinzugefügten Objekte je Typ. Benutzer, Gruppen, Verantwortliche und Berechtigungen kommen nicht dazu; Verweise auf sie behalten ihren Schlüssel, und sie lassen sich ausdrücklich wählen.
- Objekte werden seitenweise mit `--page-size` gelesen (Standard 500, höchstens 1000), nach ID geordnet.

Das Dateiformat beschreibt [docs/file-format.md](docs/file-format.md) (englisch). Kurz gesagt: ein Kopf mit Werkzeug- und NetBox-Version, Profilname, Zeit, Auswahl und Filtern (nie die URL oder der Token), danach die Objekte je Typ. Jedes Objekt behält seine Quell-ID als `$id` und nur die Felder, die sich schreiben lassen; Auswahlfelder stehen mit ihrem Wert, Tags als Slugs und jeder Verweis auf ein anderes Objekt als `{$ref: <typ>, $id: <Quell-ID>, $display: <text>, <natürlicher Schlüssel>}`. Generische Verweise (`assigned_object_type` + `assigned_object_id`, `scope_type` + `scope_id`, Kabelenden) werden zu je einem Verweis.

Der natürliche Schlüssel bestimmt das Ziel in jeder Instanz: `slug` für einen Standort, `manufacturer` und `slug` für einen Gerätetyp, `site`, `tenant` und `name` für ein Gerät, `device` und `name` für eine Schnittstelle, `vrf` und `address` für eine IP-Adresse. [docs/natural-keys.md](docs/natural-keys.md) (englisch) listet die Schlüssel aller Typen. Schlüssel von Objekten außerhalb des Exports werden über die ID und nur mit den Schlüsselfeldern gelesen. Ein Verweis, dessen Ziel sich nicht lesen lässt, behält `$id` und `$display` und wird als Warnung gemeldet.

## Windows-Anwendung

`NetBoxPorter.exe` zeigt links die Profile und rechts den Verbindungstest. „Neu“, „Bearbeiten“ und „Entfernen“ verwalten Profile; beim Bearbeiten behält ein leeres Tokenfeld den gespeicherten Token. „Verbindung testen“ führt denselben Test aus wie `profile test` und lässt sich abbrechen.

Die Titelleiste hat vier Schaltflächen: das Design (wie Windows, hell oder dunkel), die Sprache (Deutsch oder Englisch), das [Handbuch](docs/manual/manual.de.md) und das Info-Fenster mit Version, Pfaden und Lizenz. Design und Sprache werden in der Einstellungsdatei gespeichert; zum Umschalten der Sprache müssen Export- und Importfenster geschlossen sein. F1 öffnet das Handbuch in jedem Fenster, auch in Dialogen, beim Thema des Felds mit dem Eingabefokus; das Handbuch hat eine Themenliste, eine Volltextsuche (Strg+F) und einen Weg zurück nach einem Link.

„Importieren …“ öffnet das Importfenster mit dem gewählten Profil als Ziel. „Exportdatei laden“ oben liest eine Exportdatei oder einen Ordner; die Wahl mit „Datei …“ oder „Ordner …“ lädt sofort, „Laden“ lädt einen eingetippten Pfad. Links stehen die Objekttypen der geladenen Dateien mit der Zahl ihrer Objekte (nach NetBox-Menü oder API-App, siehe unten); nur die angehakten Typen werden geplant. Rechts stehen der Modus und der Plan als Tabelle mit Schritt, Aktion, Typ, Objekt und Details (geänderte Felder, Felder des zweiten Schritts, Fehlermeldungen), gefiltert auf neue, geänderte und fehlerhafte Objekte, nur Fehler oder alle Objekte. „Übernehmen“ führt den Plan nach einer Rückfrage aus und zeigt danach das Ergebnis je Objekt in derselben Tabelle; enthält der Plan Fehler, geht das nur, wenn „Bei Fehlern im Plan die fehlerfreien Objekte trotzdem übernehmen“ angehakt ist. Jedes Objekt, das angelegt oder geändert würde, hat ein Kontrollkästchen; „Alle übernehmen“ und „Keine übernehmen“ über der Tabelle wählen alle oder keine, und nur die gewählten Objekte werden geschrieben. Ein neues Objekt zu wählen wählt auch die neuen Objekte, auf die es verweist; ein neues Objekt abzuwählen wählt auch die Objekte ab, die darauf verweisen, weil sie ohne es nicht geschrieben werden können. Nach einer Änderung der Datei, der angehakten Objekttypen oder des Modus ist ein neuer Plan nötig, der wieder alle Objekte wählt. Nach einem Import schreibt „Protokoll speichern …“ das Ergebnisprotokoll.

„Exportieren …“ öffnet das Exportfenster für das gewählte Profil: ein Baum der Endpunkte zum Anhaken, ein Filterfeld (ein Filter je Zeile, Schreibweise wie bei `--filter`), „Abhängigkeiten mitexportieren“, YAML oder JSON, eine Datei oder ein Ordner und das Ziel. Schema und Export laufen im Hintergrund, zeigen den Fortschritt und lassen sich abbrechen; das Ergebnis nennt die Objekte je Typ, wie viele davon als Abhängigkeiten dazukamen, und die Warnungen.

Im Export- und im Importfenster wählen „NetBox-Menü“ und „API“ über dem Baum, wie die Objekttypen angezeigt werden: wie das Menü der NetBox-Oberfläche (zum Beispiel „Geräte › Gerätekomponenten › Schnittstellen“; Objekttypen, die das Menü nicht führt, stehen unter „Weitere“) oder nach API-App und Endpunkt. Die Häkchen bleiben beim Umschalten erhalten, und die Wahl wird gespeichert. Das Menü wird mit `tools/generate-netbox-menu.py` aus dem Quellcode von NetBox erzeugt.

Kommandozeile und Anwendung verwenden dieselbe Einstellungsdatei und denselben Schema-Cache.

## Import

```text
netbox-porter import --profile lab --in ./export
netbox-porter import -p lab -i hq.yaml -i tags.json --mode create-only --details
netbox-porter import -p lab -i ./export --json > plan.json
netbox-porter import -p lab -i ./export --apply
netbox-porter import -p lab -i ./export --apply --yes --skip-errors --json > result.json
```

`import` vergleicht Exportdateien mit dem Zielprofil und zeigt, was ein Import tun würde. Ohne `--apply` schreibt es nie in das Ziel. Einzelheiten, auch die Regeln für Schlüssel, Reihenfolge und Zyklen, stehen in [docs/import.md](docs/import.md) (englisch).

- `--in` nimmt Dateien und Ordner (jede `.json`-, `.yaml`- und `.yml`-Datei in einem Ordner), auch mehrfach. Exporte mehrerer Läufe lassen sich kombinieren; dasselbe Objekt in zwei Dateien muss denselben Inhalt haben.
- Jedes Objekt wird im Ziel über seinen natürlichen Schlüssel gesucht. Je nach `--mode` wird es angelegt, geändert, unverändert gelassen oder übersprungen:

  | Modus | Objekt fehlt im Ziel | Objekt vorhanden |
  |---|---|---|
  | `upsert` (Standard) | anlegen | geänderte Felder ändern, sonst unverändert |
  | `create-only` | anlegen | überspringen |
  | `update-only` | überspringen | geänderte Felder ändern, sonst unverändert |

- Verweise werden zuerst im Import (über `$id`) und dann im Ziel (über den natürlichen Schlüssel) aufgelöst. Ein Verweis, der in keinem von beiden gefunden wird, ein Schlüssel, der auf mehrere Zielobjekte passt, ein Typ, den das Ziel nicht kennt, und ein Verweis auf ein Objekt, das nicht angelegt wird, sind Fehler. Objekte, die von einem fehlerhaften Objekt abhängen, sind ebenfalls Fehler.
- Die Objekte zum Anlegen oder Ändern sind so geordnet, dass jedes nach den Objekten kommt, auf die es verweist. Zyklen (ein Gerät, dessen primäre IP eine Adresse einer eigenen neuen Schnittstelle ist) werden aufgelöst, indem ein optionaler Verweis beim Anlegen wegbleibt und in einem zweiten Schritt gesetzt wird; `primary_ip4`, `primary_ip6`, `oob_ip` und `primary_mac_address` werden zuerst zurückgestellt.
- Die Ausgabe nennt die Anzahlen je Typ und alle Fehler; `--details` listet jedes Objekt, das angelegt, geändert, übersprungen wird oder fehlerhaft ist, in der Reihenfolge der Ausführung mit den geänderten Feldern (`status: planned → active`). Felder, die das Ziel nicht kennt, werden einmal gemeldet und ignoriert.
- Der Exitcode ist 4, wenn der Plan Fehler enthält, sonst 0.

Mit `--apply` wird der Plan nach der Anzeige ausgeführt:

- Es wird nachgefragt; `--yes` überspringt die Frage und ist in Skripten und mit `--json` nötig.
- Ein Plan mit Fehlern wird nicht ausgeführt; `--skip-errors` übernimmt die Objekte ohne Fehler (Objekte, die von einem fehlerhaften Objekt abhängen, sind selbst Fehler und bleiben ebenfalls weg).
- Objekte werden in der Reihenfolge des Plans geschrieben; Felder, die für einen Zyklus zurückgestellt wurden, werden danach gesetzt. Eine Änderung sendet nur die geänderten Felder, und von den benutzerdefinierten Feldern nur die geänderten.
- Aufeinanderfolgende Objekte eines Typs, die nicht aufeinander verweisen, werden mit einer Anfrage von bis zu `--batch-size` Objekten geschrieben (Standard 50, höchstens 1000; 1 schreibt jedes Objekt einzeln). NetBox schreibt eine solche Anfrage ganz oder gar nicht; lehnt es eine ab, werden ihre Objekte einzeln geschrieben, sodass nur die abgelehnten Objekte scheitern.
- Komponenten, die NetBox aus den Vorlagen eines neuen Geräts oder Moduls anlegt (Schnittstellen, Konsolen- und Stromanschlüsse, vordere und hintere Anschlüsse, Geräte- und Moduleinschübe, Inventargegenstände), werden nicht doppelt angelegt: Die vorhandene Komponente mit demselben Namen wird mit den importierten Feldern geändert.
- Lehnt NetBox ein Objekt ab, wird seine Fehlermeldung ausgegeben, die davon abhängigen Objekte scheitern ebenfalls, und alle anderen Objekte werden trotzdem importiert. Eine verlorene Verbindung oder ein abgelehnter Token beendet den Import; Strg+C beendet ihn vor der nächsten Anfrage. Gelöscht wird nie etwas.
- Das Ergebnis nennt die Anzahlen je Typ, jedes gescheiterte Objekt und die Zahl der Anfragen; `--details` listet jedes geschriebene Objekt mit seiner ID im Ziel. Der Exitcode ist 5, wenn ein Objekt gescheitert ist oder der Import nicht bis zum Ende lief, sonst 0.
- `--log <datei>` schreibt das Ergebnis als JSON: Zielprofil und NetBox-Version, Dateien, Modus, Zeiten, Anfragen und für jedes Objekt die geplante Aktion, die geänderten Felder, das Ergebnis, die ID im Ziel und die Meldungen. Die URL und der Token werden nie geschrieben. Lässt sich das Protokoll nicht schreiben, ist der Exitcode 2.

## Grenzen

- Plugin-Endpunkte und Plugin-Felder werden ignoriert; ein Typ oder Feld, das das Ziel nicht kennt, wird gemeldet.
- Im Ziel wird nie etwas gelöscht, auch keine Objekte, die im Export fehlen.
- Datei-Uploads (Bilder von Gerätetypen, Bildanhänge) werden nicht exportiert.
- Benutzer, Gruppen, Verantwortliche und Berechtigungen kommen nicht als Abhängigkeiten dazu; sie lassen sich ausdrücklich exportieren und importieren. Tokens werden nie exportiert.
- Auswahlwerte und Pflichtfelder prüft NetBox beim Schreiben eines Objekts, nicht der Plan.
- Der Plan zeigt das Ziel zum Zeitpunkt seiner Erstellung; ein Import führt ihn sofort aus. Denselben Import noch einmal auszuführen ist ungefährlich: Geschriebene Objekte werden dann gefunden und bleiben unverändert.

## Lizenz

MIT-Lizenz, siehe [LICENSE](LICENSE).
