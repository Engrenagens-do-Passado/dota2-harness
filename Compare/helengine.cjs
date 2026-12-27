'use strict';
const {spawn}=require('node:child_process');
const path=require('node:path');
const executable=path.resolve(__dirname,'../artifacts/player3d/Heldota.Replay3D.exe');
const maxJpeg=16*1024*1024, maxWaiting=8;
const queue=[];
let worker=null, current=null;

function local(headers){
  const host=headers.host;
  if(host!=='127.0.0.1:8797'&&host!=='localhost:8797')return false;
  const expected='http://'+host;
  if(headers.origin!==undefined&&headers.origin!==expected)return false;
  const site=headers['sec-fetch-site'];
  if(site!==undefined&&site!=='same-origin'&&site!=='none')return false;
  if(headers.referer!==undefined){
    try{if(new URL(headers.referer).origin!==expected)return false}
    catch{return false}
  }
  return true;
}

function send(res,status,jpeg){
  if(res.destroyed||res.writableEnded)return;
  res.statusCode=status;
  res.setHeader('Content-Length',jpeg?.length??0);
  if(jpeg)res.setHeader('Content-Type','image/jpeg');
  res.end(jpeg);
}

function finish(status,jpeg){
  const job=current;
  current=null;
  clearTimeout(job.timer);
  send(job.res,status,jpeg);
}

// A broken or timed-out stdout stream must never satisfy a later request.
// Wait for close before starting another renderer, including during idle shutdown.
function stop(w,status){
  if(w!==worker||w.closing)return;
  w.closing=true;
  clearTimeout(w.idle);
  if(current)finish(status);
  if(status)w.child.kill();
  else{
    w.child.stdin.end();
    w.grace=setTimeout(()=>w.child.kill(),5000).unref();
  }
}

function receive(w,chunk){
  if(w!==worker||w.closing)return;
  if(!current)return stop(w,502);
  let offset=0;
  if(w.used<4){
    offset=chunk.copy(w.header,w.used,0,4-w.used);
    w.used+=offset;
    if(w.used<4)return;
    const length=w.header.readUInt32LE();
    if(length>maxJpeg)return stop(w,502);
    w.body=Buffer.allocUnsafe(length);
  }
  const bytes=chunk.length-offset;
  if(w.used-4+bytes>w.body.length)return stop(w,502);
  chunk.copy(w.body,w.used-4,offset);
  w.used+=bytes;
  if(w.used<4+w.body.length)return;
  const image=w.body;
  w.body=null;
  w.used=0;
  if(image.length===0)finish(404);
  else if(image.length>=4&&image.readUInt16BE(0)===0xffd8&&image.readUInt16BE(image.length-2)===0xffd9)
    finish(200,image);
  else return stop(w,502);
  dispatch();
}

function start(){
  const child=spawn(executable,[],{
    cwd:path.dirname(executable),windowsHide:true,stdio:['pipe','pipe','inherit'],
    env:{...process.env,DOTNET_DISABLE_GUI_ERRORS:'1'}
  });
  const w={child,header:Buffer.alloc(4),used:0,closing:false};
  child.on('error',error=>{
    console.error('Helengine renderer:',error.message);
    stop(w,503);
  });
  child.stdin.on('error',()=>stop(w,502));
  child.stdout.on('error',()=>stop(w,502));
  child.stdout.on('data',chunk=>receive(w,chunk));
  child.once('close',()=>{
    if(worker!==w)return;
    clearTimeout(w.idle);
    clearTimeout(w.grace);
    worker=null;
    if(current)finish(502);
    dispatch();
  });
  return w;
}

function dispatch(){
  if(current||worker?.closing)return;
  if(!queue.length){
    const w=worker;
    if(w&&!w.idle)w.idle=setTimeout(()=>stop(w,0),120000).unref();
    return;
  }
  current=queue.shift();
  if(!worker){
    try{worker=start()}
    catch(error){
      console.error('Helengine renderer:',error.message);
      finish(503);
      return dispatch();
    }
  }
  clearTimeout(worker.idle);
  worker.idle=null;
  worker.child.stdin.write(current.line,'ascii');
}

module.exports=function handle(req,res,url,listMatches){
  if(url!=='/api/helengine'&&!url.startsWith('/api/helengine/'))return false;
  res.setHeader('Cache-Control','no-store');
  res.setHeader('Cross-Origin-Resource-Policy','same-origin');
  res.setHeader('X-Content-Type-Options','nosniff');
  if(!local(req.headers)){send(res,403);return true}
  if(req.method!=='GET'){res.setHeader('Allow','GET');send(res,405);return true}
  const match=/^\/api\/helengine\/(\d{6,20})\/(\d{1,7})\/(\d{1,3})\/([1-3])\.jpg$/.exec(url);
  if(!match){send(res,404);return true}
  if(queue.length>=maxWaiting){res.setHeader('Retry-After','1');send(res,429);return true}
  try{
    if(!listMatches().some(row=>row.id===match[1])){send(res,404);return true}
  }catch{send(res,503);return true}
  const job={res,line:match.slice(1).join(' ')+'\n'};
  function remove(){
    const i=queue.indexOf(job);
    if(i!==-1){queue.splice(i,1);clearTimeout(job.timer)}
  }
  // The deadline includes queue time. If an active client leaves, drain its
  // packet normally. Cancelling the deadline there could block the whole queue.
  job.timer=setTimeout(()=>{
    if(current===job)return stop(worker,504);
    remove();
    send(res,504);
  },45000);
  res.once('close',remove);
  queue.push(job);
  dispatch();
  return true;
};
