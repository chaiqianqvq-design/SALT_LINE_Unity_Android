import test from 'node:test';
import assert from 'node:assert/strict';
import {createServer} from 'node:http';
import {once} from 'node:events';
import {mkdtemp,readFile,rm,stat} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {createCoordinator} from './server.mjs';
import {BrainService} from './brain.mjs';

async function fixture(t) {
 const directory=await mkdtemp(join(tmpdir(),'saltline-brain-'));
 const upstreamRequests=[];
 const state={transcript:'小冉，盯住敌人',models:['decision-model','speech-model','embedding-model'],result:{action:'focus',targetId:'1'},delay:null,badChat:false};
 const upstream=createServer(async(req,res)=>{
  const chunks=[];for await(const chunk of req)chunks.push(chunk);
  const raw=Buffer.concat(chunks);
  upstreamRequests.push({path:req.url,authorization:req.headers.authorization,raw:raw.toString('utf8')});
  res.setHeader('Content-Type','application/json');
  if(req.url.endsWith('/models'))return res.end(JSON.stringify({data:state.models.map(id=>({id}))}));
  if(req.url.endsWith('/audio/transcriptions'))return res.end(JSON.stringify({text:state.transcript}));
  if(state.delay)await state.delay;
  if(state.badChat){res.writeHead(400);res.end(JSON.stringify({error:'fixture-secret'}));return;}
  const body=JSON.parse(raw.toString());
  const content=body.messages[0]?.content==='Reply with the word OK.'?'OK':JSON.stringify(state.result);
  res.end(JSON.stringify({choices:[{message:{content}}]}));
 });
 upstream.listen(0,'127.0.0.1');await once(upstream,'listening');
 const baseUrl='http://127.0.0.1:'+upstream.address().port+'/v1';
 const configPath=join(directory,'api.json');
 const server=createCoordinator({port:0,host:'127.0.0.1',adminToken:'fixture-admin',aiConfigPath:configPath});
 await once(server,'listening');
 t.after(async()=>{server.closeAllConnections();upstream.closeAllConnections();await Promise.all([new Promise(r=>server.close(r)),new Promise(r=>upstream.close(r))]);await rm(directory,{recursive:true,force:true});});
 const post=async(path,body={},admin=false)=>{
  const response=await fetch('http://127.0.0.1:'+server.address().port+path,{method:'POST',headers:{'Content-Type':'application/json',...(admin?{Authorization:'Bearer fixture-admin'}:{})},body:JSON.stringify(body)});
  return {status:response.status,...await response.json()};
 };
 const host=await post('/v1/rooms',{map:'relay-yard',name:'Host',capacity:8,port:7777,protocol:9});
 const guest=await post('/v1/rooms/'+host.code+'/join',{name:'敌人',protocol:9});
 const brainState={width:64,depth:64,mode:'爆破',siteA:{x:-21,y:0,z:13},siteB:{x:21,y:0,z:13},players:[
  {id:'0',name:'Host',team:0,bot:false,alive:true,x:0,z:-20,member:host.token,lastKiller:'1'},
  {id:'1',name:'敌人',team:1,bot:false,alive:true,x:10,z:20,member:guest.token,lastKiller:'0'},
  {id:'100',name:'小冉甲',team:0,bot:true,alive:true,x:-5,z:-10,member:''},
  {id:'101',name:'小冉乙',team:1,bot:true,alive:true,x:5,z:10,member:''}
 ]};
 const presence={room:host.code,roomToken:host.token,brainState,classicMembers:[host.token,guest.token]};
 await post('/v1/access/presence',presence);
 async function configure(extra={}) {
  const models=await post('/v1/admin/ai/models',{baseUrl,apiKey:'fixture-secret'},true);assert.equal(models.status,200);
  const saved=await post('/v1/admin/ai/config',{save:true,baseUrl,apiKey:'fixture-secret',model:'decision-model',speechModel:'speech-model',enabled:true,voiceEnabled:true,...extra},true);
  assert.equal(saved.status,200);return saved;
 }
 return {post,host,guest,presence,state,upstreamRequests,baseUrl,configPath,configure};
}

