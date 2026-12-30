#!/usr/bin/env python3
"""Read-only DART live scoreboard + constrained, same-origin MediaMTX WebRTC proxy."""
import argparse
import base64
import ipaddress
import datetime
import hmac
import http.client
import http.server
import json
import re
import sqlite3
import time
from http.cookies import SimpleCookie
from urllib.parse import parse_qs, urlsplit
from contextlib import closing
from pathlib import Path

BASE="/multiplayer/live"
ORIGIN="https://status.nextdartexperience.com"
DB=Path("/var/lib/dart-multiplayer/matches.db")
TOKEN=Path("/etc/dart-live/proxy-token")
JWT_KEY=Path("/etc/dart-live/spectator-jwt.key")
JWT_ISSUER="NDE.MultiplayerServer"
CAMERA_CONFIG=Path("/etc/dart-cameras/config.json")
ROOT=Path(__file__).resolve().parent
MAX_BODY=262144
MAX_RESPONSE=2*1024*1024
ID=r"[A-Za-z0-9][A-Za-z0-9_-]{0,63}"
ROOM=r"[0-9a-f]{32}"
SESSION=r"[A-Za-z0-9_-]{1,128}"
CAM=re.compile(rf"^{BASE}/camera/({ROOM})/({ID})/(01|02)/(|reader\.js|whep|whep/{SESSION})$")
ID_RE=re.compile(rf"^{ID}$")
ROOM_RE=re.compile(rf"^{ROOM}$")

class Rejected(Exception):
    def __init__(self,status,error):
        super().__init__(error)
        self.status=status
        self.error=error

def valid_id(value):
    return value if isinstance(value,str) and ID_RE.fullmatch(value) else None

def number(value,default=0,limit=1_000_000):
    return value if type(value) is int and 0<=value<=limit else default

def short(value,limit=100):
    return value[:limit] if isinstance(value,str) else ""

def dart(raw):
    if not isinstance(raw,dict): return None
    segment,multiplier=raw.get("segment"),raw.get("multiplier")
    if type(segment) is not int or type(multiplier) is not int: return None
    if not ((segment==0 and multiplier==0) or (1<=segment<=20 and 1<=multiplier<=3) or (segment==25 and multiplier in (1,2))): return None
    return {"boardId":valid_id(raw.get("boardId")), "segment":segment,"multiplier":multiplier,
            "score":segment*multiplier,"bust":raw.get("bust") is True,
            "legWon":raw.get("legWon") is True,"remainingAfter":number(raw.get("remainingAfter"),None,501)}

def visit(raw):
    if not isinstance(raw,list):return []
    return [d for x in raw[:3] if (d:=dart(x)) is not None]

def sanitize(row,allow_private=False):
    room,status,version,state_json=row
    if not isinstance(room,str) or not ROOM_RE.fullmatch(room) or status not in ("running","completed"):
        return None
    raw=json.loads(state_json)
    if not isinstance(raw,dict) or raw.get("status")!=status or raw.get("roomId")!=room:
        return None
    is_public=raw.get("isPublic") is True
    if not is_public and not allow_private:
        return None
    if status=="completed":
        ended=raw.get("updatedAtUtc")
        try:
            ended_at=datetime.datetime.fromisoformat(ended.replace("Z","+00:00"))
            if datetime.datetime.now(datetime.timezone.utc)>ended_at+datetime.timedelta(hours=2):
                return None
        except (AttributeError,TypeError,ValueError):
            return None
    ps=raw.get("players")
    if not isinstance(ps,list) or not 1<=len(ps)<=4:return None
    players=[]
    seen=set()
    for p in ps:
        if not isinstance(p,dict):return None
        bid=valid_id(p.get("boardId"))
        if not bid or bid in seen:return None
        seen.add(bid)
        players.append({"boardId":bid,"name":short(p.get("name")) or bid,
                        "remaining":number(p.get("remaining"),501,501),
                        "legsWon":number(p.get("legsWon"),0,9),
                        "dartsThrown":number(p.get("dartsThrown")),
                        "dartsInLeg":number(p.get("dartsInLeg")),
                        "playerCam":valid_id(p.get("playerCam")) if status=="running" else None,
                        "boardCam":valid_id(p.get("boardCam")) if status=="running" else None})
    updated=short(raw.get("updatedAtUtc"),48)
    room_code=raw.get("roomCode")
    if not isinstance(room_code,str) or not re.fullmatch(r"[0-9A-Fa-f]{8}",room_code):return None
    return {"roomId":room,"roomCode":room_code.upper(),"isPublic":is_public,"status":status,"version":number(version,0,2**53-1),
            "gameTypeId":"zeroone_501","startScore":number(raw.get("startScore"),501,501),
            "doubleOut":raw.get("doubleOut") is True,
            "firstToLegs":number(raw.get("firstToLegs"),1,9),
            "legNumber":number(raw.get("legNumber"),0,30),
            "roundNumber":number(raw.get("roundNumber"),None,100000),
            "currentPlayerBoardId":valid_id(raw.get("currentPlayerBoardId")),
            "dartsInVisit":number(raw.get("dartsInVisit"),0,3),
            "currentVisit":visit(raw.get("currentVisit")),
            "lastCompletedVisit":visit(raw.get("lastCompletedVisit")),
            "lastDart":dart(raw.get("lastDart")),"players":players,"updatedAtUtc":updated}

