'use strict';
// Virtual clock and local stub packets only. No server, game or Direct3D device.
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const test=require('node:test');
const source=fs.readFileSync(path.join(__dirname,'replay.js'),'utf8');
const turn=()=>new Promise(resolve=>setImmediate(resolve));
function setup(){
  const nodes=new Map(),calls=[],timers=new Map();
  const $=id=>{
    if(!nodes.has(id))nodes.set(id,{dataset:{},getContext:()=>({clearRect(){},drawImage(){}})});
    return nodes.get(id);
  };
  let time=0,serial=0;
  const env=vm.createContext({$,AbortController,document:{hidden:false},performance:{now:()=>time},
    setTimeout(fn,ms){timers.set(++serial,{fn,at:time+ms});return serial},
    clearTimeout(id){timers.delete(id)},
    fetch(url,{signal}){
      return new Promise((resolve,reject)=>{
        signal.addEventListener('abort',()=>reject(new Error('Cancelled')),{once:true});
        calls.push({time,url,signal,done:()=>resolve({ok:true,blob:()=>null})});
      });
    },
    createImageBitmap:async()=>({close(){}})
  });
  vm.runInContext(source.slice(0,source.indexOf('window.matchViewer=')),env);
  const queue=env.createReplayFrames();
  return {queue,calls,$,hide(){env.document.hidden=true},
    seek(q,running=true){queue.request('12345678',q,9,1,running)},
    advance(ms){
      time+=ms;
      for(const [id,t] of [...timers])if(t.at<=time){timers.delete(id);t.fn()}
    }};
}
test('5 Hz coalesces ticks while preserving the newest visible one',async()=>{
  const p=setup();
  p.queue.setRate(5);
  p.seek(101);p.calls[0].done();await turn();
  p.seek(102);p.seek(103);p.advance(199);
  assert.equal(p.calls.length,1);
  p.advance(1);assert.equal(p.calls.length,2);
  assert.match(p.calls[1].url,/\/103\//);
  assert.equal(p.calls[1].time,200);
});
test('pause-only mode cancels an in-flight frame and requests the exact paused tick',async()=>{
  const p=setup();
  p.seek(1);
  p.queue.setRate(0);p.seek(2);p.seek(9);await turn();p.advance(1100);
  assert.equal(p.calls.length,1);
  assert.equal(p.calls[0].signal.aborted,true);
  assert.equal(p.$('dxRetry').hidden,true);
  p.seek(12,false);p.advance(50);
  assert.equal(p.calls.length,2);
  assert.match(p.calls[1].url,/\/12\//);
  p.calls[1].done();await turn();
  assert.equal(p.$('dxFrame').dataset.tick,12);
});
test('default stays at 30 Hz and hidden pages cannot start a queued request',async()=>{
  const p=setup();p.seek(1);p.calls[0].done();await turn();p.seek(2);
  p.advance(33);assert.equal(p.calls.length,1);
  p.advance(1);assert.equal(p.calls.length,2);
  p.calls[1].done();await turn();p.seek(3);
  p.hide();p.advance(100);
  assert.equal(p.calls.length,2);
});
test('lowering the rate reschedules a pending wakeup and clear cancels it',async()=>{
  const p=setup();p.seek(1);p.calls[0].done();await turn();p.seek(2);
  p.queue.setRate(10);p.advance(99);
  assert.equal(p.calls.length,1);
  p.queue.clear();p.advance(101);
  assert.equal(p.calls.length,1);
});
