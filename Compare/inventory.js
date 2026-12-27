'use strict';
// The source is the same recorded demo as replay.js. Stats are sparse exact
// samples. Inventory is an independent stream of changes, not a per-second poll.
window.replayHud=(()=>{
  const id=name=>document.getElementById(name),select=id('heroSelect'),changes=id('bagEvents');
  const plot=id('worthPlot'),ctx=plot.getContext('2d');
  const base=document.createElement('canvas');base.width=plot.width;base.height=plot.height;
  const teamColor=t=>t===2?'#76dfcf':'#ff9f99';
  const num=n=>Number.isFinite(n)?n.toLocaleString('pt-BR'):'—';
  const label=s=>s==null?'Sem leitura':s===''?'Vazio':s.replace(/^CDOTA_Item_/,'').replaceAll('_',' ').replace(/([a-z])([A-Z])/g,'$1 $2');
  const slots=[],columns=['tick','kills','deaths','assists','lastHits','denies','gold','netWorth','mana','maxMana'];
  const totals=[2,3].map(team=>{
    const line=document.createElement('div');
    line.className='teamTotal';line.style.color=teamColor(team);
    const title=document.createElement('b');
    title.textContent=team===2?'Radiant':'Dire';line.append(title);
    const cells=Array.from({length:6},()=>line.appendChild(document.createElement('span')));
    id('teamTotals').append(line);
    return {team,cells};
  });
  function teamComparison(snapshot){
    for(const {team,cells} of totals){
      const members=game.roster.filter(h=>h.team===team).map(h=>h.heroId);
      const stats=members.map(hero=>heroes.get(hero).readings.get(snapshot.tick));
      const units=members.map(hero=>snapshot.heroes.find(u=>u[0]===hero));
      const sum=(rows,k)=>rows.length===5&&rows.every(r=>Number.isFinite(r?.[k]))?
        rows.reduce((a,r)=>a+r[k],0):null;
      const row=(...keys)=>keys.map(k=>num(sum(stats,k))).join('/');
      const values=[num(sum(units,3)),row(1,2,3),row(4,5),row(7),row(6),row(8)];
      cells.forEach((cell,i)=>{cell.textContent=values[i]});
    }
  }
  let game,actions,heroes,chosen,series,minTick,limit,previousTick=-1,previousItem=-2,exactChange=false;
  const at=(rows,tick)=>{
    let lo=0,hi=rows.length;
    while(lo<hi){const m=(lo+hi)>>1;if(rows[m][0]<=tick)lo=m+1;else hi=m}
    return lo-1;
  };
  const x=tick=>Math.round((plot.width-1)*(tick-minTick)/(limit-minTick));
  function advantage(snapshot){
    let difference=0;
    for(const h of heroes.values()){
      const value=h.readings.get(snapshot.tick)?.[7];
      if(value==null)return null;
      difference+=h.team===2?value:-value;
    }
    return difference;
  }
  function historyFor(h){
    limit=actions.limit();
    series=game.snapshots.filter(s=>s.tick<=limit).map(s=>[s.tick,h?h.readings.get(s.tick)?.[7]??null:advantage(s),s.seconds]);
    const first=series.find(r=>r[1]!=null);
    minTick=first?.[0]??game.hornTick;
    const max=series.reduce((n,r)=>Math.max(n,Math.abs(r[1]??0)),1);
    const g=base.getContext('2d'),mid=h?base.height-3:base.height/2;
    g.clearRect(0,0,base.width,base.height);
    g.fillStyle='#3a434d';g.fillRect(0,mid,base.width,2);
    for(let i=0;i<series.length;i++){
      const [tick,value]=series[i];
      if(value==null)continue;
      const height=(mid-3)*Math.abs(value)/max;
      g.fillStyle=teamColor(h?.team??(value>=0?2:3));
      const left=x(tick),right=x(series[i+1]?.[0]??limit);
      g.fillRect(left,mid,Math.max(1,right-left),value>=0?-height:height);
    }
    if(h){
      g.fillStyle='#ffda67';
      for(const [tick] of h.inventory.slice(1))g.fillRect(x(tick),0,2,12);
    }
    id('worthStart').textContent=first?actions.clock(first[2]):'—';
    id('worthEnd').textContent=actions.clock(series.at(-1)[2])+(limit>actions.end()?' · demo':'');
    id('worthHint').textContent=h?'Marcas amarelas · inventário':'Radiant acima · Dire abaixo';
  }
  function setup(player){
    chosen=player;previousTick=-1;previousItem=-2;exactChange=false;
    select.value=player??'';
    const h=heroes.get(player);
    id('bag').hidden=id('heroStats').hidden=!h;
    id('metricTitle').textContent=h?'Patrimônio':'Vantagem de patrimônio';
    id('hudInfo').textContent=h?'Slots 1 a 6 ativos e 7 a 9 na mochila. O nome vem da classe registrada na demo. Passe o cursor sobre o item para ver a classe.':'Selecione um herói no mapa ou na lista para inspecionar atributos, trajetória e trocas de itens.';
    historyFor(h);
    if(!h)return;
    changes.replaceChildren(new Option('Sem registro',''));
    h.inventory.forEach(([tick,bag],i)=>{
      const old=h.inventory[i-1]?.[1];
      const changed=bag.flatMap((v,k)=>v!==old?.[k]?[k+1]:[]);
      changes.add(new Option('T '+tick+' · '+(i?'Slot '+changed.join(', '):'Estado inicial'),tick));
    });
  }
  function renderItems(hero,tick){
    const history=hero.inventory,i=at(history,tick),row=history[i];
    const exact=row?.[0]===tick;
    if(i===previousItem&&exact===exactChange)return;
    previousItem=i;exactChange=exact;
    changes.selectedIndex=i+1;
    const prev=history[i-Number(exact)],next=history[i+1];
    id('bagPrev').disabled=!prev;id('bagNext').disabled=!next;
    id('bagPrev').onclick=()=>{if(prev)actions.jump(prev[0])};
    id('bagNext').onclick=()=>{if(next)actions.jump(next[0])};
    id('bagLabel').textContent=!row?'Sem dados neste instante':(i?'Alteração '+num(i)+' de '+num(history.length-1):'Estado inicial')+' · Tick '+row[0];
    slots.forEach((node,k)=>{
      const value=row?.[1][k],before=history[i-1]?.[1][k];
      node.classList.toggle('changed',i>0&&exact&&value!==before);
      node.classList.toggle('empty',!value);
      node.lastChild.textContent=label(value);
      node.title=(k<6?'Ativo':'Mochila')+' '+(k+1)+' · '+(value||label(value));
      if(i>0&&value!==before)node.title+=' · Antes: '+label(before);
    });
  }
  function draw(player,snapshot,tick){
    if(!heroes)return;
    if(player!==chosen||limit!==actions.limit())setup(player);
    const hero=heroes.get(player);
    if(hero)renderItems(hero,tick);
    id('hudLink').href=actions.link+'@'+tick+(hero?'~'+player:actions.common?'~0':'')+(actions.suffix?.()||'');
    if(previousTick===snapshot.tick)return;
    previousTick=snapshot.tick;
    teamComparison(snapshot);
    for(const [i,h] of game.roster.entries()){
      const button=id('teams').children[i],r=heroes.get(h.heroId).readings.get(snapshot.tick);
      const line=(...cols)=>cols.map(c=>num(r?.[c])).join('/');
      const values=[line(1,2,3),line(4,5),line(7),line(6),line(8,9)];
      values.forEach((value,k)=>{const node=button.children[k+4];if(node.textContent!==value)node.textContent=value});
    }
    const stats=hero?.readings.get(snapshot.tick);
    const value=hero?stats?.[7]:advantage(snapshot);
    const metric=id('metricValue');
    metric.style.color=teamColor(hero?.team??(value>=0?2:3));
    metric.textContent=value==null?'—':hero?num(value):value===0?'Empate':(value>0?'Radiant +':'Dire +')+num(Math.abs(value));
    id('statTick').textContent='Atributos · Tick '+snapshot.tick;
    if(hero){
      const line=(...fields)=>fields.map(k=>num(stats?.[k])).join(' / ');
      id('heroKda').textContent=line(1,2,3);
      id('heroFarm').textContent=line(4,5);
      id('heroGold').textContent=line(6);
      id('heroMana').textContent=line(8,9);
    }
    ctx.clearRect(0,0,plot.width,plot.height);
    ctx.drawImage(base,0,0);
    if(snapshot.tick>=minTick){
      ctx.fillStyle='#fff';ctx.fillRect(Math.max(0,x(snapshot.tick)-1),0,3,plot.height);
    }
  }
  async function load(replay,controls){
    game=replay;actions=controls;chosen=undefined;heroes=null;
    id('replayHud').hidden=true;
    id('teamTotals').hidden=true;
    select.replaceChildren(new Option('Equipes',''));
    slots.length=0;id('bagSlots').replaceChildren();
    if(!controls.hud)return;
    try{
      const raw=await (await fetch(controls.hud)).json();
      if(game!==replay)return;
      if(raw.schema!=='dota2-harness.replay-hud.v1'||['matchId','sha256','gameBuild','ticksPerSecond','hornTick','lastTick'].some(k=>raw[k]!==game[k])||
        raw.statColumns.join('|')!==columns.join('|')||raw.heroes.length!==game.roster.length)throw Error('Identity mismatch');
      const indexed=new Map();
      for(const entry of game.roster){
        const h=raw.heroes.find(v=>v.heroId===entry.heroId&&v.team===entry.team);
        const valid=(rows,n)=>rows.every((r,i)=>r.length===n&&Number.isSafeInteger(r[0])&&r[0]>=0&&r[0]<=game.lastTick&&(!i||r[0]>rows[i-1][0]));
        if(!h||!valid(h.stats,columns.length)||!valid(h.inventory,2)||h.inventory.some(r=>r[1].length!==9))throw Error('Bad player data');
        indexed.set(h.heroId,{...h,readings:new Map(h.stats.map(r=>[r[0],r]))});
      }
      for(const h of game.roster)select.add(new Option(actions.title(h),h.heroId));
      select.onchange=()=>actions.choose(select.value?Number(select.value):null);
      changes.onchange=()=>{if(changes.value)actions.jump(Number(changes.value));else changes.selectedIndex=previousItem+1};
      plot.onclick=e=>{
        const fraction=e.offsetX/plot.clientWidth;
        const tick=minTick+fraction*(limit-minTick);
        actions.jump(presentation.nearest(series,tick)[0]);
      };
      for(let i=1;i<=9;i++){
        const node=document.createElement('li'),n=document.createElement('small');
        n.textContent=i<=6?i:'M'+(i-6);node.append(n,document.createElement('span'));
        slots.push(node);id('bagSlots').append(node);
      }
      if(raw.gameStates?.length)controls.setPhases(raw.gameStates);
      heroes=indexed;id('teamTotals').hidden=id('replayHud').hidden=false;controls.redraw();
    }catch(e){
      if(game!==replay)return;
      id('replayHud').hidden=true;
      $('problem').textContent='Atributos individuais indisponíveis para esta demo.';
      console.warn(e);
    }
  }
  return {load,draw};
})();
