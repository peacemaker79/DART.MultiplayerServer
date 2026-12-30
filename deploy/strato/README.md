# DART Live-Spielübersicht – Ubuntu HTTPS
Eigenständige Zuschaueransicht für das bestehende Next Dart Experience / DART.MultiplayerServer V1 und V2.
Adresse nach Installation: **https://status.nextdartexperience.com/multiplayer/live**

## Inhalt
- Liste laufender Multiplayer-Partien und Lobbys.
- Spielstand (501 Double Out), am Wurf befindlicher Spieler, Legs, Runde (mit V2), Restpunkte, aktuelle/zuletzt abgeschlossene Aufnahme und letzter geworfener Dart.
- Pro Spieler zwei schaltbare MediaMTX-WebRTC-Kameras: Spielerkamera und Boardkamera. Kameras werden nicht beim Punkte-Refresh neu geladen; sie sind standardmäßig aus, um Zuschauerbandbreite zu sparen.
- Automatische Aktualisierung alle 1,5 Sekunden und responsive Ansicht für Smartphones.
- Öffentliche laufende Matches sind ohne Anmeldung sichtbar; private Matches benötigen eine Match-Passwortprüfung und je nach Einstellung ein NDE-Konto.
- Private Zuschauerberechtigungen sind an genau eine Room-ID gebunden. Spielstand und beide Kameras prüfen dieselbe signierte HttpOnly-Cookie-Berechtigung.
- Rein lesender Zugriff auf den bereits vorhandenen SQLite-Matchstand. Für die neue Zuschauer-Login-Route ist ein .NET-Neubau und Neustart des MultiplayerServers erforderlich; die Viewer-Installation selbst führt diesen Schritt nicht aus. Keine Datenbankmigration und keine Änderung der UWP-App. MediaMTX wird durch das Installationsskript nicht neu gestartet.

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

Vor der Installation muss /etc/dart-live/spectator-jwt.key mit exakt demselben Wert wie NDE_JWT_SIGNING_KEY des laufenden dart-multiplayer.service angelegt sein (mindestens 32 Bytes, root:dartmulti, Modus 0640). Den Schlüssel niemals in GitHub oder Chat speichern. Außerdem muss der Multiplayer-Dienst NDE_SPECTATOR_AUTH_URL auf die HTTPS-Adresse der PHP-Datei api/spectator-auth.php setzen; NDE_MULTIPLAYER_HMAC_SECRET muss mit dem PHP-Host übereinstimmen.

Die Datei api/spectator-auth.php aus diesem Repository nach /STRATO-apps/wordpress_02/api/spectator-auth.php hochladen. Sie verwendet die vorhandene ../config.php-Verbindung und dieselbe private HMAC-Konfiguration wie board-auth.php. Danach sudo bash install.sh ausführen. Der Dienst heißt dart-live-viewer.service (Loopback 5086).

Die Seite prüft Datenbank und HTTPS und benötigt keine neue öffentliche Portweiterleitung. Die bestehende HTTPS-Config wird gesichert; bei einem Fehler der neuen Nginx-Einbindung wird diese zurückgesetzt. Der globale dartviewer-Basic-Auth-Schutz wird durch die matchbezogene Anmeldung ersetzt.

## 2. Kameras
Öffne ein laufendes Match und schalte je Spieler „Spielerkamera“ oder „Boardkamera“ ein. Beide lassen sich parallel anzeigen. Die MediaMTX-Pfade werden aus dem RoomCode und der Board-ID des laufenden Matches gebildet. **`_01` ist die Spielerkamera, `_02` die Boardkamera.** Die bisherigen statischen `playerCam`-/`boardCam`-Einträge der Board-Registry werden dafür nicht mehr verwendet.

Beispiel:
- RoomCode: `A1B2C3D4`
- Board-ID: `GT4J7TX2`
- Spielerkamera: `room_A1B2C3D4_GT4J7TX2_01`
- Boardkamera: `room_A1B2C3D4_GT4J7TX2_02`

Die öffentliche PHP-Seite übergibt Room-ID, Board-ID und Kamera-Suffix an den HTTPS-Proxy. Der Proxy prüft anhand der SQLite-Matchdaten, ob das Match noch läuft, öffentlich ist oder eine gültige Zuschauerberechtigung für genau diese Room-ID besitzt und das Board dazugehört. Erst dann bildet er intern den MediaMTX-Pfad. Er erlaubt kein WHIP-Publishing und reicht weder Zuschauerpasswort noch Board-API-Key weiter. Die Daten werden nicht transcodiert; der Browser verbindet sich per WebRTC mit MediaMTX. Der vorhandene UDP/ICE-Port 8189 muss erreichbar sein. Abhängig vom Zuschauernetz kann TURN nötig sein.

MediaMTX muss dem lokalen Proxy-Lesezugriff auf genau diese Pfade erlauben. Ergänze in der bestehenden Liste `authInternalUsers` beim bereits vorhandenen lokalen `user: any`-Eintrag (keinen zweiten YAML-Hauptabschnitt anlegen; vorhandene Publish-Einträge nicht löschen):
```yaml
  - user: any
    pass:
    ips: ["127.0.0.1"]
    permissions:
      - action: read
        path: "~^room_[A-Fa-f0-9]{8}_[A-Za-z0-9][A-Za-z0-9_-]{0,63}_(01|02)$"
```
Das ist eine pfadbegrenzte Regex-Freigabe; keine Publish-, API- oder sonstigen Rechte hinzufügen. MediaMTX unterstützt Regex-Pfade mit einem vorangestellten `~`. <https://mediamtx.org/docs/features/authentication> Die konfigurierten Streaming-Pfade und aktiven FFmpeg-Publisher werden durch die Viewer-Installation nicht angelegt.

