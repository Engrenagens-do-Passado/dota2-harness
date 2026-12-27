'use strict';
// Headless smoke test of the existing loopback player. Chrome profile and screenshots live in the lease.
const {spawn}=require('node:child_process'),fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {setTimeout:delay}=require('node:timers/promises');
const replayId=process.env.HELDOTA_REPLAY_ID || fs.readFileSync(path.join(__dirname,'..','private','replay-id.txt'),'utf8').trim();
assert.match(replayId,/^[0-9]{10}$/);
const dir=process.env.TEMP;
assert.ok(dir.toLowerCase().startsWith('c:\\sweet-temp\\'));
const chrome=spawn(process.env.CHROME_PATH||'C:/Program Files/Google/Chrome/Application/chrome.exe',
  ['--headless=new','--no-first-run','--disable-background-networking','--disable-sync','--disable-extensions',
    '--disable-gpu','--mute-audio','--remote-debugging-pipe','--user-data-dir='+fs.mkdtempSync(path.join(dir,'player-')),'about:blank'],
  {windowsHide:true,stdio:['ignore','ignore','ignore','pipe','pipe']});
let next=0,buf='',sessionId;
const waiting=new Map(),errors=[];
chrome.stdio[4].setEncoding('utf8');
chrome.stdio[4].on('data',chunk=>{
  const rows=(buf+chunk).split('\0');buf=rows.pop();
  for(const line of rows){
    const msg=JSON.parse(line);
    if(msg.method==='Runtime.exceptionThrown')errors.push(msg.params.exceptionDetails.exception?.description);
    if(!waiting.has(msg.id))continue;
    const {resolve,reject}=waiting.get(msg.id);waiting.delete(msg.id);
    if(msg.error)reject(new Error(msg.error.message));else resolve(msg.result);
  }
});
function cmd(method,params={}){
  return new Promise((resolve,reject)=>{
    const id=++next;waiting.set(id,{resolve,reject});
    chrome.stdio[3].write(JSON.stringify({id,method,params,sessionId})+'\0');
  });
}
async function js(expression){
  const r=await cmd('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
  if(r.exceptionDetails)throw new Error(r.exceptionDetails.exception?.description);
  return r.result.value;
}
async function until(condition){
  for(let i=0;i<120;i++){
    if(await js(condition))return;
    await delay(200);
  }
  throw new Error(JSON.stringify([condition,errors,await js('document.body.innerText.slice(0,900)')]));
}
async function screenshot(name){
  const shot=await cmd('Page.captureScreenshot',{format:'png',captureBeyondViewport:true});
  fs.writeFileSync(path.join(dir,name+'.png'),Buffer.from(shot.data,'base64'));
}
async function checkDesk(){
  const metrics=[];
  const view=async(w,h)=>{
    await cmd('Emulation.setDeviceMetricsOverride',{width:w,height:h,deviceScaleFactor:1,mobile:false});
    await delay(120);
  };
  const bounds=async name=>{
    const result=await js(`(()=>{
      const bounds=k=>$(k).getBoundingClientRect();
      const row=[...$('teams').querySelectorAll('button:first-child span')].map(c=>Math.round(c.getBoundingClientRect().x));
      const headers=[...document.querySelectorAll('.teamColumns span')].map(c=>Math.round(c.getBoundingClientRect().x));
      return {w:innerWidth,h:innerHeight,width:document.documentElement.scrollWidth,
        right:Math.round(innerWidth-document.querySelector('main').getBoundingClientRect().right),
        bottom:Math.round(bounds('teamTotals').bottom),map:Math.round(bounds('world').bottom),
        image:Math.round(bounds('screen').bottom),row,headers};
    })()`);
    metrics.push({name,...result});
    console.log(name,result.w,result.width,result.right,result.bottom,result.map,result.image);
    await screenshot(name+'-'+result.w);
    assert.ok(result.width<=result.w&&result.right<26);
    if(name==='personal-desk'){
      assert.deepEqual(result.row,result.headers);
      assert.equal(await js('$("teamTotals").children.length'),2);
      assert.ok(await js('!$("teamTotals").innerText.includes("—")'));
      assert.ok(result.bottom<=result.h&&result.map<=result.h);
    }else assert.ok(result.image<=result.h);
  };
  await until('$("evidenceGallery").querySelectorAll("canvas").length>=12');
  for(const width of [1366,1920]){await view(width,width===1366?768:1080);await bounds('hud-desk')}
  await js('$("cropQuery").value="Relógio";$("cropQuery").dispatchEvent(new Event("input"))');
  assert.equal(await js('[...$("evidenceGallery").children].filter(c=>!c.hidden).length'),1);
  await js('$("evidenceGallery").querySelector("button").click()');
  await until('focusField?.key==="game.clock"&&boxes&&!source.seeking');
  await js('$("cropOrigin").value="original";$("cropOrigin").dispatchEvent(new Event("change"))');
  await until('$("evidenceGallery").querySelectorAll("canvas").length>1');
  await js('location.hash="replay/'+replayId+'@7474"');
  await until('!$("matchContent").hidden&&$("heroSelect").value==="90"');
  for(const width of [1366,1920]){await view(width,width===1366?768:1080);await bounds('personal-desk')}
  assert.deepEqual(errors,[]);
  fs.writeFileSync(path.join(dir,'desk-results.json'),JSON.stringify(metrics,null,2));
}
async function testLibrary(viewport){
  const rows=await js('fetch("/api/matches").then(r=>r.json())');
  assert.equal(rows.filter(r=>!r.reference).length,8);
  assert.equal(rows.filter(r=>r.reference).length,1);
  const base='http://127.0.0.1:8797/matches/';
  for(const path of [rows[0].id+'/'+rows[0].id+'.dem','common-heroes.json','1234567890/replay.json',rows[0].id+'/player.json']){
    assert.equal((await fetch(base+path,{method:'HEAD'})).status,404);
  }
  let playingSamples=0;
  for(const row of rows.filter(r=>!r.reference)){
    const load=async name=>(await fetch(base+row.id+'/'+name+'.json')).json();
    const [game,hud]=await Promise.all([load('replay'),load('replay-hud')]);
    assert.equal(game.sha256,hud.sha256);
    const ending=hud.gameStates.find(p=>p.state===6).tick;
    const hero=row.common.heroId;
    const stats=new Set(hud.heroes.find(h=>h.heroId===hero).stats.map(s=>s[0]));
    for(const snap of game.snapshots){
      if(snap.tick<game.hornTick||snap.tick>=ending)continue;
      assert.ok(stats.has(snap.tick));
      assert.ok(snap.heroes.some(p=>p[0]===hero&&Number.isFinite(p[1])&&Number.isFinite(p[2])));
      playingSamples++;
    }
  }
  console.log('Personal in-game samples with position and stats:',playingSamples);
  await until('!$("alignment").hidden&&$("alignmentRows").rows.length===7');
  assert.ok(await js('$("alignmentTotal").textContent.includes("6 diferentes")'));
  await js('$("alignment").querySelector("details").open=true');
  await screenshot('player-scores');
  await js('$("alignmentRows").rows[0].querySelector("a").click()');
  await until('!$("matchContent").hidden&&$("matchSelect").value==="9059855376"&&$("replaySeek").value==="43860"');
  assert.equal(await js('$("radiantScore").textContent'),'7');
  for(const r of rows){
    assert.ok(r.hud&&r.winner&&r.seconds>0);
    await js('$("matchSelect").value="'+r.id+'";$("matchSelect").dispatchEvent(new Event("change"))');
    await until('!$("matchContent").hidden&&!$("replayHud").hidden&&$("matchNote").textContent.startsWith("Demo '+r.id+' ")&&$("gameTime").textContent==="00:00"');
    assert.ok(await js('$("matchSelect").length===9&&$("teams").children.length===10&&$("heroSelect").length===11'));
    assert.equal(await js('$("replayEvents").children.length'),r.markers);
    if(!r.reference){
      assert.ok(r.common);
      assert.equal(await js('+$("heroSelect").value'),r.common.heroId);
      assert.equal(await js('$("gameRows").rows.length'),8);
      assert.ok(await js('$("personalRecord").textContent.includes("3 vitórias")'));
    }
    assert.ok(await js('$("download").href.includes("replay.json")&&$("hudDownload").href.includes("replay-hud.json")'));
    await js('$("bookmarks").children[0].click()');
    if(!r.reference)assert.equal(await js('$("hudLink").hash.split("@")[0]'),'#replay/'+r.id);
    const observed=await js(`(()=>{
      let count=0;
      for(const option of [...$('heroSelect').options].slice(1)){
        if($('heroSelect').value!==option.value){
          $('heroSelect').value=option.value;$('heroSelect').dispatchEvent(new Event('change'));
        }
        if(!$('bag').hidden&&$('bagSlots').children.length===9&&$('heroKda').textContent.indexOf('—')<0)count++;
      }
      return count;
    })()`);
    assert.equal(observed,10);
    await js('$("bookmarks").lastElementChild.click()');
    if(!r.reference){
      await js('$("commonButton").click()');
      assert.equal(await js('$("heroKda").textContent'),r.common.kda.join(' / '));
    }
    assert.deepEqual(await js('[+$("radiantScore").textContent,+$("direScore").textContent]'),[r.radiant,r.dire]);
    assert.equal(await js('$("phase").textContent'),'Fim · '+(r.winner===2?'Radiant':'Dire'));
    assert.ok(await js('!$("problem").textContent&&$("replaySeek").value===$("replaySeek").max'));
    console.log(r.id,r.markers,observed,r.radiant,r.dire);
  }
  await js('location.hash="replay"');
  await until('!$("matchContent").hidden&&$("matchNote").textContent.startsWith("Demo '+rows[0].id+' ")');
  await js('$("bookmarks").children[0].click()');
  if(await js('$("heroSelect").value===""'))await js('$("teams").children[0].click()');
  await screenshot('personal-first');
  await js('$("personalGames").open=true');
  await screenshot('personal-history');
  await viewport(390);await delay(150);
  assert.ok(await js('document.documentElement.scrollWidth<=innerWidth'));
  await screenshot('personal-mobile');
  await js('$("spectatorTab").click()');
  await until('!$("videoArea").hidden&&take.view==="spectator"&&!mask.hidden&&$("alignmentTotal").textContent.includes("3 diferentes")');
  assert.deepEqual(errors,[]);
  console.log('OK · library, all heroes, events, scores, winner, links, mobile');
}
async function testRenderer(){
  await cmd('Emulation.setDeviceMetricsOverride',{width:1366,height:768,deviceScaleFactor:1,mobile:false});
  const rows=await js('fetch("/api/matches").then(r=>r.json())');
  const games=rows.filter(r=>r.common);
  assert.ok(games.length);
  for(const row of games){
    const id=row.id,hero=row.common.heroId;
    const tick=await js('fetch("/matches/'+id+'/replay.json").then(r=>r.json()).then(g=>g.hornTick)');
    await js('location.hash="replay/'+id+'@'+tick+'~'+hero+'!3d"');
    await until('$("matchSelect").value==="'+id+'" && !$("matchContent").hidden && !$("dxView").hidden && +$("dxFrame").dataset.tick==='+tick+' && +$("dxFrame").dataset.heroId==='+hero);
    assert.ok(await js('!$("dxRetry").offsetWidth && $("dxFrame").offsetWidth>300 && $("dxFrame").getContext("2d").getImageData(400,400,1,1).data[3]===255'));
    console.log('DX9',id,tick,hero);
  }
  const id=games.at(-1).id,hero=games.at(-1).common.heroId;
  await screenshot('dx-horn');
  await js('$("dxOverview").click()');
  await until('$("dxFrame").dataset.heroId==="0"');
  await screenshot('dx-map');
  await js('$("dxFollow").click();$("dxZoom").value="2";$("dxZoom").dispatchEvent(new Event("change"))');
  await until('+$("dxFrame").dataset.heroId==='+hero);
  await js('$("runReplay").click()');
  const first=await js('+$("dxFrame").dataset.tick');
  await until('+$("dxFrame").dataset.tick>'+first);
  await js('$("runReplay").click()');
  await until('$("dxFrame").dataset.tick===$("replaySeek").value');
  await js('$("replaySeek").value=7474;$("replaySeek").dispatchEvent(new Event("input"))');
  await until('$("dxFrame").dataset.tick==="7474"');
  await screenshot('dx-follow');
  await js('$("map2d").click()');
  await until('!$("world").hidden && $("dxView").hidden && !location.hash.endsWith("!3d")');
  await js('$("map3d").click()');
  await until('$("dxFrame").dataset.tick==="7474" && location.hash.endsWith("!3d")');
  await js('location.hash="replay/'+replayId+'@6024~90!3d"');
  await until('$("matchSelect").value==="'+replayId+'" && $("dxFrame").dataset.tick==="6024"');
  await screenshot('dx-start');
  assert.equal(await js('$("pace").value'),'1');
  if(process.argv.includes('--play30')){
    await cmd('Runtime.evaluate',{expression:'$("dxExpand").click()',userGesture:true});
    await until('document.fullscreenElement===$("dxView") || $("dxView").classList.contains("expanded")');
    console.log('Expanded mode',await js('document.fullscreenElement?.id||"viewport"'));
    await js(`window.ticksSeen=[];
      new MutationObserver(()=>{if($('dxFrame').dataset.tick)
        ticksSeen.push([performance.now(),+$('dxFrame').dataset.tick])})
        .observe($('dxFrame'),{attributes:true,attributeFilter:['data-tick']});
      $('dxRun').click()`);
    await delay(30000);
    await until('+$("dxFrame").dataset.tick>=6924');
    await js('$("dxRun").click()');
    await until('$("dxFrame").dataset.tick===$("replaySeek").value');
    const ticks=await js('ticksSeen');
    const last=ticks.at(-1)[1],elapsed=(ticks.at(-1)[0]-ticks[0][0])/1000;
    const result={matchId:replayId,start:6024,last,elapsed,frames:ticks.length,
      fps:(ticks.length-1)/elapsed,seconds:(last-6024)/30};
    console.log(JSON.stringify(result));
    assert.ok(ticks.every((x,i)=>!i||x[1]>=ticks[i-1][1]));
    assert.ok(ticks.length>=150&&result.seconds>=30&&result.seconds<31);
    fs.writeFileSync(path.join(dir,'dx-playback.json'),JSON.stringify(result,null,2));
    await screenshot('dx-full');
    await js('$("dxExpand").click()');
    await until('!document.fullscreenElement && !$("dxView").classList.contains("expanded")');
  }
  assert.equal(await js('fetch("/api/helengine/'+id+'/9999999/0/1.jpg").then(r=>r.status)'),404);
  assert.equal(await js('fetch("/api/helengine/9999999999/0/0/1.jpg").then(r=>r.status)'),404);
  assert.deepEqual(errors,[]);
  console.log('PASS DX9 playback, pause, seek, camera, zoom, 2D round trip and invalid requests');
}
async function run(){
  const target=(await cmd('Target.getTargets')).targetInfos.find(t=>t.type==='page');
  sessionId=(await cmd('Target.attachToTarget',{targetId:target.targetId,flatten:true})).sessionId;
  await cmd('Runtime.enable');await cmd('Page.enable');
  const viewport=width=>cmd('Emulation.setDeviceMetricsOverride',{width,height:1000,deviceScaleFactor:1,mobile:false});
  await viewport(1400);
  await cmd('Page.navigate',{url:'http://127.0.0.1:8797/'});
  await until('!!document.getElementById("mode")&&document.getElementById("mode").textContent==="Vídeo α"');
  if(process.argv.includes('--dx9'))return testRenderer();
  if(process.argv.includes('--matches'))return testLibrary(viewport);
  if(process.argv.includes('--desk'))return checkDesk();
  for(const view of ['player','spectator']){
    await until('take.view==="'+view+'" && !mask.hidden && !mask.seeking && source.readyState>=2');
    await until('!$("clockReadout").hidden&&$("dialStrip").children.length===31');
    await js('$("dialStrip").children[1].click()');
    assert.equal(await js('$("dialTime").textContent'),view==='player'?'10:28':'14:34');
    assert.ok(await js('$("dialFrame").textContent.includes("Q 60")'));
    await js('jump(0)');
    await until('!mask.seeking&&!source.seeking&&!mask.hidden&&mask.readyState>=2');
    console.log(await js('[take.view,$("values").innerText.slice(0,90),$("mode").textContent]'));
    await screenshot(view);
    await until('!!masks&&!$("legend").children[0].disabled');
    await js('$("legend").children[0].dispatchEvent(new MouseEvent("click",{shiftKey:true}))');
    assert.ok(await js('mask.hidden&&!vector.hidden&&$("mode").textContent==="Filtro"&&activeLayers.size===1'));
    assert.equal(await js('$("sampleLink").hash'),'#'+view+'@0?layers=0');
    assert.ok(await js('vector.getContext("2d").getImageData(0,0,960,540).data.some(x=>x>0)'));
    await screenshot(view+'-filtered');
    await js('$("nextSample").click()');
    await until('!source.seeking&&!vector.hidden&&+$("bar").value>0');
    assert.ok(await js('Number(vector.dataset.sample)===Number($("bar").value)'));
    await js('$("restoreLayers").click();jump(0)');
    await until('!mask.hidden&&!source.seeking&&!mask.seeking&&vector.hidden');
    await js('$("fields").children[1].click()');
    assert.equal(await js('$("values").rows.length'),10);
    assert.ok(await js('$("values").querySelectorAll("button:not(:disabled)").length>0'));
    if(view==='player')assert.ok(await js('$("values").innerText.includes("DRAGON KNIGHT")'));
    await js('$("values").querySelector("button:not(:disabled)").click()');
    assert.ok(await js('!!focusField&&boxes&&ctx.getImageData(0,0,1920,1080).data.some(x=>x>0)'));
    await screenshot(view+'-roster');
    await js('$("values").querySelector("button[aria-pressed=true]").click();$("fields").children[2].click()');
    assert.equal(await js('$("values").rows.length'),9);
    if(view==='spectator')assert.ok(await js('$("values").innerText.includes("power treads")'));
    await screenshot(view+'-items');
    await js('$("fields").children[0].click()');
    await js('$("hud").click();$("keys").children[2].click()');
    await until('!mask.seeking&&!source.seeking&&!mask.hidden&&Math.abs(source.currentTime-mask.currentTime)<.5/60&&lastRow.frame===600');
    await js('$("go").click()');
    await until('source.currentTime>10.3&&!mask.hidden');
    await js('$("go").click()');
    await until('source.paused&&mask.paused&&!mask.seeking&&Math.abs(source.currentTime-mask.currentTime)<.5/60');
    await js('$("sam").click()');assert.ok(await js('mask.hidden'));
    await js('$("sam").click();$("hud").click();jump(1799)');
    await until('!source.seeking&&!mask.seeking&&!mask.hidden&&lastSample.frame===1799&&source.currentTime>29.97');
    await js('$("spectatorTab").click()');
  }
  await viewport(390);await delay(100);await screenshot("mobile-dota");
  assert.ok(await js('document.documentElement.scrollWidth<=innerWidth'));
  await js('location.hash="replay/9059855376"');
  await until('$("teams").children.length===10&&$("replaySeek").value==="25022"');
  assert.ok(await js('source.paused&&mask.paused'));
  assert.equal(await js('$("gameTime").textContent'),'00:00');
  assert.equal(await js('$("replaySeek").max'),'85332');
  assert.ok(await js('$("phaseInfo").textContent.includes("32:15,867")'));
  await js('$("bookmarks").children[0].click()');
  assert.equal(await js('$("gameTime").textContent'),'−00:03');
  assert.equal(await js('$("radiantScore").textContent'),'1');
  assert.equal(await js('$("direScore").textContent'),'0');
  assert.ok(await js('$("teams").innerText.includes("Morto")'));
  assert.ok(await js('document.documentElement.scrollWidth<=innerWidth'));
  await screenshot('replay-mobile');
  await until('!$("replayHud").hidden&&$("heroSelect").length===11');
  await js('location.hash="replay@24932~54"');
  await until('$("heroSelect").value==="54"&&$("heroKda").textContent==="1 / 0 / 0"');
  assert.equal(await js('$("heroGold").textContent'),'232');
  assert.equal(await js('$("metricValue").textContent'),'897');
  assert.equal(await js('$("bagSlots").children.length'),9);
  assert.equal(await js('$("bagEvents").value'),'22322');
  assert.equal(await js('$("hudLink").hash'),'#replay@24932~54');
  assert.ok(await js('document.documentElement.scrollWidth<=innerWidth'));
  await screenshot('hero-mobile');
  await js('$("bagNext").click()');
  assert.equal(await js('$("replaySeek").value'),'26030');
  assert.ok(await js('$("bagSlots").querySelector(".changed").textContent.includes("Tango")'));
  await js('$("bagPrev").click()');
  assert.equal(await js('$("replaySeek").value'),'22322');
  await js('$("bookmarks").children[0].click();$("teams").children[8].click()');
  assert.equal(await js('$("heroKda").textContent'),'0 / 1 / 0');
  await viewport(1400);
  await js('$("teams").children[2].click();$("eventType").value="RoshanKill";$("eventType").dispatchEvent(new Event("change"));$("replayEvents").children[0].click()');
  assert.equal(await js('$("replaySeek").value'),'74230');
  assert.ok(await js('$("selectedPosition").textContent.includes("X ")'));
  await js('$("eventType").value="";$("eventType").dispatchEvent(new Event("change"))');
  assert.equal(await js('$("replayEvents").children.length'),84);
  await screenshot('replay-dota');
  await js('$("teams").children[2].click()');
  assert.ok(await js('$("bag").hidden&&$("metricValue").textContent.includes("Dire")'));
  await screenshot('replay-teams');
  await js('$("heroSelect").value="54";$("heroSelect").dispatchEvent(new Event("change"))');
  await js('$("bookmarks").children[2].click()');
  assert.equal(await js('$("phase").textContent'),'Pausa');
  const stopped=await js('$("gameTime").textContent');
  await js('$("runReplay").click()');await until('+$("replaySeek").value>66060');
  await js('$("runReplay").click()');
  assert.equal(await js('$("gameTime").textContent'),stopped);
  await js('$("bookmarks").lastElementChild.click()');
  assert.deepEqual(await js('[$("radiantScore").textContent,$("direScore").textContent]'),['13','49']);
  assert.equal(await js('$("replaySeek").value'),'85332');
  assert.equal(await js('$("phase").textContent'),'Fim · Dire');
  assert.equal(await js('$("worthEnd").textContent'),'32:15');
  assert.equal(await js('$("heroKda").textContent'),'4 / 10 / 4');
  assert.ok(await js('$("bagNext").disabled'));
  await js('$("teams").children[0].click()');
  assert.equal(await js('$("heroGold").textContent'),'1.514');
  await screenshot('replay-end');
  await js('$("postGame").click();$("replaySeek").value=113080;$("replaySeek").dispatchEvent(new Event("input"))');
  assert.equal(await js('$("phase").textContent'),'Desconexão');
  assert.equal(await js('$("gameTime").textContent'),'32:15');
  assert.equal(await js('$("heroGold").textContent'),'2.901');
  await js('$("postGame").click()');
  assert.equal(await js('$("heroGold").textContent'),'1.514');
  await js('location.hash="replay@85030~54"');await until('$("phase").textContent==="GG · Radiant"');
  await js('$("runReplay").click()');
  await until('$("replaySeek").value==="85332"&&$("runReplay").ariaLabel==="Reproduzir replay"');
  await js('location.hash="replay@96132~3"');
  await until('$("phase").textContent==="Desconexão"&&$("postGame").checked');
  await js('$("playerTab").click()');
  await until('take.view==="player"&&!mask.seeking&&!mask.hidden&&$("replayArea").hidden');
  await js('location.hash="spectator@600?layers=01"');
  await until('take.view==="spectator"&&Number($("bar").value)===600&&activeLayers.size===2&&!vector.hidden&&!source.seeking');
  assert.equal(await js('vector.dataset.sample'),'600');
  await js('$("restoreLayers").click()');
  await until('!mask.hidden&&Math.abs(source.currentTime-mask.currentTime)<.5/60');
  assert.equal(await js('$("problem").textContent'),'');
  assert.deepEqual(errors,[]);
  console.log('Verified clips, layers, seeks, replay, first blood, pause, Roshan, final score and mobile.');
}
const timer=setTimeout(()=>{chrome.kill();process.exitCode=1;console.error('Chrome timeout')},process.argv.includes('--play30')?115000:65000);
run().catch(e=>{console.error(e);process.exitCode=1}).finally(()=>{
  clearTimeout(timer);chrome.stdio[3].write(JSON.stringify({id:++next,method:'Browser.close'})+'\0');
});
