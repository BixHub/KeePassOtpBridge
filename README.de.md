# Bix KeePassOTP

**Übernimm TOTP-Konten aus Google Authenticator in bestehende KeePass-Einträge.** Scanne einen mehrseitigen Export, prüfe die Vorschläge und wähle für jedes Konto das Ziel aus. Nach dem Speichern kann KeePass mit `{TIMEOTP}` auch ohne das Plugin Codes erzeugen.

[English](README.md) · [Windows-Download · v2.1.2](https://github.com/BixHub/Bix-KeePassOTP/releases/tag/v2.1.2) · [Sicherheit und Wiederherstellung](SECURITY.md) · [Build](BUILD.md) · [Änderungen](CHANGELOG.md)

**Neu in 2.1.2:** Du kannst die [Updateprüfung in KeePass](#optionale-updateprüfung-ab-212) einschalten. Das Plugin installierst du weiterhin manuell.

KeePassOtpBridge heißt jetzt **Bix KeePassOTP**. Menüname und Dokumentation sind neu. Der Ordner `OtpBridge`, die Einstellungen und die Sicherungspfade bleiben gleich. Das Projekt ist unabhängig von [KeePassOTP von Rookiestyle](https://github.com/Rookiestyle/KeePassOTP).

![Fünf fiktive Konten mit zwei ausgewählten Zuordnungen](docs/images/mapping-de.png)

*Im Beispiel sind nur Orion und Hafen ausgewählt. Für Atlas fehlt ein eindeutiger Treffer. Wähle einen Eintrag aus oder lass die Zeile frei.*

<details>
<summary>Importmöglichkeiten und Schlussprüfung anzeigen</summary>

![Eingabe per Kamera, Bildschirmbereich, Datei oder Tastatur](docs/images/setup-de.png)

![Schlussprüfung mit Warnung vor abweichendem Benutzernamen nach manueller Zuordnung](docs/images/review-de.png)

</details>

## TOTP-Werkzeuge

- Bildschirmbereich auswählen, lokale Bilder hineinziehen, einen Base32-Schlüssel verdeckt eingeben oder unterstützte Klartextexporte aus Aegis und 2FAS öffnen.
- Die erneut geöffnete Datenbank mit der Quelle vergleichen, ohne Änderungen vorzunehmen.
- Doppelte Schlüssel und widersprüchliche Einstellungen finden oder unterstützte Altformate nach Prüfung umwandeln.
- Optional mit Smart Copy auf den nächsten Code warten, wenn weniger als fünf Sekunden übrig sind.

## Installation unter Windows

[Windows-ZIP und Prüfsummen herunterladen](https://github.com/BixHub/Bix-KeePassOTP/releases/tag/v2.1.2)

Ziel: **KeePass 2.61 und .NET Framework 4.8**. Die Oberfläche folgt der Windows-Anzeigesprache (Deutsch, sonst Englisch). Kein Plugin für KeePassXC oder Android. Die DLLs sind nicht signiert und laufen mit den Rechten von KeePass. Erst in einer separaten Testinstallation mit künstlichen Einträgen ausprobieren. Eine unabhängige Sicherung und Wiederherstellungscodes getrennt aufbewahren.

1. Vergleiche in PowerShell `Get-FileHash .\Bix-KeePassOTP-2.1.2-Windows.zip` mit `SHA256SUMS.txt`. Eine Prüfsumme belegt nicht die Herkunft. Entpacke die ZIP außerhalb von KeePass.
2. Öffne über **Extras → Plugins** den Plugin-Ordner. Speichere und schließe KeePass. Verschiebe beim Update den bisherigen OtpBridge-Ordner aus dem Plugin-Verzeichnis heraus.
3. Kopiere den Ordner **OtpBridge** mit allen fünf DLLs in den Plugin-Ordner. Starte KeePass und prüfe unter **Extras → Plugins**, ob das Plugin geladen ist. Zum Entfernen bei geschlossenem KeePass nur diesen Ordner herausnehmen.

## Optionale Updateprüfung (ab 2.1.2)

**Standardmäßig aus.** Version 2.1.1 zeigt bereits **Bix KeePassOTP** und die installierte Version, prüft aber nicht auf Updates. Das erste Update erfolgt daher manuell. Ab 2.1.2 wählst du **Extras → Bix KeePassOTP → Einstellungen → Plugin-Updateprüfung (GitHub) → Abruf durch KeePass erlauben**. Mit **Aus** nimmst du das Plugin aus künftigen Prüfungen heraus. Die Einstellung gilt für die KeePass-Konfiguration, nicht nur für eine Datenbank.

KeePass kann dann bei manuellen und aktivierten automatischen Prüfungen die öffentliche `version.txt` von `raw.githubusercontent.com` abrufen. GitHub kann die Quell-IP, den Zeitpunkt und das angefragte Plugin erkennen. Die feste URL enthält weder die installierte Version noch Tresordaten. Import und Codeerzeugung bleiben lokal. Es wird nichts automatisch installiert.

Die manuelle Updateprüfung findest du im KeePass-Menü **Hilfe**. Ohne Freigabe oder passenden Eintrag ist `Unbekannt` / `?` normal. Ein fehlgeschlagener Abruf bedeutet nicht „aktuell“. Die Versionsdatei ist nicht signiert. Prüfe Veröffentlichungen unabhängig davon.

## Import und Prüfung

Öffne **Extras → Bix KeePassOTP → 2FA importieren**.

1. Öffne eine gespeicherte KDBX. Beende Bildschirmfreigaben. Behalte die Originale auf dem Smartphone. Wähle in Google Authenticator **Konten übertragen → Konten exportieren** oder nutze den Einrichtungs-QR eines einzelnen Dienstes.
2. Scanne jede Seite einmal per Kamera, markiere einen sichtbaren Bildschirmbereich auf einem Monitor oder öffne bzw. ziehe eine PNG-/JPEG-Datei ins Fenster. Alternativ kannst du einen Base32-Schlüssel verdeckt eingeben oder einen unterstützten Export laden. Erst vollständige Übertragungen lassen sich übernehmen.
3. Prüfe Dienst, Login und Ziel. Nutze bei Bedarf die Suche nach Ordner, Titel, Login oder Host. Du kannst einen Eintrag neu anlegen. Ein Vorschlag ist keine Freigabe: Hake nur die gewünschten Zeilen an. Vorhandene OTP-Konfigurationen werden nicht überschrieben.
4. Prüfe die Schlussansicht und bestätige oder verwirf. Das Plugin erstellt und prüft vor der Änderung eine verschlüsselte Kopie der gespeicherten KDBX. Passwörter bleiben unverändert. **Erst Strg+S in KeePass speichert die Änderungen.**

**Übernahme prüfen** – Öffne die gespeicherte KDBX erneut und lies dieselbe Quelle nochmals ein. Der Abgleich vergleicht Schlüssel und Parameter lokal, ohne zu schreiben. Er ersetzt weder die Prüfung des Zielkontos noch den Anmeldetest beim Dienst.

**OTP-Bestand durchsuchen** – Finde Einträge, doppelte Schlüssel, Altformate und unklare Konfigurationen. Der Test der nativen Codeerzeugung in KeePass bestätigt keine Android-Kompatibilität.

**Altformate migrieren** – Wähle nur eindeutig erkannte Einträge. Nach Bestätigung ersetzt das Plugin die angezeigten alten OTP-Felder durch native Felder im selben Eintrag. Vorherige Werte können im Eintragsverlauf verbleiben. Das alte Plugin erkennt die neuen Felder eventuell nicht. Prüfe die Codes vor dem Wechsel.

## Unterstützte Daten

- TOTP mit 6–8 Stellen, 5–300 Sekunden und SHA-1/256/512. Kein HOTP, Steam, Sammelexport oder Entschlüsseln von Sicherungen.
- Unverschlüsselte Aegis-Exporte (Vault 1, Inhalt 3) und 2FAS (Schema 4) mit unterstützten TOTP-Konten und Login, bis 4 MiB und 256 Konten. Bei nicht unterstützten Konten wird die gesamte Datei abgewiesen. Solche Dateien enthalten dauerhafte Schlüssel. Nur vertrauenswürdige lokale, nicht synchronisierte Dateien nutzen. Das Plugin löscht sie nicht.
- Altformate: `otp` mit TOTP-URI (KeePassXC bzw. KeePassOTP) oder KeeOtp/KeeOtp2-Parametern; KeeTrayTOTP mit `TOTP Seed` und optional `TOTP Settings` als `Intervall;Stellen`. Keine gemischten Konfigurationen oder externen OTP-Tresore.
- KDBX auf verfügbaren Fest- oder Wechsellaufwerken. Keine Netzlaufwerke, UNC-Pfade oder Reparse Points. Bilder und Klartextexporte nur von Festlaufwerken. Dort liegt die verschlüsselte KDBX-Sicherung neben der Datenbank, bei Wechsellaufwerken auf diesem PC unter `%LOCALAPPDATA%\OtpBridge\Backups`. Nicht parallel bearbeiten. Vorher und nachher die Synchronisation abwarten. Laufwerk bis zum Speichern verbunden lassen.

## Im Alltag

Unter **Ansicht → Spalten konfigurieren → 2FA** aktivierst du Code und Restzeit. Ein Doppelklick kopiert den aktuellen Code. Optional wartet **Einstellungen → Smart Copy** bei weniger als fünf Sekunden auf den nächsten Code. Ein Fensterwechsel bricht das Warten ab. Der separat freizugebende Einrichtungs-QR im Kontextmenü enthält den dauerhaften Schlüssel. Das andere Gerät erhält dieselbe Registrierung, keinen unabhängig widerrufbaren Faktor. Passwort und zweiter Faktor im selben Tresor erhöhen die Folgen eines unbefugten Zugriffs.
