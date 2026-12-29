# DART Live-Spielübersicht – Ubuntu HTTPS
Eigenständige Zuschaueransicht für das bestehende Next Dart Experience / DART.MultiplayerServer V1 und V2.
Adresse nach Installation: **https://status.nextdartexperience.com/multiplayer/live**

## Inhalt
- Liste laufender Multiplayer-Partien und Lobbys.
- Spielstand (501 Double Out), am Wurf befindlicher Spieler, Legs, Runde (mit V2), Restpunkte, aktuelle/zuletzt abgeschlossene Aufnahme und letzter geworfener Dart.
- Pro Spieler zwei schaltbare MediaMTX-WebRTC-Kameras: Spielerkamera und Boardkamera. Kameras werden nicht beim Punkte-Refresh neu geladen; sie sind standardmäßig aus, um Zuschauerbandbreite zu sparen.
- Automatische Aktualisierung alle 1,5 Sekunden und responsive Ansicht für Smartphones.
- Separate Zuschauer-Anmeldung, unabhängig von Admin-Passwort und Board-API-Key.
- Rein lesender Zugriff auf den bereits vorhandenen SQLite-Matchstand. Kein .NET-Neubau, keine Datenbankmigration, keine Änderung der UWP-App, kein Neustart des MultiplayerServers oder MediaMTX durch das Installationsskript.

## 1. Installation
Voraussetzungen: Ubuntu, laufender DART.MultiplayerServer mit /var/lib/dart-multiplayer/matches.db, vorhandener Nginx-HTTPS-Block für status.nextdartexperience.com, Python 3.10+ (Ubuntu 22.04+), MediaMTX WebRTC-Port lokal 8889 (für Kameras).

Windows PowerShell:
```powershell
scp -i "C:\keys\o.key" "$env:USERPROFILE\Downloads\DartLiveViewerHTTPS.zip" ubuntu@92.5.56.122:~/
```
Ubuntu:
```bash
cd ~
unzip -o DartLiveViewerHTTPS.zip
cd DartLiveViewerHTTPS
sudo bash install.sh
```

Das Skript fragt beim ersten Mal nach einem neuen Passwort. Melde dich auf der Seite mit **dartviewer** und diesem Passwort an. Das Admin- und Dartprotokoll-Passwort bleiben unverändert. Bei einer erneuten Installation bleibt die Zuschauer-Passwortdatei erhalten. Der Dienst heißt dart-live-viewer.service (Loopback 5086).

Die Seite prüft Datenbank und HTTPS und benötigt keine neue öffentliche Portweiterleitung. Die bestehende HTTPS-Config wird gesichert; bei einem Fehler der neuen Nginx-Einbindung wird diese zurückgesetzt.

## 2. Kameras
Öffne ein laufendes Match und schalte je Spieler „Spielerkamera“ oder „Boardkamera“ ein. Beide lassen sich parallel anzeigen. Die Pfade erzeugt der Viewer aus der Room-ID und der Board-ID des laufenden Matches. **`_01` ist die Spielerkamera, `_02` die Boardkamera.** Die bisherigen statischen `playerCam`-/`boardCam`-Einträge der Board-Registry werden dafür nicht mehr verwendet.

Beispiel:
- Room-ID: vollständige Room-ID aus dem Match
- Board-ID: `GT4J7TX2`
- Spielerkamera: `room_<RoomId>_GT4J7TX2_01`
- Boardkamera: `room_<RoomId>_GT4J7TX2_02`

Beispiel mit einer vollständigen Room-ID:
- `room_11111111111111111111111111111111_GT4J7TX2_01`
- `room_11111111111111111111111111111111_GT4J7TX2_02`

Die Viewer-Videos laufen über HTTPS und einen eingeschränkten lokalen WebRTC/WHEP-Proxy. Der Proxy erlaubt nur die Wiedergabe von Kameras, die zu einem als laufend gespeicherten Match gehören. Er erlaubt kein WHIP-Publishing und reicht weder Zuschauerpasswort noch Board-API-Key weiter. Die Daten werden nicht transcodiert, der Browser verbindet sich per WebRTC mit MediaMTX. Der vorhandene UDP/ICE-Port 8189 muss erreichbar sein. Der HTTPS-Proxy allein garantiert keine ICE-Erreichbarkeit, abhängig vom Zuschauernetz kann TURN nötig sein.

MediaMTX muss das Lesen der betreffenden Pfade durch die lokale Verbindung erlauben. Beispiel eines **zusätzlichen Eintrags in der bestehenden Liste authInternalUsers** (keinen zweiten YAML-Hauptabschnitt anlegen; vorhandene Publish-Einträge nicht löschen):
```yaml
  - user: any
    ips: ["127.0.0.1"]
    permissions:
      - action: read
        path: dart1_player
      - action: read
        path: dart1_board
```
Weitere Pfade entsprechend ergänzen. Nicht pauschal Publish- oder API-Rechte vergeben. Die konfigurierten Streaming-Pfade und aktiven FFmpeg-Publisher werden durch die Zuschauerinstallation nicht angelegt.