def connect(db):
    c=sqlite3.connect(Path(db).resolve().as_uri()+"?mode=ro",uri=True,timeout=2)
    c.execute("PRAGMA query_only=ON")
    return c

def spectator_claims(cookie_header):
    if not cookie_header:
        return None
    try:
        cookie=SimpleCookie()
        cookie.load(cookie_header)
        token=cookie["nde_live_spectator"].value
        parts=token.split(".")
        if len(parts)!=3:return None
        header=json.loads(base64.urlsafe_b64decode(parts[0]+"==="))
        claims=json.loads(base64.urlsafe_b64decode(parts[1]+"==="))
        if not isinstance(header,dict) or header.get("alg")!="HS256":return None
        key=JWT_KEY.read_bytes()
        if len(key)<32:return None
        signed=(parts[0]+"."+parts[1]).encode("ascii")
        expected=base64.urlsafe_b64encode(hmac.new(key,signed,"sha256").digest()).rstrip(b"=").decode("ascii")
        if not hmac.compare_digest(expected,parts[2]):return None
        now=int(time.time())
        aud=claims.get("aud")
        if (claims.get("iss")!=JWT_ISSUER or
            not (aud=="NDE.LiveViewer" or isinstance(aud,list) and "NDE.LiveViewer" in aud) or
            claims.get("role")!="spectator" or
            not isinstance(claims.get("roomId"),str) or not ROOM_RE.fullmatch(claims["roomId"]) or
            type(claims.get("exp")) is not int or claims["exp"]<=now or
            type(claims.get("nbf",0)) not in (int,float) or claims.get("nbf",0)>now+30):
            return None
        return claims
    except (KeyError,ValueError,TypeError,OSError,json.JSONDecodeError):
        return None

def matches(db,room_code=None,claims=None):
    with closing(connect(db)) as c:
        if room_code:
            if not re.fullmatch(r"[0-9A-Fa-f]{8}",room_code):return {"matches":[],"updatedAt":int(time.time())}
            rows=c.execute("SELECT id,status,version,state_json FROM matches WHERE code=? AND status IN ('running','completed')",(room_code.upper(),)).fetchall()
        else:
            rows=c.execute("SELECT id,status,version,state_json FROM matches WHERE status='running' LIMIT 201").fetchall()
    result=[]
    skipped=0
    for row in rows[:200]:
        try:
            raw=json.loads(row[3])
            is_private=not (isinstance(raw,dict) and raw.get("isPublic") is True)
            authorized=bool(claims and claims.get("roomId")==row[0])
            m=sanitize(row,allow_private=authorized)
            if m and (room_code is None or m["isPublic"] or authorized):
                result.append(m)
            elif is_private and room_code and not authorized:
                skipped+=1
            elif not is_private and m is None:
                skipped+=1
        except (TypeError,ValueError):skipped+=1
    result.sort(key=lambda m:(m["updatedAtUtc"],m["roomId"]),reverse=True)
    return {"matches":result,"truncated":len(rows)>200 if not room_code else False,"invalidRows":skipped,"updatedAt":int(time.time())}

