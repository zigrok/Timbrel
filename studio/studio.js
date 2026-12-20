'use strict';
const $ = id => document.getElementById(id);
let bank, ctx, master, meter, buffers, data, scene, previous=-1, choice=-1, style=2;
const tracks = new Map(), active = new Set(), hits=[], muted=new Set();
const state = {}, controls={};
let pending=0;
let piece='prelude';
const bach=$('credit').textContent;
function setPiece(i) {
  const playing=$('music').matches('[aria-pressed=true]');
  if(playing)toggle('music',false);
  piece=i?'gymnopedie':'prelude';
  $('credit').textContent=i?'Erik Satie · Gymnopédie No. 1. Adapted from the 1888 opening. Loop · 72 BPM.':bach;
  $('tones').firstElementChild.textContent=i?'Haze':'Glass';
  $('tones').lastElementChild.textContent=i?'Prism':'Pulse';
  if(playing)toggle('music',true);
}
tabs('pieces',setPiece);
function select(id, index) {
  [...$(id).children].forEach((b,i)=>b.setAttribute('aria-pressed',i===index));
}
function tabs(id, callback) {
  [...$(id).children].forEach((b,i)=>b.onclick=()=>{select(id,i); callback(i); update()});
}
function value(key,x) {
  state[key]=x;
  controls[key].value=Math.round(x*100);
  $(key+'Val').value=Math.round(x*100)+'%';
}
function slider(container,key,title,x) {
  $(container).insertAdjacentHTML('beforeend','<label for="'+key+'">'+title+'<output id="'+key+'Val"></output></label><input type="range" min="0" max="100" id="'+key+'">');
  controls[key]=$(key);
  controls[key].oninput=e=>{
    value(key,+e.target.value/100);
    if(key==='energy')select('tones',state.energy===0?0:state.energy===1?2:1);
    update();
  };
  value(key,x);
}
slider('contact','pressure','Contact pressure',.67);
slider('contact','speed','Speed',.48);
slider('impact','force','Impact force',.85);
slider('prelude','energy','Energy',.5);
slider('output','volume','Master volume',.52);
tabs('types',i=>style=i);
tabs('hits',i=>choice=i-1);
tabs('tones',i=>value('energy',i/2));
function curve(a,x) {
  let i=2;
  while(x>a[i])i+=2;
  return a[i-1]+(x-a[i-2])/(a[i]-a[i-2])*(a[i+1]-a[i-1]);
}
function level(l) {
  const off=muted.has(l.clip)||(style===0&&l.clip==='arc')||(style===1&&l.clip==='rail');
  return off?0:curve(l.gain,state[l.gainFrom]);
}
function update() {
  if(!ctx)return;
  master.gain.setTargetAtTime(state.volume,ctx.currentTime,.02);
  for(const [l,v] of tracks){
    v.g.gain.setTargetAtTime(level(l)*v.trim,ctx.currentTime,.04);
    v.s.playbackRate.setTargetAtTime(2**curve(l.pitch,state[l.pitchFrom]),ctx.currentTime,.03);
  }
}
function voice(l,loop,trim,when) {
  const s=ctx.createBufferSource(),g=ctx.createGain();
  s.buffer=buffers[l.clip]; s.loop=loop;
  s.playbackRate.value=2**curve(l.pitch,state[l.pitchFrom]);
  g.gain.value=loop?0:trim*level(l);
  s.connect(g).connect(master); s.start(when);
  const v={s,g,trim};
  active.add(v);
  s.onended=()=>{active.delete(v);s.disconnect();g.disconnect()};
  if(loop)tracks.set(l,v);
  return v;
}
function retire(v){
  if(!active.has(v))return;
  v.g.gain.cancelScheduledValues(ctx.currentTime);
  v.g.gain.setTargetAtTime(0,ctx.currentTime,.012);
  v.s.stop(ctx.currentTime+.08);
}
function toggle(key,on){
  const name=key==='music'?piece:'contact', b=$(key);
  if(on===b.matches('[aria-pressed=true]'))return;
  const when=ctx.currentTime+.02;
  for(const l of bank[name]){
    if(on)voice(l,true,key==='music'?.48:.68,when);
    else if(tracks.has(l)){retire(tracks.get(l));tracks.delete(l)}
  }
  b.setAttribute('aria-pressed',on);b.textContent=on?'■ Stop':'▶ Listen';
  update();statusText();
}
function strike(){
  let i=choice;
  if(i<0){do i=Math.floor(Math.random()*4);while(i===previous)}
  previous=i;
  if(hits.length===3)retire(hits.shift());
  hits.push(voice(bank.impact[i],false,1,ctx.currentTime));
  $('last').textContent='Playing take 0'+(i+1)+' · '+Math.round(state.force*100)+'% force';
}
function statusText(){
  if(pending){$('status').textContent='LOADING · '+pending+' LEFT';return}
  $('status').textContent=scene?'SCENE  /  LIVE':tracks.size?'MIX  /  LIVE':'READY  /  44.1 kHz';
}
function stop(){
  clearInterval(scene); scene=null;
  if(ctx){toggle('grind',false);toggle('music',false);active.forEach(retire)}
  hits.length=0;
  if(buffers)statusText();
}
function demo(){
  stop();
  let start=ctx.currentTime, hit=false;
  toggle('music',true);
  scene=setInterval(()=>{
    const t=ctx.currentTime-start;
    if(t>=10){stop();return}
    value('speed',Math.min(1,t/6));
    value('pressure',Math.max(0,Math.min(1,(t-1.7)/5+.105*Math.sin(t*5))));
    value('energy',Math.max(0,Math.min(1,t/6,(10-t)/3)));
    select('tones',1);
    if(t>1.7&&!hit)toggle('grind',true);
    if(t>7&&!hit){hit=true;toggle('grind',false);strike()}
    update();
  },40);
  statusText();
}
const canvas=document.querySelector('canvas'),pen=canvas.getContext('2d');
function draw(){
  if(!document.hidden){
    const w=canvas.width=canvas.clientWidth*2,h=canvas.height=canvas.clientHeight*2;
    if(meter){
      meter.getByteTimeDomainData(data);
      let peak=0;
      for(const sample of data)peak=Math.max(peak,Math.abs(sample-128)/128);
      const label=active.size+' voices · '+(peak? (20*Math.log10(peak)).toFixed(1):'−∞')+' dBFS';
      if($('levels').textContent!==label)$('levels').textContent=label;
    }
    for(let i=0;i<120;i++){
      const v=active.size?Math.abs(data[i*4]-128)/90:.055+Math.abs(Math.sin(i*.16)*Math.cos(i*.045))*.36;
      const height=Math.max(4,Math.min(.96,v)*h);
      pen.fillStyle=i%12===0?'#ffe3c8':active.size?'#ffb071':'#576375';
      pen.fillRect(i*w/120,(h-height)/2,w/196,height);
    }
  }
  requestAnimationFrame(draw);
}
draw();
$('stop').onclick=stop;
$('reset').onclick=()=>{
  stop();select('pieces',0);setPiece(0);style=2;choice=-1;muted.clear();
  for(const b of $('layers').children)b.setAttribute('aria-pressed',true);
  select('types',2);select('hits',0);select('tones',1);
  for(const [key,x] of Object.entries({pressure:.67,speed:.48,force:.85,energy:.5,volume:.52}))value(key,x);
  update();
};
document.addEventListener('visibilitychange',()=>{if(document.hidden)stop()});
async function get(path){
  const r=await fetch(path);
  if(!r.ok)throw Error(path);
  return r;
}
function editCurves(layers){
  const original=layers.map(l=>l.gain.slice());
  const key='timbrel.contact.v1.'+JSON.stringify(layers.map(l=>l.clip));
  function show(){
    $('points').replaceChildren();
    for(const layer of layers){
      const group=document.createElement('details'), title=document.createElement('summary');
      title.textContent=layer.clip.toUpperCase();
      group.append(title);
      for(let i=1;i<layer.gain.length;i+=2){
        const label=document.createElement('label'), slider=document.createElement('input');
        const out=document.createElement('output');
        slider.type='range'; slider.min=0; slider.max=100;
        slider.id='gain-'+layer.clip+'-'+i; label.htmlFor=slider.id;
        label.textContent=Math.round(layer.gain[i-1]*100)+'% pressure';
        slider.value=Math.round(layer.gain[i]*100); out.value=slider.value+'%';
        slider.oninput=()=>{
          layer.gain[i]=Number(slider.value)/100;
          out.value=slider.value+'%'; update();
          $('curveStatus').textContent='Unsaved changes';
        };
        label.append(out); group.append(label,slider);
      }
      $('points').append(group);
    }
  }
  function apply(points){
    if(!Array.isArray(points)||points.length!==original.length||
       !points.every((a,j)=>Array.isArray(a)&&a.length===original[j].length&&
       a.every((v,i)=>Number.isFinite(v)&&(i%2?v>=0&&v<=1:v===original[j][i]))))
      throw Error('Invalid preset');
    layers.forEach((l,i)=>l.gain=points[i].slice());
    show(); update();
  }
  $('saveCurve').onclick=()=>{
    try{localStorage.setItem(key,JSON.stringify(layers.map(l=>l.gain)));
      $('curveStatus').textContent='Saved on this device';}
    catch{$('curveStatus').textContent='Storage unavailable';}
  };
  $('loadCurve').onclick=()=>{
    try{apply(JSON.parse(localStorage.getItem(key))); $('curveStatus').textContent='Preset restored';}
    catch{$('curveStatus').textContent='No compatible preset';}
  };
  $('defaults').onclick=()=>{apply(original);$('curveStatus').textContent='Default curves restored';};
  show();
}
async function init(){
  bank=(await (await get('bank.json')).json()).events;
  editCurves(bank.contact);
  for(const l of bank.contact){
    const b=document.createElement('button');
    b.textContent=l.clip.toUpperCase();b.setAttribute('aria-pressed',true);
    b.onclick=()=>{if(muted.has(l.clip))muted.delete(l.clip);else muted.add(l.clip);
      b.setAttribute('aria-pressed',!muted.has(l.clip));update()};
    $('layers').append(b);
  }
  const layers=Object.values(bank).flat();
  pending=layers.length;
  statusText();
  const offline=new OfflineAudioContext(1,1,44100);
  buffers={};
  for(const id of ['music','grind','hit','demo']){
    $(id).onclick=async()=>{
      if(!ctx){
        ctx=new AudioContext();master=ctx.createGain();meter=ctx.createAnalyser();meter.fftSize=512;
        data=new Uint8Array(512); const limiter=ctx.createDynamicsCompressor();
        limiter.threshold.value=-5; limiter.ratio.value=12;
        master.connect(limiter).connect(meter).connect(ctx.destination);update();
      }
      await ctx.resume();
      if(id==='demo')demo();else if(id==='hit')strike();else toggle(id,!$(id).matches('[aria-pressed=true]'));
    };
  }
  const ready=name=>bank[name].every(l=>buffers[l.clip]);
  let failures=0;
  await Promise.all(layers.map(async l=>{
    try {
      const bytes=await (await get('audio/'+l.clip+'.wav')).arrayBuffer();
      buffers[l.clip]=await offline.decodeAudioData(bytes);
    } catch { failures++; }
    pending--;
    $('grind').disabled=!ready('contact');
    $('hit').disabled=!ready('impact');
    $('music').disabled=!ready('prelude')||!ready('gymnopedie');
    $('demo').disabled=!!pending||!!failures;
    statusText();
  }));
  if(failures)throw Error('Incomplete bank');
  statusText();
}
init().catch(()=>{$('status').textContent='LOAD FAILED · RELOAD'});
