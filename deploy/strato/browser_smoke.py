"""Optional local browser smoke test: requires Playwright + Chromium."""
import json
import os
import threading
from http.server import ThreadingHTTPServer
from playwright.sync_api import sync_playwright
from test_live import LiveTests,StubMedia
import live

fixture=LiveTests()
fixture.setUp()
media=ThreadingHTTPServer(("127.0.0.1",0),StubMedia)
media.received=[]
server=ThreadingHTTPServer(("127.0.0.1",0), live.Handler)
server.proxy_token=b"c"*64
server.db=fixture.db
server.media_port=media.server_port
for s in (media,server):threading.Thread(target=s.serve_forever,daemon=True).start()
try:
    with sync_playwright() as p:
        browser=p.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH"),headless=True,args=["--no-sandbox"])
        page=browser.new_page(viewport={"width":1330,"height":880},extra_http_headers={"X-Dart-Live-Proxy":"c"*64})
        errors=[]
        page.on("pageerror",lambda error:errors.append(str(error)))
        page.goto(f"http://127.0.0.1:{server.server_port}{live.BASE}")
        page.locator(".player").first.wait_for()
        assert page.locator(".score").first.inner_text()=="121"
        assert page.locator(".player.current h3").inner_text()=="Michel"
        assert page.locator(".room").count()==2
        page.screenshot(path="/tmp/dart-live-desktop.png",full_page=True)
        page.get_by_role("button",name="Spielerkamera").first.click()
        page.locator("iframe").first.wait_for()
        page.locator("iframe").first.evaluate("(node)=>node.dataset.testIdentity='keep'")
        page.get_by_role("button",name="Boardkamera").first.click()
        assert page.locator("iframe").count()==2
        fixture.state["players"][0]["remaining"]=101
        fixture.c.execute("UPDATE matches SET version=2,state_json=? WHERE id=?",(json.dumps(fixture.state),fixture.state["roomId"]))
        fixture.c.commit()
        page.wait_for_function("document.querySelector('.score').textContent === '101'",timeout=6000)
        assert page.locator("iframe").first.get_attribute("data-test-identity")=="keep"
        page.locator(".room").nth(1).click()
        assert page.locator("iframe").count()==0
        page.locator(".room").first.click()
        assert page.locator(".score").first.inner_text()=="101"
        page.set_viewport_size({"width":390,"height":844})
        page.screenshot(path="/tmp/dart-live-mobile.png",full_page=True)
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
        assert not errors,errors
        browser.close()
finally:
    for s in (server,media):s.shutdown();s.server_close()
    fixture.tearDown()
print("Browser test passed: match selection, score updates, stable camera iframes, mobile layout.")
