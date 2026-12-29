# Verbindungsprofile

Ein Profil beschreibt eine NetBox-Instanz. Das Hauptfenster zeigt links die Profile und rechts den Verbindungstest des gewählten Profils.

## Profil anlegen und ändern

„Neu“ legt ein Profil an, „Bearbeiten“ (oder ein Doppelklick) ändert es, „Entfernen“ löscht es nach einer Rückfrage.

| Feld | Bedeutung |
|---|---|
| Name | Eindeutiger Name aus Buchstaben, Ziffern, `.`, `-` und `_` |
| URL | zum Beispiel `https://netbox.example.com`; ein `/api` am Ende wird entfernt |
| API-Token | Legacy-Token (40 Zeichen) oder v2-Token ab NetBox 4.5 (`nbt_…`); das Format wird erkannt |
| TLS nicht prüfen | nur für Testsysteme mit selbst signierten Zertifikaten |
| CA-Zertifikat | optionale eigene Zertifizierungsstelle (PEM oder DER) |
| Timeout | je Anfrage, 1 bis 3600 Sekunden, Standard 30 |

Beim Bearbeiten behält ein leeres Tokenfeld den gespeicherten Token.

Für einen Export reicht ein Token mit Leserechten. Ein Import braucht Schreibrechte für die importierten Objekttypen.

## Wo die Profile liegen

Die Profile stehen in `%APPDATA%\AnWa\NetBoxPorter\settings.json`. Der Token ist mit Windows DPAPI für den angemeldeten Benutzer verschlüsselt: Nur dieser Benutzer auf diesem Rechner kann ihn entschlüsseln. Wer die Datei auf einen anderen Rechner kopiert, muss die Tokens dort neu eingeben.

Die Umgebungsvariable `ANWA_NETBOXPORTER_DATA` ersetzt den Ordner für Einstellungen und Schema-Zwischenspeicher, zum Beispiel für Testläufe ohne die echten Profile. Sie gilt für Fenster und Kommandozeile. Tokens sind auch dort verschlüsselt.

> Unverschlüsseltes `http://` und abgeschaltete Zertifikatsprüfung sind erlaubt, das Programm warnt aber bei jedem Speichern und Test davor.

## Verbindung testen

„Verbindung testen“ liest die Version der NetBox, die installierten Plugins, den Benutzer, seine Gruppen und die ihm direkt zugewiesenen Berechtigungen. NetBox 4.5 oder neuer ist nötig. Ob der Benutzer Superuser ist oder der Token schreiben darf, verrät die API nicht; der Test sagt das dazu.
