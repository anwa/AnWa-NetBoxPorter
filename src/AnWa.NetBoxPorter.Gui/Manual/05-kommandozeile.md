# Kommandozeile

Das Setup legt `netbox-porter` in den Systempfad; in jedem neu geöffneten Terminal steht es zur Verfügung. `netbox-porter --help` und `netbox-porter <befehl> --help` zeigen alle Optionen.

## Ein Beispiel

```text
netbox-porter profile add --name prod --url https://netbox.example.com
netbox-porter profile add --name lab --url https://netbox-lab.example.com
netbox-porter profile test lab

netbox-porter export -p prod -s dcim.devices,dcim.interfaces -f site=hq --with-dependencies -o hq.yaml

netbox-porter import -p lab -i hq.yaml --details
netbox-porter import -p lab -i hq.yaml --apply --log hq-import.json
```

Ohne `--token` fragt `profile add` den Token verdeckt ab.

## Befehle

| Befehl | Zweck |
|---|---|
| `profile list`, `add`, `edit`, `remove`, `test` | Profile verwalten und testen |
| `endpoints -p <profil>` | Exportierbare Endpunkte auflisten |
| `schema -p <profil> -o <datei>` | OpenAPI-Schema speichern |
| `export -p <profil> -s <auswahl> -o <ziel>` | Exportieren, mit `-f` filtern, mit `-d` Abhängigkeiten |
| `import -p <ziel> -i <datei oder ordner>` | Plan zeigen; mit `--apply` übernehmen |

Wichtige Optionen von `import`: `--mode create-only|upsert|update-only`, `--details`, `--apply`, `--yes`, `--skip-errors`, `--batch-size <n>` und `--log <datei>`. Die Kommandozeile übernimmt immer den ganzen Plan; Endpunkte und Objekte einzeln auswählen kann nur das Fenster.

`--json` gibt das Ergebnis als JSON aus, `-v` protokolliert die HTTP-Anfragen ohne Header.

Mit der Umgebungsvariable `ANWA_NETBOXPORTER_DATA` arbeitet `netbox-porter` mit einem anderen [Datenordner](02-profile.md).

## Exitcodes

| Code | Bedeutung |
|---|---|
| 0 | Erfolg |
| 1 | Unerwarteter Fehler |
| 2 | Ungültige Eingabe: Option, Profil, Wert, Endpunkt, Filter, nicht schreibbare Datei |
| 3 | NetBox nicht nutzbar: keine Verbindung, TLS, Zeitüberschreitung, Token abgelehnt, Version zu alt |
| 4 | Der Importplan enthält Fehler |
| 5 | Ein Import mit `--apply` ist für einige Objekte gescheitert oder wurde abgebrochen |
