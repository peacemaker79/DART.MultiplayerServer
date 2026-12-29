#!/usr/bin/env bash
set -euo pipefail
[[ $EUID == 0 ]] || { echo "Bitte sudo bash install.sh ausführen."; exit 1; }
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
MAIN=/etc/nginx/snippets/dart-multiplayer.conf
INCLUDE='include /etc/nginx/snippets/dart-live-location.conf;'
DOMAIN=status.nextdartexperience.com
PW=/etc/nginx/dart-live.htpasswd
DB=/var/lib/dart-multiplayer/matches.db
umask 027
for c in python3 nginx curl systemctl; do command -v "$c" >/dev/null; done
id dartmulti >/dev/null
getent group www-data >/dev/null
[[ -f "$MAIN" && ! -L "$MAIN" ]] || { echo "Multiplayer-Nginx-Snippet fehlt."; exit 1; }
runuser -u dartmulti -- test -r "$DB" || { echo "Multiplayer-Datenbank nicht lesbar."; exit 1; }
systemctl is-active --quiet dart-multiplayer.service
nginx -t
[[ "$(curl -sS --max-time 10 --resolve "$DOMAIN:443:127.0.0.1" -o /dev/null -w '%{http_code}' "https://$DOMAIN/multiplayer/health")" == 200 ]] || {
  echo "Multiplayer-HTTPS-Health nicht erreichbar.";exit 1;
}
# Verify schema and read-only access as the actual unprivileged service user first.
runuser -u dartmulti -- python3 - "$DB" <<'PY'
import sqlite3,sys
from pathlib import Path
with sqlite3.connect(Path(sys.argv[1]).as_uri()+"?mode=ro",uri=True) as c:
    c.execute("SELECT id,status,version,state_json FROM matches LIMIT 1").fetchall()
PY
if ! command -v htpasswd >/dev/null; then
  apt-get update
  apt-get install -y apache2-utils
fi
if [[ ! -f "$PW" ]]; then
  echo "Ein eigenes Passwort für Zuschauer (Benutzer dartviewer) festlegen."
  htpasswd -cB "$PW" dartviewer
else
  echo "Vorhandenes Zuschauerpasswort bleibt erhalten."
fi
chown root:www-data "$PW";chmod 0640 "$PW"
install -d -o root -g dartmulti -m 0750 /etc/dart-live
install -d -o root -g root -m 0755 /opt/dart-live-viewer
install -m 0644 -o root -g root "$HERE/live.py" "$HERE/live.html" "$HERE/live.js" /opt/dart-live-viewer/
python3 - <<'PY'
import os,secrets,grp,re
from pathlib import Path
p=Path("/etc/dart-live/proxy-token")
if p.exists():
    token=p.read_text().strip()
else:
    token=secrets.token_hex(32)
    fd=os.open(p,os.O_CREAT|os.O_EXCL|os.O_WRONLY,0o640)
    with os.fdopen(fd,"w") as f:f.write(token+"\n")
if not re.fullmatch("[a-f0-9]{64}",token):raise SystemExit("Invalid proxy token")
os.chown(p,0,grp.getgrnam("dartmulti").gr_gid)
os.chmod(p,0o640)
q=Path("/etc/nginx/snippets/dart-live-proxy-token.conf")
fd=os.open(q,os.O_CREAT|os.O_TRUNC|os.O_NOFOLLOW|os.O_WRONLY,0o600)
with os.fdopen(fd,"w") as f:f.write('proxy_set_header X-Dart-Live-Proxy "'+token+'";\n')
os.chown(q,0,0);os.chmod(q,0o600)
PY
install -m 0644 "$HERE/dart-live-viewer.service" /etc/systemd/system/dart-live-viewer.service
systemctl daemon-reload
systemctl enable dart-live-viewer.service
systemctl restart dart-live-viewer.service
python3 - <<'PY'
import json,time,urllib.request,urllib.error
from pathlib import Path
u="http://127.0.0.1:5086/multiplayer/live/api/matches"
token=Path("/etc/dart-live/proxy-token").read_text().strip()
for _ in range(12):
    try:
        try:urllib.request.urlopen(u,timeout=2)
        except urllib.error.HTTPError as e:
            if e.code!=403:raise
        else:raise SystemExit("Unprotected local endpoint!")
        request=urllib.request.Request(u,headers={"X-Dart-Live-Proxy":token})
        with urllib.request.urlopen(request,timeout=3) as r:assert isinstance(json.load(r)["matches"],list)
        break
    except (OSError,ValueError,AssertionError):time.sleep(1)
else:raise SystemExit("Live-Dienst lokal nicht erreichbar. journalctl -u dart-live-viewer prüfen.")
PY
backup="$(mktemp -d /var/backups/dart-live-XXXXXXXX)"
chmod 0700 "$backup"
cp -p "$MAIN" "$backup/dart-multiplayer.conf"
added=0
rollback() {
    code=$?
    trap - EXIT
    if [[ "$code" != 0 && "$added" == 1 ]]; then
        cp -p "$backup/dart-multiplayer.conf" "$MAIN"
        nginx -t && systemctl reload nginx || true
        echo "Neue Nginx-Einbindung zurückgesetzt. Backup: $backup"
    fi
    exit "$code"
}
trap rollback EXIT
install -m 0644 "$HERE/nginx-live-rate.conf" /etc/nginx/conf.d/dart-live-rate.conf
install -m 0644 "$HERE/nginx-live-location.conf" /etc/nginx/snippets/dart-live-location.conf
install -m 0644 "$HERE/nginx-live-common.conf" /etc/nginx/snippets/dart-live-common.conf
if ! grep -Fxq "$INCLUDE" "$MAIN"; then
    printf '\n%s\n' "$INCLUDE" >> "$MAIN"
    added=1
fi
nginx -t
systemctl reload nginx
ok=0
for _ in $(seq 1 12); do
    headers="$(curl -sS --max-time 5 --resolve "$DOMAIN:443:127.0.0.1" -D - -o /dev/null "https://$DOMAIN/multiplayer/live" || true)"
    if grep -Eq '^HTTP/[^ ]+ 401' <<<"$headers" && grep -iq 'www-authenticate: Basic realm="DART Live Zuschauer"' <<<"$headers"; then ok=1;break;fi
    sleep 1
done
[[ "$ok" == 1 ]] || { echo "HTTPS-Live-Anmeldung nicht gefunden.";exit 1; }
for endpoint in /api/matches /camera/00000000000000000000000000000001/test/; do
    headers="$(curl -sS --max-time 5 --resolve "$DOMAIN:443:127.0.0.1" -D - -o /dev/null "https://$DOMAIN/multiplayer/live$endpoint")"
    grep -Eq '^HTTP/[^ ]+ 401' <<<"$headers"
    grep -iq 'www-authenticate: Basic realm="DART Live Zuschauer"' <<<"$headers"
done
added=0
echo "Fertig: https://$DOMAIN/multiplayer/live"
echo "Benutzer: dartviewer (oder bestehende Zuschauer-Zugangsdaten)"
echo "Backend und HTTPS-Anmeldung geprüft. Multiplayer und MediaMTX wurden nicht neu gestartet."
echo "Achtung: Direkten MediaMTX-HTTP-Port 8889 bei Bedarf auf Loopback beschränken (README)."