def allowed_camera(db,room,board,suffix,claims=None):
    with closing(connect(db)) as c:
        row=c.execute("SELECT id,status,version,state_json FROM matches WHERE id=? AND status='running'",(room,)).fetchone()
    if not row:return None
    try:
        raw=json.loads(row[3])
        is_public=isinstance(raw,dict) and raw.get("isPublic") is True
        authorized=bool(claims and claims.get("roomId")==room)
        m=sanitize(row,allow_private=authorized)
    except (TypeError,ValueError):return None
    if not m or (not is_public and not authorized) or not any(p["boardId"]==board for p in m["players"]):return None
    return f"room_{m['roomCode']}_{board}_{suffix}"

def camera_route(db,path,method,claims=None):
    match=CAM.fullmatch(path)
    if not match:raise Rejected(404,"camera_not_found")
    room,board,suffix,tail=match.groups()
    allowed=(method=="GET" and tail in ("","reader.js") or
             method in ("OPTIONS","POST") and tail=="whep" or
             method in ("PATCH","DELETE") and tail.startswith("whep/"))
    if not allowed:raise Rejected(405,"method_not_allowed")
    cam=allowed_camera(db,room,board,suffix,claims)
    if not cam:raise Rejected(403,"camera_not_authorized")
    return room,cam,tail

def rewrite_location(location,room,cam):
    u=urlsplit(location)
    path=u.path
    if not path.startswith("/"):
        if path.startswith("whep/"):path="/"+cam+"/"+path
        elif re.fullmatch(SESSION,path):path="/"+cam+"/whep/"+path
    media=re.fullmatch(r"room_[A-Fa-f0-9]{8}_([A-Za-z0-9][A-Za-z0-9_-]{0,63})_(01|02)",cam)
    if not media or u.query or u.fragment or not re.fullmatch(rf"/{re.escape(cam)}/whep/{SESSION}",path):
        raise Rejected(502,"invalid_media_location")
    board,suffix=media.groups()
    return BASE+"/camera/"+room+"/"+board+"/"+suffix+"/whep/"+path.rsplit("/",1)[1]

