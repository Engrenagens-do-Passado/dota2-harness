'use strict';

// Keep a single request in flight and coalesce intermediate ticks during playback.
// Seeking, stopping and changing cameras invalidate both the JPEG and its decode.
function createReplayFrames(){
  const canvas=$('dxFrame'),context=canvas.getContext('2d');
  let wanted,flight,shown,wakeup,lastStart=-Infinity,failed=false,rate=30,holding=false;
  function status(text,error=false){
    $('dxMessage').textContent=text;
    $('dxRetry').hidden=!error;
    $('dxStatus').hidden=!text;
  }
  function clear(){
    clearTimeout(wakeup);wakeup=null;
    wanted=shown=null;failed=holding=false;
    flight?.controller.abort();
    context.clearRect(0,0,canvas.width,canvas.height);
    delete canvas.dataset.tick;
    delete canvas.dataset.heroId;
    $('mapTime').textContent='DX9';
    status('');
  }
  function setRate(value){
    if(![0,5,10,15,30].includes(value)||rate===value)return;
    rate=value;
    clearTimeout(wakeup);wakeup=null;
    if(rate===0&&wanted?.running){
      clear();holding=true;
      status('Pause o replay para atualizar o 3D.');
    }else pump();
  }
  async function pump(){
    if(!wanted||flight||wakeup||failed||shown===wanted.url||document.hidden)return;
    const wait=lastStart+1000/(rate||30)-performance.now();
    if(wait>0){
      wakeup=setTimeout(()=>{wakeup=null;pump()},Math.ceil(wait));
      return;
    }
    const {url,tick,hero}=wanted,controller=new AbortController();
    flight={url,controller};
    const timer=setTimeout(()=>{
      if(!controller.signal.aborted){
        controller.abort();
        error('Tempo de resposta excedido.');
      }
    },50000);
    lastStart=performance.now();
    let bitmap;
    try{
      const response=await fetch(url,{signal:controller.signal,cache:'no-store'});
      if(!response.ok)throw Error(String(response.status));
      const blob=await response.blob();
      if(controller.signal.aborted)return;
      bitmap=await createImageBitmap(blob);
      if(controller.signal.aborted)return;
      context.drawImage(bitmap,0,0,canvas.width,canvas.height);
      canvas.dataset.tick=tick;
      canvas.dataset.heroId=hero;
      $('mapTime').textContent='DX9 · '+tick;
      shown=url;
      status('');
    }catch(e){
      if(!controller.signal.aborted)error('Quadro DX9 indisponível.');
    }finally{
      bitmap?.close();
      clearTimeout(timer);
      flight=null;
      pump();
    }
  }
  function error(message){
    clear();
    failed=true;
    status(message,true);
  }
  function request(id,tick,hero,zoom,running){
    const url='/api/helengine/'+id+'/'+tick+'/'+hero+'/'+zoom+'.jpg';
    if(failed)return;
    if(rate===0&&running){
      if(!holding){
        clear();holding=true;
        status('Pause o replay para atualizar o 3D.');
      }
      return;
    }
    holding=false;
    if(!running&&((flight&&flight.url!==url)||(shown&&shown!==url)))clear();
    if(wanted?.url===url){wanted.running=running;pump();return}
    wanted={url,tick,hero,running};
    if(!shown)status('Carregando quadro DX9…');
    pump();
  }
  return {clear,request,setRate};
}

