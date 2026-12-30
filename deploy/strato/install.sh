#!/usr/bin/env bash
set -euo pipefail
[[ $EUID == 0 ]] || { echo "Bitte sudo bash install.sh ausführen."; exit 1; }
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
MAIN=/etc/nginx/snippets/dart-multiplayer.conf
INCLUDE='include /etc/nginx/snippets/dart-live-location.conf;'
DOMAIN=status.nextdartexperience.com
JWT_KEY=/etc/dart-live/spectator-jwt.key
DB=/var/lib/dart-multiplayer/matches.db
umask 027
for c in python3 nginx curl systemctl stat; do command -v "$c" >/dev/null; done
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
install -d -o root -g dartmulti -m 0750 /etc/dart-live
[[ -f "$JWT_KEY" && ! -L "$JWT_KEY" && "$(stat -c %s "$JWT_KEY")" -ge 32 ]] || {
  echo "Es fehlt $JWT_KEY. Dort muss derselbe NDE_JWT_SIGNING_KEY wie beim dart-multiplayer.service sicher hinterlegt sein."
  echo "Den Schlüssel nicht in GitHub oder Chat eintragen. Danach Rechte auf root:dartmulti 0640 setzen."
  exit 1
}
chown root:dartmulti "$JWT_KEY";chmod 0640 "$JWT_KEY"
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
    code="$(curl -sS --max-time 5 --resolve "$DOMAIN:443:127.0.0.1" -o /dev/null -w '%{http_code}' "https://$DOMAIN/multiplayer/live" || true)"
    if [[ "$code" == 200 ]]; then ok=1;break;fi
    sleep 1
done
[[ "$ok" == 1 ]] || { echo "Öffentliche Live-Seite über HTTPS nicht erreichbar.";exit 1; }
api_code="$(curl -sS --max-time 5 --resolve "$DOMAIN:443:127.0.0.1" -o /dev/null -w '%{http_code}' "https://$DOMAIN/multiplayer/live/api/matches")"
[[ "$api_code" == 200 ]] || { echo "Öffentliche Match-API nicht erreichbar.";exit 1; }
added=0
echo "Fertig: https://$DOMAIN/multiplayer/live"
echo "Öffentliche Matches sind ohne globales Passwort sichtbar."
echo "Private Matches benötigen Match-Passwort und ggf. NDE-Konto."
echo "HTTPS-Seite und öffentliche Match-API geprüft. Private Anmeldung muss mit einem echten privaten Testmatch geprüft werden."
echo "Multiplayer und MediaMTX wurden nicht neu gestartet."
echo "Achtung: Direkten MediaMTX-HTTP-Port 8889 bei Bedarf auf Loopback beschränken (README)."