test('custom API catalog, private persistence, decision call, game delivery and execution receipt',async t=>{
 const f=await fixture(t);
 assert.equal((await f.post('/v1/admin/ai/config')).status,403);
 const saved=await f.configure();
 assert.equal(saved.hasKey,true);assert.equal(saved.apiKey,undefined);
 assert.equal((await stat(f.configPath)).mode&0o777,0o600);
 assert.equal(JSON.parse(await readFile(f.configPath,'utf8')).apiKey,'fixture-secret');
 const restarted=new BrainService({configPath:f.configPath});
 const loaded=await restarted.getConfig();assert.equal(loaded.model,'decision-model');assert.equal(loaded.hasKey,true);assert.equal(loaded.apiKey,undefined);
 assert.equal((await f.post('/v1/admin/ai/test',{},true)).status,200);
 const command=await f.post('/v1/admin/ai/command',{room:f.host.code,text:'小冉盯住敌人'},true);
 assert.equal(command.status,200);
 const delivery=await f.post('/v1/access/presence',f.presence);
 assert.equal(delivery.brainEnabled,true);assert.equal(delivery.brainVoiceEnabled,true);
 assert.deepEqual(delivery.brainOrders[0].botIds,['100']);
 assert.equal(delivery.brainOrders[0].action,'focus');assert.equal(delivery.brainOrders[0].targetId,'1');
 const repeated=await f.post('/v1/access/presence',f.presence);
 assert.equal(repeated.brainOrders[0].id,command.id);
 await f.post('/v1/access/presence',{...f.presence,brainAck:command.id,brainReports:[{id:command.id,ok:true,message:'已执行 1/1 个小冉'}]});
 const after=await f.post('/v1/access/presence',f.presence);assert.deepEqual(after.brainOrders,[]);
 const status=await f.post('/v1/admin/ai/status',{room:f.host.code},true);
 assert.equal(status.log.at(-1).status,'applied');
 const request=f.upstreamRequests.find(r=>r.path.endsWith('/chat/completions')&&r.raw.includes('小冉盯住敌人'));
 assert.equal(request.authorization,'Bearer fixture-secret');
 assert.ok(!request.raw.includes(f.host.token));assert.ok(!request.raw.includes(f.guest.token));
 assert.ok(!JSON.stringify(status).includes('fixture-secret'));
});

test('API model selection uses catalog, errors redact provider secrets, endpoint changes clear saved key',async t=>{
 const f=await fixture(t);await f.configure();
 const unknown=await f.post('/v1/admin/ai/config',{save:true,baseUrl:f.baseUrl,model:'invented'},true);
 assert.equal(unknown.status,400);
 f.state.badChat=true;
 const failure=await f.post('/v1/admin/ai/test',{},true);
 assert.equal(failure.status,502);assert.ok(!JSON.stringify(failure).includes('fixture-secret'));
 const another=f.baseUrl.replace('/v1','/alternate/v1');
 await f.post('/v1/admin/ai/models',{baseUrl:another},true);
 assert.equal(f.upstreamRequests.at(-1).authorization,undefined);
});

test('game commands use authenticated speaker and team, difficulty bypasses model and delivery records failures',async t=>{
 const f=await fixture(t);
 const direct=await f.post('/v1/brain/command',{room:f.host.code,roomToken:f.host.token,text:'/qd 5'});
 assert.equal(direct.status,200);assert.equal(f.upstreamRequests.length,0);
 const delivery=await f.post('/v1/access/presence',f.presence);
 assert.equal(delivery.brainOrders[0].difficulty,5);assert.deepEqual(delivery.brainOrders[0].botIds,['100']);
 const denied=await f.post('/v1/brain/command',{room:f.host.code,roomToken:f.guest.token,text:'/qd 1'});
 assert.equal(denied.status,403);
 await f.configure();f.state.result={action:'focus',targetId:'0',botIds:['101']};
 const guestOrder=await f.post('/v1/brain/command',{room:f.host.code,roomToken:f.host.token,speaker:'1',text:'小冉盯住Host'});
 assert.equal(guestOrder.status,200);
 const spoof=await f.post('/v1/brain/command',{room:f.host.code,roomToken:f.guest.token,speaker:'0',text:'小冉跟我走'});
 assert.equal(spoof.status,403);
 f.state.result={action:'focus',targetId:'0',botIds:['100']};
 const otherTeam=await f.post('/v1/brain/command',{room:f.host.code,roomToken:f.guest.token,text:'小冉盯住Host'});
 assert.equal(otherTeam.status,403);
 await f.post('/v1/access/presence',{...f.presence,brainAck:guestOrder.id,brainReports:[{id:guestOrder.id,ok:false,message:'目标已离开'}]});
 const status=await f.post('/v1/admin/ai/status',{room:f.host.code},true);
 assert.equal(status.log.find(e=>e.id===guestOrder.id).status,'failed');
});

