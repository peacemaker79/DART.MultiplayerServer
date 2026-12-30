"use strict";
const $=id=>document.getElementById(id);
const base="/multiplayer/live";
  const cameraBase=base+"/camera";
let games=[], selected=null, cards=new Map(), rendered=null, loading=false, privateRoomCode=null, privateMatch=null;
const el=(tag,cls,text)=>{const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined)e.textContent=text;return e;};
const dartLabel=d=>d.segment===0?"MISS":d.segment===25?(d.multiplier===2?"DB":"SB"):(["","S","D","T"][d.multiplier]+d.segment);
function statusText(m){return m.status==="running"?"Laufend":m.status==="completed"?"Beendet":"Lobby";}
function setText(node,text){if(node.textContent!==String(text))node.textContent=text;}
function renderRooms(){
  const wrap=$("rooms"), running=games.filter(x=>x.status==="running"&&x.isPublic===true).length;
  setText($("count"),running+" öffentliche Spiele laufen");
  // Preserve focused selection and avoid replacing identical list nodes every poll.
  const signature=JSON.stringify(games.map(g=>[g.roomId,g.status,g.isPublic,g.players.map(p=>p.name),g.firstToLegs,selected===g.roomId]));
  if(wrap.dataset.signature===signature)return;wrap.dataset.signature=signature;
  wrap.replaceChildren();
  games.forEach(m=>{
    const b=el("button","room");b.type="button";b.setAttribute("aria-pressed",String(m.roomId===selected));
    b.append(el("span","pill live",m.isPublic===true?"Öffentlich · Live":"Privat · Live"),
      el("div","room-title",m.players.map(p=>p.name).join(" vs ")),
      el("span","room-bottom",m.players.length+" Spieler · First to "+m.firstToLegs));
    b.addEventListener("click",()=>{selected=m.roomId;renderRooms();renderGame();});
    wrap.appendChild(b);
  });
}
function cameraToggle(c,kind,button){
  const suffix=kind==="playerCam"?"01":"02";
  const active=c.feeds.get(kind);
  if(active){active.remove();c.feeds.delete(kind);button.setAttribute("aria-pressed","false");return;}
  const wrapper=el("div","feed"),frame=el("iframe");frame.title=c.player.name+" – "+(kind==="playerCam"?"Spielerkamera":"Boardkamera");
  frame.allow="autoplay; fullscreen";frame.allowFullscreen=true;
  frame.src=cameraBase+"/"+encodeURIComponent(c.matchId)+"/"+encodeURIComponent(c.player.boardId)+"/"+suffix+"/?autoplay=true&muted=true&controls=true&playsInline=true";
  wrapper.append(frame,el("p","",kind==="playerCam"?"Spielerkamera":"Boardkamera"));
  c.feedArea.appendChild(wrapper);c.feeds.set(kind,wrapper);button.setAttribute("aria-pressed","true");
}
function buildCard(m,p){
  const node=el("article","player"), top=el("div","player-top"), identity=el("div","identity"),
    turn=el("span","pill live","Am Wurf"), name=el("h3","",p.name), bid=el("div","bid",p.boardId),
    r=el("div"), score=el("div","score"), scoreCaption=el("div","score-caption","Restpunkte"),
    detail=el("div","player-detail"), legs=el("span"), thrown=el("span"), visit=el("div","visit"),
    cameras=el("div","camera-area"), actions=el("div","camera-actions"), feedArea=el("div","feeds");
  identity.append(turn,name,bid);r.append(score,scoreCaption);top.append(identity,r);detail.append(legs,thrown);
  cameras.append(actions,feedArea);node.append(top,detail,visit,cameras);
  const c={node,turn,name,bid,score,legs,thrown,visit,cameras,feedArea,feeds:new Map(),buttons:new Map(),player:p,matchId:m.roomId};
  for(const [kind,label] of [["playerCam","Spielerkamera"],["boardCam","Boardkamera"]]){
    const b=el("button","toggle",label);b.type="button";b.setAttribute("aria-pressed","false");
    b.addEventListener("click",()=>cameraToggle(c,kind,b));actions.appendChild(b);c.buttons.set(kind,b);
  }
  return c;
}
function updateCard(c,m,p){
  const old=c.player;c.player=p;
  const turn=m.status==="running"&&m.currentPlayerBoardId===p.boardId;
  c.node.classList.toggle("current",turn);c.turn.hidden=!turn;
  setText(c.name,p.name);setText(c.bid,p.boardId);setText(c.score,m.status==="running"?p.remaining:"–");
  setText(c.legs,p.legsWon+" Legs");setText(c.thrown,p.dartsThrown+" Darts");
  let darts=m.currentVisit.filter(d=>d.boardId===p.boardId),label="Aktuelle Aufnahme";
  if(!darts.length){darts=m.lastCompletedVisit.filter(d=>d.boardId===p.boardId);label="Letzte Aufnahme";}
  const sig=JSON.stringify([label,darts]);
  if(c.visit.dataset.signature!==sig){
    c.visit.dataset.signature=sig;c.visit.replaceChildren(el("span","muted",darts.length?label:"Aufnahme: –"));
    darts.forEach(d=>c.visit.appendChild(el("span","dart"+(d.bust?" bust":""),dartLabel(d)+(d.bust?" · Bust":""))));
    if(darts.length)c.visit.appendChild(el("span","muted",darts.some(d=>d.bust)?"0 Punkte":darts.reduce((sum,d)=>sum+d.score,0)+" Pkt."));
  }
  for(const [kind,b] of c.buttons){
    if(m.status!=="running"){
      c.feeds.get(kind)?.remove();c.feeds.delete(kind);b.setAttribute("aria-pressed","false");
    }
    b.disabled=m.status!=="running";
  }
  c.cameras.hidden=m.status!=="running";
}
function renderGame(){
  const m=games.find(g=>g.roomId===selected);
  if(!m){$("match").hidden=true;$("empty").hidden=false;$("players").replaceChildren();cards.clear();rendered=null;
    $("empty").replaceChildren(el("h2","","Keine laufenden Spiele"),el("p","","Sobald ein Spiel erstellt wird, erscheint es hier automatisch."));return;}
  $("empty").hidden=true;$("match").hidden=false;
  setText($("mode"),m.startScore+(m.doubleOut?" Double Out":""));
  const updated=Date.parse(m.updatedAtUtc);
  setText($("activity"),Number.isFinite(updated)?"Letzte Spielaktion: "+new Date(updated).toLocaleString("de-DE"):"Spielzeit nicht verfügbar");
  setText($("matchStatus"),statusText(m));$("matchStatus").className="pill "+(m.status==="running"?"live":"wait");
  setText($("leg"),"Leg "+(m.legNumber||"–"));setText($("round"),"Runde "+(m.roundNumber||"–"));
  setText($("target"),"First to "+m.firstToLegs);
  const signature=m.roomId+":"+m.players.map(p=>p.boardId).join(",");
  if(rendered!==signature){
    $("players").replaceChildren();cards.clear();rendered=signature;
    m.players.forEach(p=>{const c=buildCard(m,p);cards.set(p.boardId,c);$("players").appendChild(c.node);});
  }
  m.players.forEach(p=>updateCard(cards.get(p.boardId),m,p));
  const d=m.lastDart,person=d&&m.players.find(p=>p.boardId===d.boardId);
  setText($("last"),d?"Letzter Dart: "+(person?.name||d.boardId||"")+" · "+dartLabel(d)+" · "+d.score+" Pkt."+(d.bust?" · Bust":"")+(d.legWon?" · Leg gewonnen":""):"Noch kein Dart registriert.");
}
async function refresh(){
 if(loading)return;loading=true;$("refresh").disabled=true;
 try{
  const response=await fetch(base+"/api/matches",{cache:"no-store",credentials:"same-origin"});
  if(!response.ok)throw new Error("HTTP "+response.status);
  const data=await response.json();if(!Array.isArray(data.matches))throw new Error("Ungültige Antwort");
  const publicGames=data.matches.filter(g=>g.isPublic===true);
  privateMatch=null;
  if(privateRoomCode){
    const privateResponse=await fetch(base+"/api/matches?roomCode="+encodeURIComponent(privateRoomCode),{cache:"no-store",credentials:"same-origin"});
    if(privateResponse.ok){
      const privateData=await privateResponse.json();
      privateMatch=Array.isArray(privateData.matches)?privateData.matches.find(g=>g.isPublic!==true)||null:null;
    }
  }
  games=publicGames.concat(privateMatch&&!publicGames.some(g=>g.roomId===privateMatch.roomId)?[privateMatch]:[]);
  if(!games.some(g=>g.roomId===selected))selected=privateMatch?.roomId||games[0]?.roomId||null;
  renderRooms();renderGame();$("dot").classList.remove("bad");
  setText($("sync"),"Aktuell · "+new Date(data.updatedAt*1000).toLocaleTimeString("de-DE"));
  const warning=!!(data.truncated||data.invalidRows);
  $("alert").hidden=!warning;setText($("alert"),warning?"Einige Spiele konnten nicht angezeigt werden.":"");
 }catch(e){
  $("dot").classList.add("bad");setText($("sync"),"Verbindung unterbrochen");
  $("alert").hidden=false;setText($("alert"),"Keine aktuellen Serverdaten verfügbar. Angezeigte Spielstände können veraltet sein.");
 }finally{loading=false;$("refresh").disabled=false;}
}
$("refresh").addEventListener("click",refresh);
$("spectatorLogin").addEventListener("submit",async event=>{
  event.preventDefault();
  const button=$("loginButton"),message=$("loginMessage");
  button.disabled=true;setText(message,"Anmeldung wird geprüft …");
  const roomCode=$("roomCode").value.trim().toUpperCase();
  try{
    const response=await fetch(base+"/api/spectator-login",{
      method:"POST",credentials:"same-origin",cache:"no-store",
      headers:{"Content-Type":"application/json"},
      body:JSON.stringify({
        roomCode,
        matchPassword:$("matchPassword").value,
        username:$("ndeUsername").value.trim(),
        password:$("ndePassword").value
      })
    });
    const data=await response.json().catch(()=>({}));
    if(!response.ok||data.success!==true)throw new Error("Zugangsdaten ungültig oder Zuschauerzugriff nicht freigegeben.");
    privateRoomCode=roomCode;privateMatch=null;
    $("ndePassword").value="";$("matchPassword").value="";
    setText(message,"Zugang bestätigt. Spiel wird geladen …");
    const lookup=await fetch(base+"/api/matches?roomCode="+encodeURIComponent(roomCode),{cache:"no-store",credentials:"same-origin"});
    if(!lookup.ok)throw new Error("Spielstand konnte nicht geladen werden.");
    const lookupData=await lookup.json();
    privateMatch=Array.isArray(lookupData.matches)?lookupData.matches.find(g=>g.isPublic!==true)||null:null;
    if(!privateMatch)throw new Error("Das Match ist nicht mehr verfügbar oder der Zugriff ist abgelaufen.");
    games=games.filter(g=>g.roomId!==privateMatch.roomId);games.push(privateMatch);
    selected=privateMatch.roomId;renderRooms();renderGame();
    setText(message,"Privates Spiel geöffnet.");
  }catch(error){setText(message,error.message||"Anmeldung fehlgeschlagen.");}
  finally{button.disabled=false;}
});
refresh();setInterval(refresh,1500);