class Handler(http.server.BaseHTTPRequestHandler):
    server_version="DartLive"
    sys_version=""
    def setup(self):
        super().setup()
        self.connection.settimeout(12)
    def log_message(self,*args):pass
    def auth(self):
        secret=self.headers.get("X-Dart-Live-Proxy","").encode("utf-8")
        if not hmac.compare_digest(secret,self.server.proxy_token):
            raise Rejected(403,"forbidden")
    def send(self,status,raw=b"",mime="application/json",headers=(),camera=False):
        self.send_response(status)
        self.send_header("Content-Type",mime)
        self.send_header("Cache-Control","no-store")
        self.send_header("X-Content-Type-Options","nosniff")
        self.send_header("Referrer-Policy","no-referrer")
        self.send_header("Permissions-Policy","camera=(), microphone=(), geolocation=()")
        self.send_header("X-Frame-Options","SAMEORIGIN" if camera else "DENY")
        csp=("default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'unsafe-inline'; "
             "connect-src 'self'; media-src 'self' blob:; frame-ancestors 'self'; base-uri 'none'"
             if camera else "default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'self'; frame-src 'self'; base-uri 'none'; frame-ancestors 'none'")
        self.send_header("Content-Security-Policy",csp)
        for k,v in headers:self.send_header(k,v)
        self.send_header("Content-Length",str(len(raw)))
        self.send_header("Connection","close")
        self.end_headers()
        if raw:self.wfile.write(raw)
        self.close_connection=True
    def json(self,status,obj):
        self.send(status,json.dumps(obj,ensure_ascii=False,separators=(",",":")).encode("utf-8"),"application/json; charset=utf-8")
    def proxy_camera(self,path,method,claims=None):
        room,cam,tail=camera_route(self.server.db,path,method,claims)
        if method in ("POST","PATCH","DELETE") and self.headers.get("Origin")!=ORIGIN:
            raise Rejected(403,"invalid_origin")
        if self.headers.get("Transfer-Encoding"):raise Rejected(400,"invalid_body")
        length=int(self.headers.get("Content-Length","0"))
        if not 0<=length<=MAX_BODY:raise Rejected(413,"body_too_large")
        mime=self.headers.get("Content-Type","").split(";")[0].strip().lower()
        if method=="POST" and mime!="application/sdp":raise Rejected(415,"invalid_content_type")
        if method=="PATCH" and mime!="application/trickle-ice-sdpfrag":raise Rejected(415,"invalid_content_type")
        body=self.rfile.read(length) if length else None
        if body is not None and len(body)!=length:raise Rejected(400,"invalid_body")
        if body and method not in ("POST","PATCH"):raise Rejected(400,"invalid_body")
        headers={k:self.headers[k] for k in ("Content-Type","If-Match","Accept") if k in self.headers}
        # No browser/admin credentials, Origin, cookies, or arbitrary user headers sent upstream.
        upstream="/"+cam+"/"+tail
        if tail=="":upstream+="?autoplay=true&muted=true&controls=true&playsInline=true"
        conn=http.client.HTTPConnection("127.0.0.1",self.server.media_port,timeout=10)
        try:
            conn.request(method,upstream,body=body,headers=headers)
            resp=conn.getresponse()
            raw=resp.read(MAX_RESPONSE+1)
            if len(raw)>MAX_RESPONSE:raise Rejected(502,"media_response_too_large")
            if resp.status in (301,302,303,307,308):raise Rejected(502,"unexpected_media_redirect")
            out=[]
            for k,v in resp.getheaders():
                if k.lower()=="location":out.append(("Location",rewrite_location(v,room,cam)))
                elif k.lower() in ("etag","link","accept-patch"):out.append((k,v))
            # Suppress upstream credential prompts; API keys must not be entered in this viewer.
            status=403 if resp.status==401 else resp.status
            content=resp.getheader("Content-Type","application/octet-stream")
            self.send(status,raw,content,out,camera=True)
        except (OSError,http.client.HTTPException):
            raise Rejected(502,"media_unavailable")
        finally:conn.close()
    def handle_http(self,method):
        try:
            self.auth()
            u=urlsplit(self.path)
            if u.scheme or u.netloc or u.fragment:raise Rejected(400,"invalid_path")
            claims=spectator_claims(self.headers.get("Cookie",""))
            if u.path.startswith(BASE+"/camera/"):
                self.proxy_camera(u.path,method,claims)
            elif method=="GET":
                if u.query and u.path!=BASE+"/api/matches":raise Rejected(400,"invalid_query")
                if u.path in (BASE,BASE+"/"):
                    self.send(200,(ROOT/"live.html").read_bytes(),"text/html; charset=utf-8")
                elif u.path==BASE+"/live.js":
                    self.send(200,(ROOT/"live.js").read_bytes(),"application/javascript; charset=utf-8")
                elif u.path==BASE+"/api/matches":
                    query=parse_qs(u.query,keep_blank_values=True)
                    room_codes=query.get("roomCode",[])
                    if len(query)>1 or len(room_codes)>1:raise Rejected(400,"invalid_query")
                    self.json(200,matches(self.server.db,room_codes[0] if room_codes else None,claims))
                else:raise Rejected(404,"not_found")
            else:raise Rejected(404,"not_found")
        except Rejected as e:self.json(e.status,{"error":e.error})
        except (ValueError,UnicodeError):self.json(400,{"error":"bad_request"})
        except (sqlite3.Error,OSError):self.json(503,{"error":"database_or_service_unavailable"})
    def do_GET(self):self.handle_http("GET")
    def do_OPTIONS(self):self.handle_http("OPTIONS")
    def do_POST(self):self.handle_http("POST")
    def do_PATCH(self):self.handle_http("PATCH")
    def do_DELETE(self):self.handle_http("DELETE")

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--db",type=Path,default=DB)
    parser.add_argument("--port",type=int,default=5086)
    args=parser.parse_args()
    token=TOKEN.read_bytes().strip()
    if not re.fullmatch(b"[a-f0-9]{64}",token):raise SystemExit("Invalid proxy token")
    if not JWT_KEY.is_file() or len(JWT_KEY.read_bytes())<32:
        raise SystemExit("Missing or invalid /etc/dart-live/spectator-jwt.key")
    matches(args.db) # Fail at startup if the existing database is unreadable.
    server=http.server.ThreadingHTTPServer(("127.0.0.1",args.port),Handler)
    server.proxy_token=token
    server.db=args.db
    server.media_port=8889
    print("DART Live: private listener",flush=True)
    server.serve_forever()

if __name__=="__main__":main()
