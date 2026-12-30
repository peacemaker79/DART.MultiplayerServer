import json
import sqlite3
import tempfile
import threading
import unittest
import urllib.request
import urllib.error
from pathlib import Path
from http.server import ThreadingHTTPServer,BaseHTTPRequestHandler
import live

ROOM="1"*32
LOBBY="2"*32
COMPLETE="3"*32
SECRET="a"*64
class StubMedia(BaseHTTPRequestHandler):
    def log_message(self,*args):pass
    def response(self,status,body=b"",headers=()):
        self.send_response(status)
        for k,v in headers:self.send_header(k,v)
        self.send_header("Content-Length",str(len(body)))
        self.end_headers()
        if body:self.wfile.write(body)
    def do_GET(self):
        self.server.received.append((self.command,self.path,dict(self.headers)))
        self.response(200,b"player",(("Content-Type","text/html"),))
    def do_OPTIONS(self):self.response(204,headers=(("Link",'<stun:127.0.0.1:3478>; rel="ice-server"'),))
    def do_POST(self):
        self.server.received.append((self.command,self.path,dict(self.headers)))
        self.rfile.read(int(self.headers["Content-Length"]))
        self.response(201,b"v=0\r\n",(("Content-Type","application/sdp"),("Location","/"+self.path.split("/")[1]+"/whep/abc-123"),("ETag","*")))
    def do_PATCH(self):
        self.rfile.read(int(self.headers["Content-Length"]))
        self.response(204)
    def do_DELETE(self):self.response(200)

class LiveTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory()
        self.db=Path(self.temp.name)/"matches.db"
        self.c=sqlite3.connect(self.db)
        self.c.execute("PRAGMA journal_mode=WAL")
        self.c.execute("CREATE TABLE matches(id TEXT PRIMARY KEY, code TEXT, status TEXT,version INTEGER,state_json TEXT,undo_json TEXT)")
        self.state={"roomId":ROOM,"roomCode":"SECRET-ROOM-CODE","status":"running","isPublic":True,"version":1,
            "players":[{"boardId":"dart1","name":"Michel","remaining":121,"legsWon":1,"playerCam":"cam1","boardCam":"cam2","tokenSha256":SECRET},
                       {"boardId":"dart2","name":"Thomas","remaining":184,"legsWon":0,"playerCam":"cam3","boardCam":"cam4"}],
            "lastDart":{"boardId":"dart1","segment":20,"multiplier":3,"score":60,"commandId":"SECRET-COMMAND"},
            "currentVisit":[{"boardId":"dart1","segment":20,"multiplier":3}],
            "currentPlayerBoardId":"dart1","legNumber":2,"roundNumber":5,"firstToLegs":3,
            "startScore":501,"doubleOut":True,"updatedAtUtc":"2026-12-18T10:00:00Z"}
        self.insert(self.state)
        lobby=dict(self.state,roomId=LOBBY,status="lobby")
        self.insert(lobby)
        self.insert(dict(self.state,roomId=COMPLETE,status="completed"))
        self.insert(dict(self.state,roomId="4"*32,isPublic=False))
        legacy=dict(self.state,roomId="5"*32);legacy.pop("isPublic")
        self.insert(legacy)
        self.c.commit()

    def tearDown(self):
        self.c.close()
        self.temp.cleanup()
    def insert(self,state):
        self.c.execute("INSERT INTO matches VALUES(?,?,?,?,?,?)",(state["roomId"],"SECRET-ROOM-CODE",state["status"],state["version"],json.dumps(state),"SECRET-UNDO"))
    def test_projection(self):
        data=live.matches(self.db)
        self.assertEqual([ROOM],[m["roomId"] for m in data["matches"]])
        m=data["matches"][0]
        self.assertEqual(121,m["players"][0]["remaining"])
        self.assertEqual(5,m["roundNumber"])
        self.assertEqual(60,m["lastDart"]["score"])
        self.assertEqual(live.camera_name(ROOM,"dart1",1),m["players"][0]["playerCam"])
        self.assertEqual(live.camera_name(ROOM,"dart1",2),m["players"][0]["boardCam"])
        dumped=json.dumps(data)
        for secret in ("SECRET-ROOM-CODE","SECRET-COMMAND","SECRET-UNDO",SECRET):
            self.assertNotIn(secret,dumped)
    def test_reads_committed_updates_and_v1(self):
        self.state.pop("roundNumber")
        self.state["players"][0]["remaining"]=101
        self.c.execute("UPDATE matches SET version=2,state_json=? WHERE id=?",(json.dumps(self.state),ROOM))
        # Reader sees committed state rather than uncommitted writes.
        self.assertEqual(121,live.matches(self.db)["matches"][0]["players"][0]["remaining"])
        self.c.commit()
        updated=live.matches(self.db)["matches"][0]
        self.assertEqual(101,updated["players"][0]["remaining"])
        self.assertIsNone(updated["roundNumber"])
    def test_camera_whitelist(self):
        cam=live.camera_name(ROOM,"dart1",1)
        self.assertEqual((ROOM,cam,""),live.camera_route(self.db,f"{live.BASE}/camera/{ROOM}/{cam}/","GET"))
        for room,badcam,tail,method in [(LOBBY,cam,"","GET"),(COMPLETE,cam,"","GET"),("4"*32,cam,"","GET"),("5"*32,cam,"","GET"),
              (ROOM,"unrelated","","GET"),(ROOM,cam,"whip","POST"),(ROOM,cam,"publish","GET"),
              (ROOM,cam,"whep","GET"),(ROOM,cam,"whep","DELETE"),(ROOM,cam,"../reader.js","GET")]:
            with self.assertRaises(live.Rejected):live.camera_route(self.db,f"{live.BASE}/camera/{room}/{badcam}/{tail}",method)
        self.c.execute("UPDATE matches SET status='aborted' WHERE id=?",(ROOM,))
        self.c.commit()
        self.assertFalse(live.allowed_camera(self.db,ROOM,cam))
    def test_rewrite_location(self):
        cam=live.camera_name(ROOM,"dart1",1)
        self.assertEqual(f"{live.BASE}/camera/{ROOM}/{cam}/whep/abc-123",live.rewrite_location(f"/{cam}/whep/abc-123",ROOM,cam))
        for bad in ("/other/whep/abc",f"/{cam}/whip/abc",f"/{cam}/whep/../x"):
            with self.assertRaises(live.Rejected):live.rewrite_location(bad,ROOM,"cam1")
    def test_read_only(self):
        with live.connect(self.db) as c:
            with self.assertRaises(sqlite3.OperationalError):c.execute("DELETE FROM matches")
    def test_http_end_to_end_stub(self):
        media=ThreadingHTTPServer(("127.0.0.1",0),StubMedia)
        media.received=[]
        server=ThreadingHTTPServer(("127.0.0.1",0),live.Handler)
        server.proxy_token=b"c"*64
        server.db=self.db
        server.media_port=media.server_port
        for s in (media,server):threading.Thread(target=s.serve_forever,daemon=True).start()
        origin=f"http://127.0.0.1:{server.server_port}"
        def call(path,method="GET",body=None,auth=True,headers=None):
            hdr=dict(headers or {})
            if auth:hdr["X-Dart-Live-Proxy"]="c"*64
            req=urllib.request.Request(origin+path,data=body,method=method,headers=hdr)
            try:
                with urllib.request.urlopen(req,timeout=4) as r:return r.status,r.read(),r.headers
            except urllib.error.HTTPError as e:return e.code,e.read(),e.headers
        try:
            self.assertEqual(403,call(live.BASE,auth=False)[0])
            self.assertEqual(200,call(live.BASE)[0])
            self.assertEqual(200,call(live.BASE+"/live.js")[0])
            self.assertEqual(403,call(live.BASE+"/api/matches",auth=False)[0])
            st,body,_=call(live.BASE+"/api/matches")
            self.assertEqual(200,st)
            self.assertEqual(1,len(json.loads(body)["matches"]))
            stream=live.camera_name(ROOM,"dart1",1)
            cam=live.BASE+f"/camera/{ROOM}/{stream}/"
            self.assertEqual(403,call(cam,auth=False)[0])
            st,body,h=call(cam,headers={"Authorization":"Basic secret","Cookie":"secret"})
            self.assertEqual(200,st)
            self.assertEqual(b"player",body)
            self.assertEqual("SAMEORIGIN",h["X-Frame-Options"])
            self.assertNotIn("Authorization",media.received[-1][2])
            self.assertNotIn("Cookie",media.received[-1][2])
            self.assertEqual(200,call(cam+"reader.js")[0])
            self.assertEqual(204,call(cam+"whep","OPTIONS")[0])
            self.assertEqual(403,call(cam+"whep","POST",b"v=0",headers={"Content-Type":"application/sdp","Origin":"https://evil.invalid"})[0])
            self.assertEqual(404,call(cam+"whip","POST",b"v=0")[0])
            post={"Origin":live.ORIGIN,"Content-Type":"application/sdp"}
            st,_,h=call(cam+"whep","POST",b"v=0",headers=post)
            self.assertEqual(201,st)
            self.assertEqual(cam+"whep/abc-123",h["Location"])
            self.assertEqual(204,call(h["Location"],"PATCH",b"a=ice-ufrag:test",headers={"Origin":live.ORIGIN,"Content-Type":"application/trickle-ice-sdpfrag","If-Match":"*"})[0])
            self.assertEqual(200,call(h["Location"],"DELETE",headers={"Origin":live.ORIGIN})[0])
        finally:
            for s in (server,media):s.shutdown();s.server_close()
if __name__=="__main__":unittest.main()
