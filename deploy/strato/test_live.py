import json
import sqlite3
import tempfile
import unittest
from pathlib import Path
import live

ROOM="1"*32
LOBBY="2"*32
PRIVATE="3"*32
BOARD="dart1"

class LiveTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory()
        self.db=Path(self.temp.name)/"matches.db"
        self.c=sqlite3.connect(self.db)
        self.c.execute("CREATE TABLE matches(id TEXT PRIMARY KEY,status TEXT,version INTEGER,state_json TEXT)")
        self.state={
            "roomId":ROOM,"roomCode":"A1B2C3D4","status":"running","isPublic":True,"version":1,
            "players":[
                {"boardId":BOARD,"name":"Michel","remaining":121,"legsWon":1,"dartsThrown":12,"dartsInLeg":3,
                 "apiKey":"DO_NOT_EXPOSE","playerCam":"legacy-player","boardCam":"legacy-board"},
                {"boardId":"dart2","name":"Thomas","remaining":184,"legsWon":0,"dartsThrown":9,"dartsInLeg":0}
            ],
            "lastDart":{"boardId":BOARD,"segment":20,"multiplier":3,"score":60,"commandId":"SECRET-COMMAND"},
            "currentVisit":[{"boardId":BOARD,"segment":20,"multiplier":3}],
            "lastCompletedVisit":[],"currentPlayerBoardId":BOARD,"legNumber":2,"roundNumber":5,
            "firstToLegs":3,"startScore":501,"doubleOut":True,"updatedAtUtc":"2026-12-30T06:00:00Z"
        }
        self.insert(self.state)
        self.insert(dict(self.state,roomId=LOBBY,status="lobby"))
        self.insert(dict(self.state,roomId=PRIVATE,isPublic=False))
        self.insert(dict(self.state,roomId="4"*32,roomCode="NOT-VALID"))
        self.c.commit()

    def tearDown(self):
        self.c.close()
        self.temp.cleanup()

    def insert(self,state):
        self.c.execute("INSERT INTO matches VALUES(?,?,?,?)",
                       (state["roomId"],state["status"],state["version"],json.dumps(state)))

    def test_public_running_projection(self):
        data=live.matches(self.db)
        self.assertEqual([ROOM],[m["roomId"] for m in data["matches"]])
        m=data["matches"][0]
        self.assertEqual("A1B2C3D4",m["roomCode"])
        self.assertEqual(121,m["players"][0]["remaining"])
        self.assertEqual(5,m["roundNumber"])
        self.assertEqual(60,m["lastDart"]["score"])
        dumped=json.dumps(data)
        for secret in ("DO_NOT_EXPOSE","SECRET-COMMAND","legacy-player","legacy-board"):
            self.assertNotIn(secret,dumped)

    def test_camera_whitelist(self):
        prefix=f"{live.BASE}/camera/{ROOM}/{BOARD}/01/"
        self.assertEqual((ROOM,"room_A1B2C3D4_dart1_01",""),
                         live.camera_route(self.db,prefix,"GET"))
        self.assertEqual((ROOM,"room_A1B2C3D4_dart1_02",""),
                         live.camera_route(self.db,f"{live.BASE}/camera/{ROOM}/{BOARD}/02/","GET"))
        for path,method in [
            (f"{live.BASE}/camera/{LOBBY}/{BOARD}/01/","GET"),
            (f"{live.BASE}/camera/{PRIVATE}/{BOARD}/01/","GET"),
            (f"{live.BASE}/camera/{ROOM}/unknown/01/","GET"),
            (f"{live.BASE}/camera/{ROOM}/{BOARD}/03/","GET"),
            (f"{live.BASE}/camera/{ROOM}/{BOARD}/01/whip","POST"),
        ]:
            with self.assertRaises(live.Rejected):
                live.camera_route(self.db,path,method)
        self.c.execute("UPDATE matches SET status='aborted' WHERE id=?",(ROOM,))
        self.c.commit()
        self.assertIsNone(live.allowed_camera(self.db,ROOM,BOARD,"01"))

    def test_rewrite_location(self):
        cam="room_A1B2C3D4_dart1_01"
        self.assertEqual(
            f"{live.BASE}/camera/{ROOM}/dart1/01/whep/abc-123",
            live.rewrite_location(f"/{cam}/whep/abc-123",ROOM,cam)
        )
        for bad in ("/other/whep/abc",f"/{cam}/whip/abc",f"/{cam}/whep/../x"):
            with self.assertRaises(live.Rejected):
                live.rewrite_location(bad,ROOM,cam)

    def test_read_only(self):
        with live.connect(self.db) as c:
            with self.assertRaises(sqlite3.OperationalError):
                c.execute("DELETE FROM matches")

if __name__=="__main__":
    unittest.main()
