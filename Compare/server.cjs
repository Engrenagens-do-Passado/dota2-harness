'use strict';
const renderReplay=require('./helengine.cjs');
const http=require('node:http'),fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../artifacts/bench');
const matches=path.resolve(root,'../matches');
const reference='9059855376',catalogue=new Map();
const matchFile=(id,name)=>id===reference?path.resolve(root,'..',name):path.join(matches,id,name);
function listMatches(){
  const file=path.join(matches,'common-heroes.json');
  let common=[];
  try{
    const index=JSON.parse(fs.readFileSync(file,'utf8'));
    if(index.schema===1&&Array.isArray(index.matches))common=index.matches;
  }catch{/* No verified common participant for this set. */}
  const ids=fs.existsSync(matches)?fs.readdirSync(matches,{withFileTypes:true})
    .filter(d=>d.isDirectory()&&/^[1-9][0-9]{5,19}$/.test(d.name)&&d.name!==reference)
    .map(d=>d.name).sort((a,b)=>b.length-a.length||b.localeCompare(a)):[];
  const rows=[];
  for(const id of [...ids,reference]){
    try{
      const demo=matchFile(id,'replay.json'),hud=matchFile(id,'replay-hud.json');
      const choice=common.find(r=>r.id===id);
      const key=[demo,hud].map(f=>fs.statSync(f,{throwIfNoEntry:false})?.mtimeMs).join(':')+JSON.stringify(choice);
      const previous=catalogue.get(id);
      if(previous?.key===key){rows.push(previous.row);continue}
      const game=JSON.parse(fs.readFileSync(demo,'utf8'));
      if(game.matchId!==id||game.schema!=='dota2-harness.replay.v1'||game.roster.length!==10||!game.snapshots.length)continue;
      const data=fs.existsSync(hud)?JSON.parse(fs.readFileSync(hud,'utf8')):null;
      const valid=data?.matchId===id&&data.sha256===game.sha256&&data.schema==='dota2-harness.replay-hud.v1';
      const finish=valid&&data.gameStates?.find(s=>s.state===6);
      const score=game.snapshots.findLast(s=>!finish||s.tick<finish.tick);
      const hero=valid&&choice?.sha256===game.sha256&&game.roster.find(h=>h.heroId===choice.heroId);
      const stats=hero&&finish&&data.heroes.find(h=>h.heroId===hero.heroId)?.stats.findLast(row=>row[0]<finish.tick);
      const row={id,reference:id===reference,hud:valid,frames:game.snapshots.length,markers:game.events.length,
        radiant:score?.radiant,dire:score?.dire,winner:finish?.winner,seconds:finish?.seconds};
      if(stats)row.common={heroId:hero.heroId,name:hero.name,team:hero.team,kda:stats.slice(1,4)};
      catalogue.set(id,{key,row});rows.push(row);
    }catch{/* A subsequent refresh can pick up a file still being exported. */}
  }
  return rows;
}
const files=new Map([['/',path.join(__dirname,'index.html')],['/review.js',path.join(__dirname,'review.js')],
  ['/replay.js',path.join(__dirname,'replay.js')],['/replay.css',path.join(__dirname,'replay.css')],
  ['/replay.json',path.resolve(root,'../replay.json')],
  ['/replay-hud.json',path.resolve(root,'../replay-hud.json')],
  ['/presentation.js',path.resolve(__dirname,'../../doom3/Compare/presentation.js')],
  ['/inventory.js',path.join(__dirname,'inventory.js')],
  ['/inventory.css',path.join(__dirname,'inventory.css')],
  ['/style.css',path.resolve(__dirname,'../../doom3/Compare/style.css')],
  ['/desk.css',path.resolve(__dirname,'../../doom3/Compare/desk.css')],
  ['/evidence.js',path.resolve(__dirname,'../../doom3/Compare/evidence.js')],
  ['/calibration-evidence.js',path.resolve(root,'../calibration-evidence.js')],
  ['/icon.svg',path.resolve(__dirname,'../../engrenagens/comparador/icon.svg')]]);
for(const name of ['player.mp4','spectator.mp4','player.webm','spectator.webm','report.json','sam3.json','clock.json','alignment.json'])
  files.set('/'+name,path.join(root,name));
const types={'.js':'text/javascript','.css':'text/css','.html':'text/html','.svg':'image/svg+xml','.json':'application/json','.mp4':'video/mp4','.webm':'video/webm'};
http.createServer((req,res)=>{
  function fail(status){res.writeHead(status);res.end()}
  if(req.method!=='GET'&&req.method!=='HEAD')return fail(405);
  if(req.headers.host!=='127.0.0.1:8797'&&req.headers.host!=='localhost:8797')return fail(403);
  const url=req.url.split('?')[0];
  if(renderReplay(req,res,url,listMatches))return;
  if(url==='/api/matches'){
    res.setHeader('Cache-Control','no-store');
    res.setHeader('Content-Type','application/json; charset=utf-8');
    return res.end(JSON.stringify(listMatches()));
  }
  const match=url.match(/^\/matches\/([1-9][0-9]{5,19})\/(replay(?:-hud)?\.json)$/);
  const file=match&&listMatches().some(row=>row.id===match[1]&&(match[2]==='replay.json'||row.hud))?
    matchFile(match[1],match[2]):files.get(url);
  if(!file||!fs.existsSync(file))return fail(404);
  let size=fs.statSync(file).size,from=0,to=size-1;
  res.setHeader('Cache-Control','no-store');
  res.setHeader('Cross-Origin-Resource-Policy','same-origin');
  res.setHeader('Content-Type',types[path.extname(file)]);
  res.setHeader('Accept-Ranges','bytes');
  if(req.headers.range){
    const m=/^bytes=(\d*)-(\d*)$/.exec(req.headers.range);
    if(!m||(!m[1]&&!m[2]))return fail(416);
    from=m[1]?Number(m[1]):Math.max(0,size-Number(m[2]));
    if(m[1]&&m[2])to=Math.min(to,Number(m[2]));
    if(from>to){res.setHeader('Content-Range','bytes */'+size);return fail(416)}
    res.statusCode=206;
    res.setHeader('Content-Range','bytes '+from+'-'+to+'/'+size);
  }
  res.setHeader('Content-Length',to-from+1);
  if(req.method==='HEAD')return res.end();
  const stream=fs.createReadStream(file,{start:from,end:to});
  res.on('close',()=>stream.destroy());
  stream.on('error',()=>res.destroy());
  stream.pipe(res);
}).listen(8797,'127.0.0.1',()=>console.log('http://127.0.0.1:8797/'));