**Sicherheit:** Die neue Seite, Spielstand-API und Kamera-Proxy sind passwortgeschützt. Wenn dein früherer direkter MediaMTX-HTTP-Port 8889 weiterhin öffentlich zugänglich ist und anonyme Leser zulässt, können diese bestehenden Direktstreams außerhalb dieser Seite weiterhin aufgerufen werden. Wenn du alle Zuschauerzugriffe über die geschützte Seite erzwingen möchtest, passe die vorhandene MediaMTX-Konfiguration an (vorher prüfen, ob andere Clients Port 8889 nutzen):
```yaml
webrtc: yes
webrtcAddress: 127.0.0.1:8889
webrtcLocalUDPAddress: :8189
webrtcAdditionalHosts: [92.5.56.122]
```
Nur vorhandene Zeilen bearbeiten, keine doppelten YAML-Keys. Bei Verwendung weiterer HTTPS-Proxies/Clients erst deren Abhängigkeiten prüfen. Neustart von MediaMTX nur zwischen Spielen/Streams. Port 8889/TCP dann ggf. in Oracle Cloud schließen. 443/TCP, 8189/UDP (ICE) und 8890/UDP (SRT-Publisher, falls genutzt) nicht schließen. Die Bindung an Loopback ist für den HTTP/Signalisierungsdienst; die Medien selbst laufen weiterhin per WebRTC.

Dokumentation:
- https://mediamtx.org/docs/read/web-browsers
- https://mediamtx.org/docs/features/expose-the-server-in-a-subfolder
- https://mediamtx.org/docs/features/authentication

## 3. Prüfen
```bash
sudo systemctl status dart-live-viewer --no-pager
sudo journalctl -u dart-live-viewer -n 40 --no-pager
curl -i https://status.nextdartexperience.com/multiplayer/live
```
Ohne Zugangsdaten wird HTTP 401 mit Realm DART Live Zuschauer erwartet. Das Installationsskript prüft anonymen Zugriff auf HTML, API und Kamera-Proxy sowie den lokalen Dienst. Falls die Seite „Keine laufenden Spiele“ anzeigt, mit zwei registrierten Automaten ein Match erstellen und starten.

Bei einer Kamera ohne Bild:
- Prüfen, ob der FFmpeg/SRT-Publisher läuft.
- Stimmen MediaMTX-Pfad und gespeicherte Kamera-Zuordnung genau überein?
- Ist der WebRTC-Listener auf 127.0.0.1:8889 erreichbar?
- Ist Lesen dieses Pfades vom lokalen Proxy erlaubt?
- Sind ICE-Kandidaten, UDP 8189 und ggf. TURN korrekt eingerichtet?
- Unterstützt der Browser den verwendeten Codec? H.264 ohne B-Frames ist eine typische kompatible Konfiguration.

Der gespeicherte Status "running" ist keine Bestätigung einer aktuellen Clientverbindung. Das Datum der letzten Spielaktion ist deshalb sichtbar. Wenn die Verbindung zur Datenbank/Seite abbricht, werden alte Spielstände ausdrücklich als möglicherweise veraltet markiert. Beendet der Server ein Match, verschwindet es beim nächsten Poll; die eingebetteten Frames werden entfernt. Der Viewer zählt nicht als Multiplayer-Client, da er keinen SignalR-Hub verwendet. Bei V1 wird mangels Rundenfeld „Runde –“ angezeigt.

## 4. Zuschauer-Zugangsdaten
Passwort ändern:
```bash
sudo htpasswd -B /etc/nginx/dart-live.htpasswd dartviewer
```
Weitere Zuschauer-Accounts:
```bash
sudo htpasswd -B /etc/nginx/dart-live.htpasswd zuschauer2
```
Nicht -c verwenden, sonst wird eine bestehende Passwortdatei ersetzt. Keine Adminkennwörter oder Board-Keys verteilen. Nur den vorgesehenen Zuschauern Zugriff geben; Spieler über die Kameraübertragung informieren.

## 5. Lokale Tests und Grenzen
```bash
python3 -m unittest discover -v
```
Die sechs Tests prüfen u.a. V1/V2-kompatiblen Spielstand, committed SQLite-Updates, Ausschluss von RoomCodes/Undo/Keys, read-only SQL, Kamera-Whitelist, Schutz vor WHIP, geschützten HTTP-Zugriff sowie WHEP-POST/PATCH/DELETE und Location-Umschreibung an einem lokalen MediaMTX-Test-Stub. JavaScript und Shell wurden auf Syntax geprüft. Ein optionaler Browser-Smoke-Test (browser_smoke.py) liegt bei; hierfür sind Playwright und ein tatsächlich installiertes Chromium erforderlich. In der Erstellungsumgebung fehlte die ausführbare Chromium-Binärdatei, sodass dieser Browser-Test nicht durchlaufen konnte.

Der reale MediaMTX-WebRTC-Handshake sowie der Nginx- und Ubuntu-Deploy wurden nicht auf deinem Oracle-Server geprüft. Die Seite wird mit dieser ZIP nicht automatisch veröffentlicht. Die Source-Dateien benötigen keine externen JavaScript-Bibliotheken, die HTML-Seite keinen CDN-Zugriff.