// Diagram of sampled DEM coordinates. No interpolation of positions or score.
window.matchViewer=(()=>{
  const board=$('world'),pen=board.getContext('2d'),dial=$('replaySeek');
  const labels={FirstBlood:'Primeiro abate',HeroDeath:'Morte',BuildingKill:'Estrutura destruída',RoshanKill:'Roshan',Buyback:'Recompra'};
  const color=t=>t===2?'#76dfcf':'#ff9f99';
  const team=t=>({2:'Radiant',3:'Dire'}[t]||'');
  const clock=sec=>(sec<0?'−':'')+stamp(Math.floor(Math.abs(sec)));
  const title=h=>{
    if(h.heroId===150&&h.name==='hero_150')return 'Bex · ID 150';
    const known=data?.heroNames?.[h.heroId];
    return (known||h.name||'Herói '+h.heroId).toLowerCase().split(/[ _]+/).filter(Boolean)
      .map((s,k)=>k&&['of','the'].includes(s)?s:s[0].toUpperCase()+s.slice(1)).join(' ');
  };
  let game,selected=null,current=null,running=false,frameHandle,lastTime,tick=0,points=[],events=[],lastEvent=-1;
  let generation=0,catalog=[],loadedHud=false;
  const reference='9059855376';
  const address=id=>id===reference?'#replay':'#replay/'+id;
  const pathFor=id=>id===reference?'/':'/matches/'+id+'/';
  const frames=createReplayFrames();
  let dx=false,follow=true;
  let paceChosen=false;
  $('pace').addEventListener('change',()=>{paceChosen=true});
  const suffix=()=>dx?'!3d':'';
  function renderFrame(){
    if(!dx||!game||current===null||document.hidden||$('replayArea').hidden||$('matchContent').hidden)return;
    const hero=follow&&selected?selected:0;
    frames.request(game.matchId,Math.floor(tick),hero,hero?Number($('dxZoom').value):1,running);
  }
  function camera(){
    const tracking=follow&&selected!=null;
    $('dxOverview').setAttribute('aria-pressed',!tracking);
    $('dxFollow').setAttribute('aria-pressed',tracking);
    $('dxFollow').disabled=selected==null;
    $('dxZoom').disabled=!tracking;
    if(!tracking)$('dxZoom').value='1';
    frames.clear();
    renderFrame();
  }
  function view(enabled){
    dx=enabled;
    if(!paceChosen)$('pace').value=dx?'1':'10';
    board.hidden=dx;
    $('dxView').hidden=!dx;
    $('map2d').setAttribute('aria-pressed',!dx);
    $('map3d').setAttribute('aria-pressed',dx);
    $('matchLink').href='#replay/'+game.matchId+suffix();
    for(const row of $('gameRows').rows)row.cells[0].firstChild.href=address(row.dataset.id)+suffix();
    camera();
  }
  function switchView(enabled){
    if(enabled===dx)return;
    current=null;
    view(enabled);
    draw();
    history.replaceState(null,'',address(game.matchId)+'@'+Math.floor(tick)+'~'+(selected??0)+suffix());
  }
  $('map2d').onclick=()=>switchView(false);
  $('map3d').onclick=()=>switchView(true);
  $('dxOverview').onclick=()=>{follow=false;camera()};
  $('dxFollow').onclick=()=>{follow=true;camera()};
  $('dxZoom').onchange=camera;
  $('dxRate').onchange=()=>{
    frames.setRate(Number($('dxRate').value));
    renderFrame();
  };
  const expanded=()=>$('dxView').classList.contains('expanded')||document.fullscreenElement===$('dxView');
  function shrink(){
    $('dxView').classList.remove('expanded');
    if(document.fullscreenElement===$('dxView'))document.exitFullscreen().catch(()=>{});
  }
  $('dxExpand').onclick=async()=>{
    if(expanded()){shrink();return}
    try{
      await $('dxView').requestFullscreen();
    }catch{$('dxView').classList.add('expanded')}
    $('dxExpand').blur();
  };
  window.addEventListener('hashchange',shrink);
  window.addEventListener('keydown',e=>{if(e.key==='Escape'&&expanded())shrink()});
  $('dxFrame').ondblclick=()=>{if(!expanded())$('dxExpand').click()};
  $('dxFrame').onclick=()=>{if(expanded())play()};
  $('dxRun').onclick=()=>{play();$('dxRun').blur()};
  $('dxRetry').onclick=camera;
  document.addEventListener('visibilitychange',renderFrame);
  let phases=[],finish,extended=false,initializing;
  const end=()=>finish?.tick??game.lastTick;
  const limit=()=>extended?game.lastTick:end();
  const phaseLabels={2:'Escolha dos heróis',3:'Estratégia',8:'Apresentação',4:'Pré-jogo',5:'Em jogo',6:'Pós-jogo',7:'Desconexão'};
  function setRange(full){
    extended=!!(finish&&full);$('postGame').checked=extended;dial.max=limit();
  }
  function setPhases(rows){
    const final=rows.find(r=>r.state===6);
    if(!final||![2,3].includes(final.winner)||!(final.tick>game.hornTick&&final.tick<=game.lastTick)||
      !rows.some(r=>r.state===5&&r.tick===game.hornTick)||rows.some((r,i)=>i&&r.tick<=rows[i-1].tick))return;
    phases=rows;finish=final;setRange(false);
    const call=rows.find(r=>r.ggTeam!=null);
    const win=rows.find(r=>r.winner===final.winner);
    $('bookmarks').lastElementChild.remove();
    if(call)bookmark('GG · '+team(call.ggTeam),call.tick);
    if(win)bookmark('Vitória · '+team(win.winner),win.tick);
    bookmark('Fim da partida',final.tick);
    const cutoff=game.snapshots.filter(s=>s.tick<final.tick).length;
    $('phaseInfo').textContent='Fim da partida · '+clock(final.seconds)+','+String(Math.round(1000*(final.seconds%1))).padStart(3,'0')+
      ' · Tick '+final.tick+' · '+(game.snapshots.length-cutoff).toLocaleString('pt-BR')+' amostras posteriores';
    $('matchBounds').hidden=false;
    $('postGame').onchange=()=>{setRange($('postGame').checked);jump(tick)};
  }
  function pause(reset=false){
    running=false;cancelAnimationFrame(frameHandle);
    $('dxRun').textContent='Reproduzir';
    $('runReplay').textContent='▶';$('runReplay').ariaLabel='Reproduzir replay';
    if(dx){
      if(reset||document.hidden||$('replayArea').hidden)frames.clear();
      else renderFrame();
    }
  }
  function jump(n){
    pause(true);
    tick=Math.max(0,Math.min(limit(),Math.round(n)));
    draw();
  }
  function bookmark(label,n){
    const b=document.createElement('button');b.textContent=label;
    b.onclick=()=>jump(n);$('bookmarks').append(b);
  }
  function updateEvents(){
    const type=$('eventType').value;
    events=game.events.filter(e=>!type||e.kind===type);
    $('replayEvents').replaceChildren();
    for(const e of events){
      const button=document.createElement('button'),when=document.createElement('time');
      when.textContent=clock(e.seconds);
      button.append(when,(labels[e.kind]||e.kind)+(e.team?' · '+team(e.team):''));
      button.title='Tick '+e.tick;
      button.onclick=()=>jump(e.tick);
      $('replayEvents').append(button);
    }
    $('eventCount').textContent=events.length+' registros';lastEvent=-1;locateEvent();
  }
  function locateEvent(){
    const idx=events.findLastIndex(e=>e.tick<=tick);
    if(lastEvent===idx)return;
    const parent=$('replayEvents');
    const t=events[idx]?.tick;
    [...parent.children].forEach((button,i)=>button.toggleAttribute('aria-current',events[i].tick===t));
    const el=parent.children[idx];
    if(el)parent.scrollTop=Math.max(0,el.offsetTop-parent.firstChild.offsetTop-90);
    else parent.scrollTop=0;
    lastEvent=idx;
  }
  function choose(id){
    selected=selected===id?null:id;
    current=null;
    if(dx)camera();
    draw();
  }
  function init(entry){
    phases=[];finish=null;extended=false;selected=current=null;tick=0;
    $('matchBounds').hidden=true;
    $('teams').replaceChildren();$('bookmarks').replaceChildren();
    $('commonButton')?.remove();
    if(entry.common){
      const button=document.createElement('button');
      button.id='commonButton';button.textContent='Seguir '+title(entry.common);
      button.onclick=()=>{
        if(dx)follow=true;
        if(selected!==entry.common.heroId)choose(entry.common.heroId);
        else if(dx)camera();
      };
      $('heroSelect').after(button);
    }
    $('eventType').replaceChildren(new Option('Todos',''));
    $('replayEvents').replaceChildren();
    dial.max=game.lastTick;
    dial.oninput=()=>jump(Number(dial.value));
    $('runReplay').onclick=play;
    const first=game.events.find(e=>e.kind==='FirstBlood');
    if(first)bookmark('Primeiro abate',first.tick);
    bookmark('Buzina',game.hornTick);
    for(const p of game.pauses){
      bookmark('Pausa',p.startTick);bookmark('Retomada',p.endTick);
    }
    for(const kind of ['RoshanKill','Buyback']){
      const event=game.events.find(e=>e.kind===kind);
      if(event)bookmark(labels[kind],event.tick);
    }
    bookmark('Fim',game.lastTick);
    for(const kind of new Set(game.events.map(e=>e.kind)))$('eventType').add(new Option(labels[kind]||kind,kind));
    $('eventType').onchange=updateEvents;
    updateEvents();
    game.roster.forEach((h,i)=>{
      const b=document.createElement('button');
      b.dataset.team=h.team;
      b.onclick=()=>choose(h.heroId);
      const number=document.createElement('span'),name=document.createElement('span');
      number.textContent=i+1;name.textContent=title(h);
      const track=document.createElement('i');track.append(document.createElement('b'));
      b.append(number,name,document.createElement('span'),track);
      for(let c=0;c<5;c++){
        const metric=document.createElement('span');metric.className='statColumn';metric.textContent='—';b.append(metric);
      }
      $('teams').append(b);
    });
    board.onclick=e=>{
      const bounds=board.getBoundingClientRect();
      const x=(e.clientX-bounds.left)*board.width/bounds.width,y=(e.clientY-bounds.top)*board.height/bounds.height;
      const near=points.map(p=>[Math.hypot(p.x-x,p.y-y),p.id]).sort((a,b)=>a[0]-b[0])[0];
      if(near&&near[0]<35)choose(near[1]);
    };
    const hud=entry.hud?pathFor(entry.id)+'replay-hud.json':null;
    loadedHud=entry.hud;
    $('hudDownload').href=hud||'';
    $('hudDownload').download=entry.id+'-hud.json';
    initializing=window.replayHud.load(game,{choose,jump,clock,title,setPhases,limit,end,hud,common:!!entry.common,link:address(entry.id),suffix,redraw:()=>{if(current!==null)draw()}});
    $('matchNote').textContent='Demo '+game.matchId+' · Build '+game.gameBuild+' · '+game.snapshots.length.toLocaleString('pt-BR')+
      ' estados. Mapa 2D por amostra. Helengine 3D interpola deslocamentos curtos e usa câmera de acompanhamento. O placar vem dos contadores dos times.'+
      (entry.reference?' Demo de referência.':' Gravação local.')+(entry.hud?'':' Atributos individuais indisponíveis.');
  }
  function xy(v){
    const m=game.map;
    return [24+772*(v[1]-m.minX)/(m.maxX-m.minX),796-772*(v[2]-m.minY)/(m.maxY-m.minY)];
  }
  const position=v=>v&&v[1]!=null&&v[2]!=null;
  function drawMap(index,picked){
    const s=game.snapshots[index];
    $('mapTime').textContent='Tick '+s.tick;
    pen.fillStyle='#11171b';pen.fillRect(0,0,820,820);
    pen.lineWidth=1.5;
    for(let i=0;i<=8;i++){
      const k=24+772*i/8;
      pen.strokeStyle=i===4?'#56616b':'#30383e';
      pen.beginPath();pen.moveTo(24,k);pen.lineTo(796,k);pen.moveTo(k,24);pen.lineTo(k,796);pen.stroke();
    }
    pen.font='22px Segoe UI';pen.textAlign='center';pen.textBaseline='middle';
    pen.fillStyle=color(2);pen.fillText('RADIANT',100,768);
    pen.fillStyle=color(3);pen.fillText('DIRE',743,53);
    if(picked){
      let connected=false;
      pen.beginPath();pen.lineWidth=5;pen.strokeStyle=color(picked.team);
      for(let n=index;n>=0&&s.tick-game.snapshots[n].tick<=15*game.ticksPerSecond;n--){
        const v=game.snapshots[n].heroes.find(h=>h[0]===selected);
        if(!position(v)||v[5]!==true)break;
        const [x,y]=xy(v);
        if(connected)pen.lineTo(x,y);else pen.moveTo(x,y);
        connected=true;
      }
      pen.stroke();
    }
  }
  function paint(index){
    const s=game.snapshots[index];
    $('radiantScore').textContent=s.radiant??'—';$('direScore').textContent=s.dire??'—';
    const picked=game.roster.find(h=>h.heroId===selected);
    const detail=$('selectedPosition');
    detail.textContent=picked?title(picked)+' · Sem posição neste tick':dx?'Selecione um herói para segui-lo com a câmera.':'Selecione um herói para ver sua trajetória de até 15 s.';
    if(!dx)drawMap(index,picked);
    points=[];
    game.roster.forEach((h,i)=>{
      const v=s.heroes.find(v=>v[0]===h.heroId),b=$('teams').children[i];
      b.setAttribute('aria-pressed',selected===h.heroId);
      const dead=v?.[5]===false;
      b.children[1].textContent=title(h)+(v?.[6]!=null?' · '+v[6]:'');
      b.children[2].textContent=dead?'Morto':v?.[3]!=null&&v[4]!=null?v[3]+' / '+v[4]:'—';
      b.children[3].firstChild.style.width=(dead||!v?.[4]?0:Math.max(0,Math.min(100,v[3]*100/v[4])))+'%';
      if(!position(v))return;
      const [x,y]=xy(v);
      if(selected===h.heroId)detail.textContent=title(h)+' · X '+Math.round(v[1])+' · Y '+Math.round(v[2])+' · '+(dead?'Morto':'Vida '+(v[3]??'—')+' / '+(v[4]??'—'));
      points.push({x,y,id:h.heroId,index:i,team:h.team,dead});
    });
    $('aliveCount').textContent=s.heroes.filter(v=>v[5]===true).length+' vivos · '+points.length+' posições';
    if(dx)return;
    for(const p of points.slice().sort((a,b)=>Number(a.id===selected)-Number(b.id===selected))){
      const focus=p.id===selected;
      pen.globalAlpha=selected!=null&&!focus?.54:1;
      pen.fillStyle=p.dead?'#17191e':color(p.team);pen.strokeStyle=focus?'#ffda67':p.dead?color(p.team):'#101419';
      pen.lineWidth=focus?6:3;pen.beginPath();pen.arc(p.x,p.y,focus?25:21,0,2*Math.PI);pen.fill();pen.stroke();
      pen.fillStyle=p.dead?color(p.team):'#12161b';pen.font='bold 23px Segoe UI';pen.fillText(String(p.index+1),p.x,p.y-1);
    }
    pen.globalAlpha=1;
  }
  function draw(){
    let l=0,r=game.snapshots.length-1;
    while(l<r){const m=(l+r+1)>>1;if(game.snapshots[m].tick<=tick)l=m;else r=m-1}
    if(current!==l){current=l;paint(l)}
    const stopped=game.pauses.some(p=>tick>=p.startTick&&tick<p.endTick);
    const state=phases.findLast(r=>r.tick<=tick);
    const label=state?.state===5&&state.winner?team(state.winner)+' venceu':
      state?.state===5&&state.ggTeam?'GG · '+team(state.ggTeam):phaseLabels[state?.state];
    $('gameTime').textContent=clock(finish&&tick>=end()?finish.seconds:game.snapshots[l].seconds);
    if(dx)$('dxClock').textContent=$('gameTime').textContent;
    $('phase').textContent=stopped?'Pausa':finish&&tick===end()?'Fim · '+team(finish.winner):label||(tick<game.hornTick?'Pré-jogo':tick>=limit()?'Fim da demo':'Em jogo');
    $('tick').textContent='Tick '+Math.floor(tick)+' / '+limit();
    dial.value=Math.floor(tick);
    window.replayHud.draw(selected,game.snapshots[l],Math.floor(tick));
    renderFrame();
    locateEvent();
  }
  function advance(now){
    if(!running)return;
    tick=Math.min(limit(),tick+(now-lastTime)*game.ticksPerSecond*Number($('pace').value)/1000);
    lastTime=now;draw();
    if(tick>=limit())pause();else frameHandle=requestAnimationFrame(advance);
  }
  function play(){
    if(running){pause();return}
    if(tick>=limit())jump(game.hornTick);
    $('dxRun').textContent='Pausar';
    $('runReplay').textContent='Ⅱ';$('runReplay').ariaLabel='Pausar replay';
    running=true;lastTime=performance.now();frameHandle=requestAnimationFrame(advance);
  }
  function populate(entries){
    catalog=entries;
    const menu=$('matchSelect');menu.replaceChildren();
    for(const entry of entries){
      const score=entry.radiant!=null&&entry.dire!=null?entry.radiant+' × '+entry.dire:'—';
      menu.add(new Option((entry.reference?'Referência · ':entry.common?title(entry.common)+' · ':'')+entry.id+' · '+score+
        (entry.seconds!=null?' · '+clock(entry.seconds):'')+(entry.winner?' · '+team(entry.winner):''),entry.id));
    }
    $('libraryCount').textContent=entries.filter(e=>!e.reference).length+' pessoais · '+entries.filter(e=>e.reference).length+' de referência';
    const personal=entries.filter(r=>r.common);
    $('personalGames').hidden=!personal.length;
    const wins=personal.filter(r=>r.common.team===r.winner).length;
    $('personalRecord').textContent=personal.length+' partidas · '+wins+' vitórias · '+(personal.length-wins)+' derrotas';
    $('gameRows').replaceChildren();
    for(const row of personal){
      const line=$('gameRows').insertRow(),link=document.createElement('a');
      line.dataset.id=row.id;link.href=address(row.id);link.textContent=row.id;
      line.insertCell().append(link);
      const won=row.winner===row.common.team;
      for(const value of [title(row.common),team(row.common.team),row.common.kda.join(' / '),won?'Vitória':'Derrota',clock(row.seconds)])
        line.insertCell().textContent=value;
      line.cells[4].dataset.won=won;
    }
  }
  $('matchSelect').onchange=()=>{location.hash='#replay/'+$('matchSelect').value+suffix()};
  $('refreshMatches').onclick=()=>open(game?.matchId,tick,selected??0,true);
  async function open(id,target,hero,refresh=false){
    const key=++generation;
    pause(true);
    $('matchContent').hidden=true;
    $('problem').textContent='';
    try{
      if(!id||!catalog.some(e=>e.id===id)||refresh){
        const entries=await (await fetch('/api/matches')).json();
        if(key!==generation)return;
        populate(entries);
      }
      // Preserve the old #replay@tick links to the reference recording.
      id??=target==null?catalog[0]?.id:reference;
      const entry=catalog.find(item=>item.id===id);
      if(!entry)throw Error('Partida ausente');
      $('matchSelect').value=id;
      $('personalHero').textContent=entry.common?'Participante em comum · '+title(entry.common)+' · '+entry.common.kda.join(' / '):'Histórico pessoal';
      for(const r of $('gameRows').rows)r.toggleAttribute('aria-current',r.dataset.id===id);
      $('download').href=pathFor(id)+'replay.json';
      $('matchLink').href='#replay/'+id;
      $('part').textContent=entry.reference?'Replay · BetBoom Team × Team Spirit':'Replay · '+id;
      if(game?.matchId!==id||entry.hud!==loadedHud||refresh){
        const v=await (await fetch(pathFor(id)+'replay.json')).json();
        if(key!==generation)return;
        if(v.schema!=='dota2-harness.replay.v1'||v.matchId!==id||v.roster.length!==10||v.snapshots.at(-1).tick!==v.lastTick)throw Error('Dados inválidos');
        game=v;init(entry);
      }
      await initializing;
      if(key===generation&&!$('replayArea').hidden){
        $('matchContent').hidden=false;
        setRange(Number(target)>end());
        selected=game.roster.find(h=>h.heroId===Number(hero??entry.common?.heroId))?.heroId??null;
        current=null;
        follow=true;
        $('dxZoom').value='1';
        view(location.hash.endsWith('!3d'));
        jump(target==null?game.hornTick:Number(target));
      }
    }catch(e){
      if(key!==generation)return;
      game=null;$('matchContent').hidden=true;
      $('problem').textContent='Não foi possível abrir esta demo local. Selecione outra partida ou atualize a lista.';
      console.warn(e);
    }
  }
  function key(e){
    if(!game||$('matchContent').hidden)return;
    if(e.key===' ')play();
    else if(e.key==='ArrowLeft'||e.key==='ArrowRight')jump(game.snapshots[Math.max(0,Math.min(game.snapshots.length-1,current+(e.key==='ArrowLeft'?-1:1)))].tick);
    else return;
    e.preventDefault();
  }
  return {open,pause,key};
})();