test('model actions validate target and coordinates, clamp tuning and respect newer immediate commands',async t=>{
 const f=await fixture(t);await f.configure();
 f.state.result={action:'move',x:1000,z:0};
 assert.equal((await f.post('/v1/admin/ai/command',{room:f.host.code,text:'去远处'},true)).status,422);
 f.state.result={action:'focus',targetId:'missing'};
 assert.equal((await f.post('/v1/admin/ai/command',{room:f.host.code,text:'盯住那人'},true)).status,422);
 f.state.result={action:'guard',x:2,z:3,difficulty:4,tuning:{reactionMs:0,aimError:100,turnRate:100,burst:100,strafe:100,recoil:100}};
 const tuned=await f.post('/v1/admin/ai/command',{room:f.host.code,text:'守住这里'},true);assert.equal(tuned.status,200);
 const poll=await f.post('/v1/access/presence',f.presence);
 assert.equal(poll.brainOrders[0].tuning.reactionMs,220);assert.equal(poll.brainOrders[0].tuning.aimError,1.6);
 assert.equal(poll.brainOrders[0].tuning.recoil,.8);
 let release;f.state.delay=new Promise(resolve=>release=resolve);f.state.result={action:'cancel'};
 const slow=f.post('/v1/admin/ai/command',{room:f.host.code,text:'取消'},true);
 while(!f.upstreamRequests.at(-1)?.raw.includes('取消'))await new Promise(r=>setTimeout(r,5));
 const immediate=await f.post('/v1/admin/ai/command',{room:f.host.code,text:'/qd 2'},true);
 assert.equal(immediate.status,200);release();
 assert.equal((await slow).status,409);
});

test('speech model receives WAV and transcribed instruction reaches game order queue',async t=>{
 const f=await fixture(t);await f.configure();
 const audio=Buffer.alloc(16044);audio.write('RIFF');audio.writeUInt32LE(audio.length-8,4);audio.write('WAVEfmt ',8);
 audio.writeUInt32LE(16,16);audio.writeUInt16LE(1,20);audio.writeUInt16LE(1,22);audio.writeUInt32LE(16000,24);
 audio.writeUInt32LE(32000,28);audio.writeUInt16LE(2,32);audio.writeUInt16LE(16,34);audio.write('data',36);audio.writeUInt32LE(audio.length-44,40);
 const result=await f.post('/v1/brain/voice',{room:f.host.code,roomToken:f.host.token,speaker:'0',wav:audio.toString('base64')});
 assert.equal(result.status,200);assert.equal(result.action,'focus');
 const request=f.upstreamRequests.find(r=>r.path.endsWith('/audio/transcriptions'));
 assert.ok(request.raw.includes('speech-model'));assert.ok(request.raw.includes('RIFF'));
 const poll=await f.post('/v1/access/presence',f.presence);assert.equal(poll.brainOrders[0].targetId,'1');
});


test('a room closed during model inference never receives the delayed action',async t=>{
 const f=await fixture(t);await f.configure();
 let release;f.state.delay=new Promise(resolve=>release=resolve);
 const pending=f.post('/v1/admin/ai/command',{room:f.host.code,text:'小冉盯住敌人'},true);
 while(!f.upstreamRequests.at(-1)?.raw.includes('小冉盯住敌人'))await new Promise(r=>setTimeout(r,5));
 await f.post('/v1/rooms/'+f.host.code+'/leave',{token:f.host.token});
 release();assert.equal((await pending).status,409);
});
