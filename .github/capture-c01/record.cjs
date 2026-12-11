const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs/promises');
const { join } = require('node:path');
const [pw, work] = process.argv.slice(2);
const { chromium } = require(pw);
const markers = [];
const clock = performance.now();
const mark = (stage) => markers.push({stage, elapsed:(performance.now()-clock)/1000});
const html = `<!doctype html><html lang="en"><meta charset="utf-8"><title>GhaylStack CLI onboarding</title>
<style>body{background:#111820;color:#e2e9ee;font:16px/1.5 monospace;margin:50px}h1{font:700 28px system-ui;color:#f0f6fa;margin:0 0 12px}p{color:#abc0cc;margin:0 0 22px}pre{padding:18px;background:#172531;border:1px solid #375263;border-radius:10px;min-height:180px;white-space:pre-wrap}</style>
<main><h1>GhaylStack CLI onboarding</h1><p id="scope"></p><pre id="terminal" aria-label="Observed terminal actions"></pre></main>
<script>async function draw(){const r=await fetch('/status',{cache:'no-store'});const j=await r.json();
 document.getElementById('scope').textContent='Native Linux · isolated local feed · '+j.version+' · '+j.sameSyntheticName;
 document.getElementById('terminal').textContent=j.events.map(e=>e.message+(typeof e.exit==='number'?'  → '+e.exit:'')+(typeof e.durationSeconds==='number'?'   '+e.durationSeconds.toFixed(2)+' s':'')).join('\\n');}
 draw();setInterval(draw,400);</script></html>`;
const shell = http.createServer(async (req,res)=>{
 if(req.url==='/') { res.writeHead(200,{'Content-Type':'text/html; charset=utf-8'}).end(html); return; }
 if(req.url==='/status') {
  res.writeHead(200,{'Content-Type':'application/json'}).end(await fs.readFile(join(work,'status.json')));return;
 }
 res.writeHead(404).end();
});
const wait = (milliseconds)=>new Promise(resolve=>setTimeout(resolve,milliseconds));
async function main() {
 await new Promise(resolve=>shell.listen(0,'127.0.0.1',resolve));
 const origin=`http://127.0.0.1:${shell.address().port}`;
 const portal='http://localhost:5173';
 const browser=await chromium.launch({channel:'chromium',chromiumSandbox:true});
 let context, video;
 try {
  context=await browser.newContext({viewport:{width:1280,height:720},locale:'en-US',colorScheme:'light',
    serviceWorkers:'block',reducedMotion:'reduce',recordVideo:{dir:join(work,'browser'),size:{width:1280,height:720}}});
  const page=await context.newPage(); video=page.video();
  await page.route('**/*',route=>{
   const u=new URL(route.request().url());
   return u.origin===origin||u.origin===portal||!/^https?:$/.test(u.protocol)?route.continue():route.abort();
  });
  const snapshot=JSON.parse(await fs.readFile(join(work,'status.json'),'utf8'));
  await page.goto(origin);
  await page.waitForFunction(()=>document.getElementById("terminal").textContent.length>0);
  mark('measured-cli-actions');
  await wait(3000);
  if(snapshot.apiReady) {
   assert.equal((await page.goto(portal+'/login?culture=en-US',{waitUntil:'domcontentloaded',timeout:45000})).status(),200);
   await page.locator('input[type=email]').waitFor({timeout:45000});
   await page.evaluate(()=>document.fonts.ready.then(()=>true));
   await page.screenshot({path:join(work,'ready.png'),animations:'disabled'});
   mark('actual-ready-page');
   await wait(3000);
   await fs.writeFile(join(work,'page-seen'),'200\n');
  }
  await page.goto(origin);
  const started=performance.now();
  while(true) {
   try { await fs.access(join(work,'capture-finish')); break; } catch (_) {}
   if(performance.now()-started>120000) throw new Error('No completed stop receipt');
   await wait(400);
  }
  mark('stop-receipt');
  await wait(3500);
  await context.close(); context=undefined;
  await video.saveAs(join(work,'capture.webm'));
  await fs.writeFile(join(work,'markers.json'),JSON.stringify({browser:browser.version(),viewport:{width:1280,height:720},stages:markers},null,2)+'\n');
 } finally {
  await context?.close(); await browser.close(); shell.closeAllConnections(); shell.close();
 }
}
main().catch(async ()=>{ shell.closeAllConnections(); shell.close(); process.exitCode=1; });
