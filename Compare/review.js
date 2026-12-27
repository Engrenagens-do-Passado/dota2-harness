'use strict';
const $=id=>document.getElementById(id),source=$('source'),mask=$('mask'),canvas=$('boxes'),ctx=canvas.getContext('2d');
const colors=['#ff8cad','#ffc766','#73c5ff','#bf9fff','#63e4c5','#9dea73','#f3ee76','#fa9764'];
const labels=['Personagem','Vida','Árvore','Edifício','Torre','Água','Rocha','Solo'];
const summary=[['Modo','recognized'],['Relógio','clock'],['Placar','score'],['Herói (ID)','hero'],['Vida','life'],['Mana','mana']];
const names={player:'Jogador',spectator:'Espectador',absent:'Ausente',ambiguous:'Ambíguo',unreadable:'Ilegível'};
const stamp=n=>String(Math.floor(n/60)).padStart(2,'0')+':'+String(n%60).padStart(2,'0');
const nearest=(rows,n)=>rows.reduce((a,b)=>Math.abs(a.frame-n)<=Math.abs(b.frame-n)?a:b);
let data,take,lastRow,lastSample,enabled=true,boxes=false,alpha=false;
let clockData,series,lastDial;
const sourceClock=presentation.observe(source,60),maskClock=presentation.observe(mask,60);
const vector=$('sampleMask'),activeLayers=new Set(labels.keys());
const gallery=window.evidencePanel.connect(source,$('evidenceGallery'));
let captureFrame=-1;
function filterCrops(){
  const query=$('cropQuery').value.toLocaleLowerCase().trim();
  for(const card of $('evidenceGallery').children){
    card.hidden=!!query&&!(card.dataset.field+' '+card.innerText+' '+card.textContent).toLocaleLowerCase().includes(query);
  }
}
async function showCrops(){
  if(!take||!lastRow||!source.paused||source.seeking||source.readyState<2||$('videoArea').hidden)return;
  const frame=displayed(),hit=lastRow,origin=$('cropOrigin').value;
  if(hit.frame!==frame){
    $('cropFrame').textContent=captureFrame<0?'Sem amostra':'Recortes Q '+captureFrame;
    $('evidenceInfo').textContent='O perfil não analisou este quadro. Use Ir ao quadro para ver a amostra mais próxima.';
    return;
  }
  const keys=new Map();
  const entries=Object.entries(hit[origin].fields).filter(([,v])=>v?.status==='observed'&&v.box&&v.value!=null);
  const rows=entries.map(([key,v])=>{
    let id=key.replace(/^player\./,'');
    if(/^roster\.\d+\.hero_id$/.test(key)){
      const k=+key.split('.')[1];id='roster.'+(k<5?'radiant':'dire')+'.'+(k%5)+'.hero_id';
    }
    keys.set(id,key);
    const value=key==='game.clock'?stamp(v.value):key.endsWith('hero_id')?data.heroNames[v.value]||String(v.value):
      String(v.value).replace(/^item_/,'').replaceAll('_',' ');
    return {id,bounds:v.box,value,availability:v.score==null?'lido':(v.score*100).toFixed(1).replace('.',',')+'%',raw:value};
  });
  const view=take.view;
  await gallery.draw(frame,rows,id=>{
    if(view!==take.view)return;
    const key=keys.get(id);
    focusField={key,origin};boxes=true;$('hud').setAttribute('aria-pressed',true);
    panel=key.startsWith('roster.')?'roster':key.startsWith('selected.item.')?'items':'summary';
    for(const b of $('fields').children)b.setAttribute('aria-pressed',b.dataset.panel===panel);
    lastRow=null;jump(hit.frame);
    for(const btn of $('evidenceGallery').querySelectorAll('button'))btn.setAttribute('aria-pressed',btn.dataset.field===id);
  });
  if(view!==take.view||frame!==displayed()||origin!==$('cropOrigin').value)return;
  captureFrame=frame;
  $('cropFrame').textContent='Q '+frame+' · '+rows.length+' campos';
  $('evidenceInfo').textContent='Selecione um recorte para localizar o campo no vídeo. O percentual é a confiança do detector.';
  for(const btn of $('evidenceGallery').querySelectorAll('button'))btn.setAttribute('aria-pressed',keys.get(btn.dataset.field)===focusField?.key&&focusField?.origin===origin);
  filterCrops();
}
$('cropOrigin').onchange=()=>{gallery.clear();captureFrame=-1;jump(lastRow.frame)};
$('cropQuery').oninput=filterCrops;
$('cropJump').onclick=()=>jump(lastRow.frame);
source.addEventListener('seeked',showCrops);
source.addEventListener('loadeddata',showCrops);
source.addEventListener('play',()=>{$('evidenceInfo').textContent='Recortes da última amostra em pausa. Clique em Ir ao quadro para atualizar.'});
const displayed=()=>Math.max(0,Math.min(data.count-1,sourceClock.frame()));
let masks,paintKey='',boxKey='';
let evidence;
function showEvidence(){
  const view=evidence?.videos.find(v=>v.view===take?.view&&v.videoHash===take.videoHash&&v.profileHash===take.candidateHash);
  $('alignment').hidden=!view;
  if(!view)return;
  const total=view.totals;
  $('alignmentTotal').textContent=(total.different||0)+' diferentes · '+(total.same||0)+' iguais';
  $('alignmentHint').textContent='Dos '+view.repeated.length+' heróis reconhecidos em dois ou mais quadros, '+
    view.repeated.filter(v=>v.inRoster).length+' aparecem na escalação da demo. Um placar igual por si só não confirma a partida.';
  $('alignmentRows').replaceChildren();
  const score=r=>r.radiant==null||r.dire==null?'—':r.radiant+' × '+r.dire;
  for(const point of view.rows){
    const tr=$('alignmentRows').insertRow(),button=document.createElement('button');
    button.textContent='Q '+point.frame;button.onclick=()=>jump(point.frame);
    tr.dataset.frame=point.frame;tr.toggleAttribute('aria-current',point.frame===lastRow?.frame);
    tr.insertCell().append(button);
    tr.insertCell().textContent=point.seconds==null?'—':stamp(point.seconds);
    tr.insertCell().textContent=score(point);
    const cell=tr.insertCell(),seen=new Set();
    for(const m of point.matches){
      const key=score(m);if(seen.has(key))continue;seen.add(key);
      const link=document.createElement('a');link.href='#replay/'+evidence.matchId+'@'+m.tick;
      link.title='Tick '+m.tick;link.textContent=key;cell.append(link,document.createElement('br'));
    }
    if(!seen.size)cell.textContent='—';
  }
}
function drawLayerButtons(){
  const all=activeLayers.size===labels.length;
  $('sam').setAttribute('aria-pressed',enabled);
  for(const [k,b] of [...$('legend').children].entries()){
    b.disabled=!masks;b.setAttribute('aria-pressed',enabled&&activeLayers.has(k));
  }
  const code=enabled?[...activeLayers].sort().join(''):'off';
  $('sampleLink').href='#'+take.view+'@'+$('bar').value+(enabled&&all?'':'?layers='+(code||'off'));
}
function setLayers(indices){
  activeLayers.clear();
  for(const index of indices)activeLayers.add(index);
  enabled=activeLayers.size>0;
  if(!enabled)for(const k of labels.keys())activeLayers.add(k);
  paintKey='';drawLayerButtons();sync();
}
function stepSample(forward){
  const n=Number($('bar').value);
  const present=r=>(forward?r.frame>n:r.frame<n)&&r.areas.some((p,k)=>p>0&&activeLayers.has(k));
  const row=forward?take.coverage.find(present):take.coverage.findLast(present);
  if(row){enabled=true;drawLayerButtons();jump(row.frame)}
}
$('restoreLayers').onclick=()=>setLayers(labels.keys());
$('previousSample').onclick=()=>stepSample(false);
$('nextSample').onclick=()=>stepSample(true);
for(const [k,title] of labels.entries()){
  const item=document.createElement('button'),dot=document.createElement('i'),pct=document.createElement('span');
  dot.style.backgroundColor=colors[k];item.append(dot,title,pct);$('legend').append(item);
  item.title='Shift + clique para isolar '+title.toLowerCase();
  item.onclick=e=>{
    const next=new Set(activeLayers);
    if(e.shiftKey)setLayers([k]);
    else{if(next.has(k))next.delete(k);else next.add(k);setLayers(next)}
  };
}
let panel='summary',focusField=null;
const asClock=s=>s==null?'—':(s<0?'−':'')+stamp(Math.abs(s));
const paths={icon_clock:'ícone',text_clock:'texto',glyph_clock:'glifos',dial_clock:'faixa central'};
function showDial(n){
  if(!series)return;
  const hit=series.clip.findLast(x=>x.frame<=n);
  if(!hit||hit===lastDial)return;
  lastDial=hit;
  $('dialTime').textContent=asClock(hit.seconds);
  $('dialFrame').textContent='Q '+hit.frame+' · '+(hit.methods.map(k=>paths[k]).join(' + ')||'sem leitura');
  for(const b of $('dialStrip').children)b.setAttribute('aria-pressed',Number(b.dataset.frame)===hit.frame);
}
function setupDial(){
  if(!take)return;
  lastDial=null;
  series=clockData?.profileHash===take.candidateHash?clockData.videos.find(v=>v.view===take.view&&v.clipHash===take.videoHash):null;
  $('clockReadout').hidden=!series;
  if(!series)return;
  $('dialStrip').replaceChildren();
  for(const hit of series.clip){
    const btn=document.createElement('button');
    btn.dataset.frame=hit.frame;
    btn.title='Q '+hit.frame+' · '+asClock(hit.seconds);
    btn.ariaLabel=btn.title;
    btn.toggleAttribute('data-missing',hit.seconds==null);
    btn.onclick=()=>jump(hit.frame);
    $('dialStrip').append(btn);
  }
  $('dialProof').textContent=series.observed+' de '+series.clip.length+' leituras no corte. Em outros trechos, '+series.agree+' de '+series.tested+' coincidiram com a análise anterior.';
  showDial(Number($('bar').value));
}
function row(parent,...values){
  const r=$(parent).insertRow();
  for(const v of values)r.insertCell().textContent=v;
}
function read(o){
  const val=k=>o.fields[k]?.value??'—';
  const value=val('game.clock'),p=take.view==='player'?'player.':'';
  const pair=(left,right,sep)=>left==='—'&&right==='—'?'—':left+sep+right;
  return [names[o.layout||o.status]||'—',typeof value==='number'?stamp(value):'—',
    pair(val(p+'radiant.score'),val(p+'dire.score'),' × '), val('selected.hero_name'),
    val('selected.level'),...['health','mana'].map(k=>pair(val('selected.'+k+'.current'),val('selected.'+k+'.max'),' / ')),val('selected.gold')];
}
function drawFields(hit){
  $('values').replaceChildren();
  $('boxHint').hidden=panel==='summary';
  if(panel==='summary'){
    const a=read(hit.original),b=read(hit.candidate);
    ['Modo','Relógio','Placar','Herói','Nível','Vida','Mana','Ouro'].forEach((title,i)=>row('values',title,a[i],b[i]));
    return;
  }
  const inventory=panel==='items';
  for(let i=0;i<(inventory?9:10);i++){
    const team=i<5?'radiant':'dire';
    const key=inventory?'selected.item.'+i:'roster.'+(take.view==='player'?i:team+'.'+i%5)+'.hero_id';
    const label=inventory?(i<6?'Item '+(i+1):'Mochila '+(i-5)):(i<5?'Radiant ':'Dire ')+(i%5+1);
    const line=$('values').insertRow();
    line.insertCell().textContent=label;
    for(const origin of ['original','candidate']){
      const v=hit[origin].fields[key],cell=line.insertCell();
      if(v?.value==null){cell.textContent='—';cell.title=v?.status||'—';continue}
      const value=inventory?String(v.value).replace(/^item_/,'').replaceAll('_',' '):data.heroNames?.[v.value]||'#'+v.value;
      const btn=document.createElement('button');
      btn.textContent=value;btn.title=key+' · '+v.value;
      if(v.score!=null){
        const note=document.createElement('small');
        note.textContent=(100*v.score).toFixed(1).replace('.',',')+'%';
        btn.append(note);
      }
      btn.setAttribute('aria-pressed',focusField?.key===key&&focusField.origin===origin);
      btn.disabled=!v.box;
      btn.onclick=()=>{
        focusField=focusField?.key===key&&focusField.origin===origin?null:{key,origin};
        boxes=!!focusField;
        $('hud').setAttribute('aria-pressed',boxes);
        lastRow=null;
        jump(hit.frame);
      };
      cell.append(btn);
    }
  }
}
for(const btn of $('fields').children)btn.onclick=()=>{
  panel=btn.dataset.panel;focusField=null;
  for(const b of $('fields').children)b.setAttribute('aria-pressed',b===btn);
  lastRow=null;if(take)display(+$('bar').value);
};
function display(n){
  showDial(n);
  const hit=nearest(take.rows,n),sample=nearest(take.coverage,n);
  $('bar').value=n;
  $('clock').textContent=stamp(Math.floor(n/60))+' · Q '+n;
  if(hit!==lastRow){
    lastRow=hit;
    for(const r of $('alignmentRows').rows)r.toggleAttribute('aria-current',Number(r.dataset.frame)===hit.frame);
    drawFields(hit);
    $('hudAt').textContent='Amostra Q '+hit.frame;
    [...$('keys').children].forEach(btn=>btn.setAttribute('aria-pressed',+btn.dataset.frame===hit.frame));
  }
  if(sample!==lastSample){
    lastSample=sample;
    $('sample').textContent='SAM 3 · Q '+sample.frame;
    sample.areas.forEach((v,i)=>{
      $('legend').children[i].lastChild.textContent=v?v.toFixed(1).replace('.',',')+'%':'—';
    });
  }
  const code=enabled?[...activeLayers].sort().join(''):'off';
  $('sampleLink').href='#'+take.view+'@'+n+(enabled&&activeLayers.size===labels.length?'':'?layers='+code);
  // The HUD is sparse. Never project a box from one frame over a different frame.
  const key=boxes&&hit.frame===n?[take.view,n,focusField?.origin,focusField?.key].join('/'):'';
  if(boxKey===key)return;
  boxKey=key;
  ctx.clearRect(0,0,canvas.width,canvas.height);
  if(boxes&&hit.frame===n){
    ctx.strokeStyle=focusField?.origin==='original'?'#76dfcf':'#ffda67';ctx.lineWidth=focusField?6:4;
    const fields=focusField?[hit[focusField.origin].fields[focusField.key]]:Object.values(hit.candidate.fields);
    for(const f of fields){
      if(!f)continue;
      const r=f.box;
      if(r&&f.status==='observed')ctx.strokeRect(r.left-3,r.top-3,r.width+6,r.height+6);
    }
  }
}
function sync(){
  if(!take)return;
  const all=activeLayers.size===labels.length;
  const canShow=enabled&&alpha&&all&&!$('videoArea').hidden;
  if(!canShow||source.paused)mask.pause();
  if(canShow){
    presentation.follow(mask,source.currentTime,source.playbackRate,60,source.paused);
    if(!source.paused&&mask.paused&&!mask.ended)mask.play().catch(e=>{if(e.name!=='AbortError')alpha=false});
  }
  const ready=source.readyState>=2&&!source.seeking&&!$('videoArea').hidden;
  canvas.hidden=!ready;
  const frame=displayed(),sample=masks&&presentation.nearest(masks.samples,frame);
  const aligned=!sample||presentation.nearest(masks.samples,maskClock.frame())[0]===sample[0];
  mask.hidden=!ready||!canShow||mask.seeking||mask.readyState<2||!aligned;
  vector.hidden=!ready||!enabled||!sample||!mask.hidden;
  if(!vector.hidden){
    const key=take.view+'/'+sample[0];
    if(paintKey!==key){
      presentation.paint(vector,sample[take.view==='player'?1:2],masks.size,colors,activeLayers);
      vector.dataset.sample=sample[0];paintKey=key;
    }
  }
  const mode=!enabled?'Sem máscara':!mask.hidden?'Vídeo α':!vector.hidden?all?'Polígonos':'Filtro':'Sincronizando…';
  if($('mode').textContent!==mode)$('mode').textContent=mode;
}
function jump(n){
  if(!take||!source.readyState)return;
  source.pause();
  sourceClock.reset();maskClock.reset();
  n=Math.max(0,Math.min(data.count-1,n));
  source.currentTime=(n+.1)/60;
  display(n);sync();
}
function openTake(){
  gallery.clear();captureFrame=-1;$('cropFrame').textContent='';$('cropQuery').value='';
  source.pause();mask.pause();alpha=false;mask.hidden=vector.hidden=true;
  sourceClock.reset();maskClock.reset();paintKey='';
  const match=location.hash.match(/^#replay(?:\/([1-9][0-9]{5,19}))?(?:@(\d+)(?:~(\d+))?)?(?:!3d)?$/);
  $('problem').textContent='';
  $('replayArea').hidden=!match;$('videoArea').hidden=!!match;
  $('replayTab').toggleAttribute('aria-current',!!match);
  $('part').textContent=match?'Replays locais':'Validação do perfil';
  $('download').href=match?'/replay.json':'/report.json';
  $('download').textContent=match?'Dados do replay ↓':'Dados do HUD ↓';
  if(match){
    for(const v of data.videos)$(v.view+'Tab').removeAttribute('aria-current');
    window.matchViewer.open(match[1],match[2],match[3]);return;
  }
  window.matchViewer?.pause();
  lastSample=lastRow=focusField=null;
  const locationInfo=location.hash.match(/^#(player|spectator)(?:@(\d+)(?:\?layers=(off|[0-7]+))?)?$/);
  take=data.videos.find(v=>v.view===locationInfo?.[1])||data.videos[0];
  const layers=locationInfo?.[3];
  enabled=layers!=='off';
  activeLayers.clear();
  for(const k of layers&&enabled?[...layers].map(Number):labels.keys())activeLayers.add(k);
  const frame=Math.min(data.count-1,Number(locationInfo?.[2]||0));
  source.onloadedmetadata=()=>{if(frame)jump(frame)};
  for(const v of data.videos)$(v.view+'Tab').toggleAttribute('aria-current',v===take);
  $('webm').href=mask.src='/'+take.view+'.webm';
  source.src='/'+take.view+'.mp4';
  $('scores').replaceChildren();
  const total=take.rows.length;
  $('count').textContent=total+' amostras';
  for(const [name,id] of summary)row('scores',name,take.original[id]+' / '+total,take.candidate[id]+' / '+total);
  $('keys').replaceChildren('Amostras do HUD');
  for(const hit of take.rows){
    const btn=document.createElement('button');
    btn.dataset.frame=hit.frame;
    btn.textContent=hit.frame===data.count-1?'Fim':(hit.frame/60)+' s';
    btn.onclick=()=>jump(hit.frame);$('keys').append(btn);
  }
  const start=new Date(take.meta.start*1000).toISOString().slice(11,19);
  $('detail').textContent='Gravação a partir de '+start+' · Sem áudio · SAM 3 a 3 Hz. As caixas amarelas aparecem apenas nos quadros analisados pelo perfil ajustado. Use as setas para avançar ou voltar um quadro.';
  setupDial();display(frame);drawLayerButtons();sync();showEvidence();
}
function toggle(){
  if(!source.paused){jump(displayed());return}
  if(source.ended)jump(0);
  source.play().catch(()=>{$('problem').textContent='Não foi possível reproduzir a gravação.'});
}
mask.onloadeddata=()=>{
  const probe=document.createElement('canvas');probe.width=36;probe.height=20;
  const c=probe.getContext('2d');c.drawImage(mask,0,0,36,20);
  alpha=c.getImageData(0,0,36,20).data.some((v,i)=>i%4===3&&v<200)&&Math.abs(mask.duration*60-data.count)<.5;
  if(!alpha&&!masks)$('problem').textContent='O navegador não decodificou a transparência VP9.';
  sync();
};
source.onerror=mask.onerror=()=>{$('problem').textContent='Falha ao carregar a mídia da análise.'};
mask.onseeked=mask.oncanplay=sync;
source.onseeking=source.onseeked=source.onloadeddata=sync;
source.onplay=()=>{$('go').textContent='Ⅱ';$('go').ariaLabel='Pausar';sync()};
source.onpause=()=>{$('go').textContent='▶';$('go').ariaLabel='Reproduzir';display(Math.min(1799,Math.floor(source.currentTime*60)));sync()};
$('go').onclick=$('screen').onclick=toggle;
$('bar').oninput=e=>jump(+e.target.value);
$('opacity').oninput=()=>{vector.style.opacity=mask.style.opacity=Number($('opacity').value)/100};
$('opacity').oninput();
$('sam').onclick=()=>{enabled=!enabled;drawLayerButtons();sync()};
$('hud').onclick=()=>{
  focusField=null;
  if(lastRow)drawFields(lastRow);
  $('hud').setAttribute('aria-pressed',boxes=!boxes);
  if(boxes)jump(lastRow.frame);else display(+$('bar').value);
};
document.onkeydown=e=>{
  if(e.target.matches('input,select,button')||e.ctrlKey||e.altKey||e.metaKey)return;
  if(!$('replayArea').hidden){window.matchViewer.key(e);return}
  if(e.key===' ')toggle();
  else if(e.key.toLowerCase()==='m')$('sam').click();
  else if(['ArrowLeft','ArrowRight'].includes(e.key))jump(+$('bar').value+(e.key==='ArrowRight'?1:-1));
  else return;
  e.preventDefault();
};
document.onvisibilitychange=()=>{if(document.hidden){source.pause();window.matchViewer.pause()}};
function loop(){
  if(!source.paused&&!source.seeking){display(displayed());sync()}
  requestAnimationFrame(loop);
}
fetch('/report.json').then(r=>r.json()).then(d=>{
  data=d;
  for(const v of d.videos)$(v.view+'Tab').onclick=()=>{location.hash=v.view};
  $('replayTab').onclick=()=>{location.hash='replay'};
  window.onhashchange=openTake;openTake();loop();
  fetch('/alignment.json').then(r=>r.ok?r.json():null).then(a=>{
    if(a?.schema===1&&a.matchId==='9059855376'){evidence=a;showEvidence()}
  }).catch(()=>{});
  fetch('/sam3.json').then(r=>r.json()).then(v=>{
    if(!v.independent||v.frames!==d.count||v.fps!==60||v.classes.length!==labels.length||
      !d.videos.every((clip,k)=>clip.videoHash===v.sha256[k]&&clip.coverage.length===v.samples.length&&
        clip.coverage.every((row,i)=>row.frame===v.samples[i][0])))throw Error('Máscaras de outra gravação');
    masks=v;
    if(take){drawLayerButtons();sync()}
  }).catch(()=>{$('layerTip').textContent='Filtros indisponíveis para estes vídeos.'});
  fetch('/clock.json').then(r=>r.ok?r.json():null).then(v=>{if(v?.schema===1){clockData=v;setupDial()}}).catch(()=>{});
}).catch(()=>{$('problem').textContent='Análise local indisponível.'});