**Sicherheit:** Öffentliche Spiele sind frei sichtbar. Private Spiele, ihre Spielstände und beide Kamera-Streams erfordern eine gültige, serverseitig signierte Berechtigung für genau diese Room-ID. Das Match-Passwort wird nie im Browser gespeichert; das Konto-Passwort wird nur zur NDE-Prüfung übertragen. Wenn dein früherer direkter MediaMTX-HTTP-Port 8889 weiterhin öffentlich zugänglich ist und anonyme Leser zulässt, können diese bestehenden Direktstreams außerhalb dieser Seite weiterhin aufgerufen werden. Wenn du alle Zuschauerzugriffe über die geschützte Seite erzwingen möchtest, passe die vorhandene MediaMTX-Konfiguration an (vorher prüfen, ob andere Clients Port 8889 nutzen):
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
Die Live-Seite und öffentliche Match-API sollen ohne globale Zugangsdaten HTTP 200 liefern. Das Installationsskript prüft HTTPS-Seite, öffentliche Match-API und lokalen Proxy-Dienst. Private Anmeldung und Kameras müssen anschließend mit einem echten privaten Testmatch geprüft werden. Falls die Seite „Keine laufenden Spiele“ anzeigt, mit zwei registrierten Automaten ein Match erstellen und starten.

Bei einer Kamera ohne Bild:
- Prüfen, ob der FFmpeg/SRT-Publisher läuft.
- Stimmen MediaMTX-Pfad und gespeicherte Kamera-Zuordnung genau überein?
- Ist der WebRTC-Listener auf 127.0.0.1:8889 erreichbar?
- Ist Lesen dieses Pfades vom lokalen Proxy erlaubt?
- Sind ICE-Kandidaten, UDP 8189 und ggf. TURN korrekt eingerichtet?
- Unterstützt der Browser den verwendeten Codec? H.264 ohne B-Frames ist eine typische kompatible Konfiguration.

Der gespeicherte Status "running" ist keine Bestätigung einer aktuellen Clientverbindung. Das Datum der letzten Spielaktion ist deshalb sichtbar. Wenn die Verbindung zur Datenbank/Seite abbricht, werden alte Spielstände ausdrücklich als möglicherweise veraltet markiert. Beendete öffentliche Matches verschwinden aus der Liste. Ein privates Match bleibt über seinen RoomCode bis zu zwei Stunden nach Abschluss abrufbar; Kameras werden nach Matchende nicht mehr freigegeben. Der Viewer zählt nicht als Multiplayer-Client, da er keinen SignalR-Hub verwendet. Bei V1 wird mangels Rundenfeld „Runde –“ angezeigt.

## 4. Privater Zuschauerzugriff
Beim Erstellen eines privaten Matches legt der Host ein separates Match-Passwort fest und kann anonymes Zuschauen freigeben. Zuschauer geben RoomCode und Match-Passwort auf der Live-Seite ein. Ist anonymes Zuschauen deaktiviert, wird zusätzlich ein aktiviertes NDE-Konto verlangt; die Automaten-ID spielt dabei keine Rolle. Auch bei anonymem Zuschauen bleibt das Match-Passwort erforderlich.

Die signierte Zuschauer-Cookie ist HttpOnly, Secure und SameSite=Strict und enthält nur die freigegebene Room-ID. Sie wird vom Proxy nicht an MediaMTX weitergereicht. Ein privates Match ist bis zwei Stunden nach Abschluss abrufbar; danach wird der Zugriff durch die Match-Datenbankprüfung abgelehnt. Die Kamera-Weiterleitung ist nur für laufende Matches aktiv.

Die alte Datei /etc/nginx/dart-live.htpasswd wird nicht mehr verwendet und kann nach erfolgreicher Umstellung separat entfernt.

## 5. Lokale Tests und Grenzen
```bash
python3 -m unittest discover -v
```
Die sechs Tests prüfen u.a. V1/V2-kompatiblen Spielstand, committed SQLite-Updates, Ausschluss von RoomCodes/Undo/Keys, read-only SQL, Kamera-Whitelist, Schutz vor WHIP, geschützten HTTP-Zugriff sowie WHEP-POST/PATCH/DELETE und Location-Umschreibung an einem lokalen MediaMTX-Test-Stub. JavaScript und Shell wurden auf Syntax geprüft. Ein optionaler Browser-Smoke-Test (browser_smoke.py) liegt bei; hierfür sind Playwright und ein tatsächlich installiertes Chromium erforderlich. In der Erstellungsumgebung fehlte die ausführbare Chromium-Binärdatei, sodass dieser Browser-Test nicht durchlaufen konnte.

Der reale MediaMTX-WebRTC-Handshake sowie der Nginx- und Ubuntu-Deploy wurden nicht auf deinem Oracle-Server geprüft. Die Seite wird mit dieser ZIP nicht automatisch veröffentlicht. Die Source-Dateien benötigen keine externen JavaScript-Bibliotheken, die HTML-Seite keinen CDN-Zugriff.
