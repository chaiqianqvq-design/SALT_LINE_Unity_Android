import test from 'node:test';
import assert from 'node:assert/strict';
import {once} from 'node:events';
import {createHash, createHmac} from 'node:crypto';
import {createSocket} from 'node:dgram';
import {createCoordinator} from './server.mjs';

test('integrated rooms isolate network keys, reserve unique addresses and never publish credentials', async t => {
 const server=createCoordinator({port:0,host:'127.0.0.1',easyTierEnabled:true});
 t.after(()=>server.close());
 await once(server,'listening');
 const base='http://127.0.0.1:'+server.address().port;
 const post=async(path,body)=>{
  const response=await fetch(base+path,{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify(body)});
  return {status:response.status,...await response.json()};
 };
 const create=()=>post('/v1/rooms',{map:'tidal',name:'Host',capacity:4,port:7777,protocol:8});
 const first=await create(),second=await create();
 assert.equal(first.status,201);
 assert.match(first.overlay.network,/^saltline-[0-9a-f]{32}$/);
 assert.match(first.overlay.secret,/^[0-9a-f]{64}$/);
 assert.equal(first.overlay.address,'10.203.77.1');
 assert.equal(first.overlay.peer,'udp://156.254.6.107:11010');
 assert.notEqual(first.overlay.secret,second.overlay.secret);
 assert.notEqual(first.overlay.network,second.overlay.network);
 const path='/v1/rooms/'+first.code;
 const join=()=>post(path+'/join',{name:'Guest',protocol:8});
 assert.equal((await join()).status,409);
 assert.deepEqual((await(await fetch(base+'/v1/rooms?view=all')).json()).rooms,[]);
 assert.equal((await post(path+'/heartbeat',{token:'invalid',ready:true})).status,403);
 assert.equal((await post(path+'/heartbeat',{token:first.token,ready:true})).phase,'lobby');
 const guest=await join(),other=await join();
 assert.equal(guest.overlay.address,'10.203.77.2');
 assert.equal(other.overlay.address,'10.203.77.3');
 assert.equal(guest.overlay.secret,first.overlay.secret);
 assert.equal(guest.overlay.hostAddress,first.overlay.address);
 assert.deepEqual((await post(path+'/resume',{token:guest.token})).overlay,guest.overlay);
 assert.equal((await post(path+'/resume',{token:'invalid'})).status,403);
 assert.equal((await post(path+'/join',{protocol:7})).status,409);
 const publicText=await(await fetch(base+'/v1/rooms?view=all')).text();
 const healthText=await(await fetch(base+'/healthz')).text();
 for(const text of [publicText,healthText]) {
  assert.ok(!text.includes(first.overlay.secret));
  assert.ok(!text.includes(first.overlay.network));
  assert.ok(!text.includes(first.token));
 }
 assert.equal(JSON.parse(healthText).integratedNetworking,true);
 assert.equal((await post(path+'/leave',{token:guest.token})).status,200);
 assert.equal((await join()).overlay.address,'10.203.77.2');
 assert.equal((await join()).status,200);
 assert.equal((await join()).status,409);
});

test('integrated room creation fails explicitly until the server feature is enabled', async t => {
 const server=createCoordinator({port:0,host:'127.0.0.1',easyTierEnabled:false});
 t.after(()=>server.close());
 await once(server,'listening');
 const base='http://127.0.0.1:'+server.address().port;
 const response=await fetch(base+'/v1/rooms',{method:'POST',headers:{'content-type':'application/json'},
  body:JSON.stringify({map:'tidal',capacity:4,port:7777,protocol:8})});
 assert.equal(response.status,503);
 assert.equal((await response.json()).error,'integrated networking unavailable');
 assert.deepEqual((await(await fetch(base+'/v1/rooms?view=all')).json()).rooms,[]);
});

test('optional UDP relay forwards only authenticated packets between current room peers', {timeout:5000}, async t => {
 const server=createCoordinator({port:0,host:'127.0.0.1',punchPort:0,relayEnabled:true});
 t.after(()=>server.close());
 await Promise.all([once(server,'listening'),once(server.punch,'listening')]);
 const port=server.punch.address().port;
 const base='http://127.0.0.1:'+server.address().port+'/v1/rooms';
 const post=async(path,body)=>(await fetch(base+path,{
  method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify(body)
 })).json();
 const create=relayCapable=>post('',{map:'tidal',name:'Host',capacity:4,port:7777,protocol:7,relayCapable});
 const join=room=>post('/'+room.code+'/join',{name:'Guest',protocol:7});
 const legacy=await create(false);
 assert.equal((await join(legacy)).relayAvailable,false);
 const room=await create(true);
 const guest=await join(room);
 assert.equal(guest.relayAvailable,true);
 assert.equal(guest.punchPort,port);

 const sign=(key,body)=>createHmac('sha256',key).update(body).digest().subarray(0,16);
 async function udp() {
  const socket=createSocket('udp4');
  t.after(()=>socket.close());
  socket.bind(0,'127.0.0.1');
  await once(socket,'listening');
  return socket;
 }
 function read(socket,match,ms=400) {
  return new Promise(resolve=>{
   const timer=setTimeout(()=>done(null),ms);
   function received(packet) {if(match(packet))done(packet);}
   function done(packet) {
    clearTimeout(timer);
    socket.off('message',received);
    resolve(packet);
   }
   socket.on('message',received);
  });
 }
 const send=(socket,packet)=>socket.send(packet,port,'127.0.0.1');
 async function register(socket,reply) {
  const key=Buffer.from(reply.punchTicket,'hex');
  const id=createHash('sha256').update(key).digest().subarray(0,16);
  const challenge=read(socket,p=>p.length===17 && p[0]===0x43);
  send(socket,Buffer.concat([Buffer.from('R'),id]));
  const cookie=await challenge;
  assert.ok(cookie);
  const body=Buffer.concat([Buffer.from('R'),id,cookie.subarray(1)]);
  const result=read(socket,p=>p[0]===0x57);
  send(socket,Buffer.concat([body,sign(key,body)]));
  assert.ok(await result);
  return key;
 }

 const [hostSocket,guestSocket,foreignSocket]=await Promise.all([udp(),udp(),udp()]);
 await register(hostSocket,room);
 const introduction=read(guestSocket,p=>p.length===55 && p[0]===0x49);
 const key=await register(guestSocket,guest);
 const packet=await introduction;
 assert.ok(packet);
 const mask=sign(key,packet.subarray(0,23));
 const peerKey=packet.subarray(23,39).map((byte,i)=>byte^mask[i]);
 const id=createHash('sha256').update(peerKey).digest().subarray(0,8);
 function frame(kind,sequence,payload='') {
  const header=Buffer.alloc(13);
  header[0]=kind;
  id.copy(header,1);
  header.writeUInt32LE(sequence,9);
  const body=Buffer.concat([header,Buffer.from(payload)]);
  return Buffer.concat([body,sign(peerKey,body)]);
 }
 async function exchange(from,to,packet,accepted=true) {
  const result=read(to,p=>p.equals(packet),accepted?400:100);
  send(from,packet);
  assert.deepEqual(await result,accepted?packet:null);
 }
 await exchange(hostSocket,guestSocket,frame(0xc3,1,'early'),false);
 await exchange(foreignSocket,hostSocket,frame(0x41,1),false);
 const forged=frame(0x41,1);
 forged[forged.length-1]^=1;
 await exchange(guestSocket,hostSocket,forged,false);
 await exchange(guestSocket,hostSocket,frame(0x41,1));
 await exchange(hostSocket,guestSocket,frame(0xc2,1));
 await exchange(guestSocket,hostSocket,frame(0x43,2,'guest input'));
 await exchange(hostSocket,guestSocket,frame(0xc3,2,'host snapshot'));
 const resumed=await post('/'+room.code+'/resume',{token:guest.token});
 assert.equal(resumed.relayAvailable,true);
 assert.notEqual(resumed.punchTicket,guest.punchTicket);
 await exchange(guestSocket,hostSocket,frame(0x43,3,'old connection'),false);
});

test('lobby-only: create, list, join, capacity, start, resume, auth, leave',async()=>{
 const s=createCoordinator({port:0,host:'127.0.0.1'});
 await once(s,'listening');
 const url='http://127.0.0.1:'+s.address().port;
 const post=async(path,body)=>{const r=await fetch(url+path,{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify(body)});return {status:r.status,...await r.json()};};
 try{
  const health=await(await fetch(url+'/healthz')).json(); assert.equal(health.service,'lobby-only');
  assert.equal((await post('/v1/rooms',{map:'junction',capacity:9,port:7777})).status,400);
  const host=await post('/v1/rooms',{map:'tidal',capacity:2,name:'H',port:7777});
  assert.equal(host.status,201);assert.equal(host.code.length,5);assert.equal(host.hostIp,'127.0.0.1');
  const listed=await(await fetch(url+'/v1/rooms')).json();assert.equal(listed.rooms.length,1);
  const other=await post('/v1/rooms/'+host.code+'/join',{name:'C'});
  assert.equal(other.status,200);assert.notEqual(other.token,host.token);
  assert.equal((await post('/v1/rooms/'+host.code+'/join',{name:'X'})).status,409);
  assert.equal((await post('/v1/rooms/'+host.code+'/start',{token:other.token})).status,403);
  assert.equal((await post('/v1/rooms/'+host.code+'/start',{token:host.token})).status,200);
  assert.equal((await post('/v1/rooms/'+host.code+'/join',{name:'X'})).status,409);
  assert.equal((await post('/v1/rooms/'+host.code+'/resume',{token:other.token})).status,200);
  assert.equal((await post('/v1/rooms/'+host.code+'/resume',{token:'fake'})).status,403);
  assert.equal((await post('/v1/rooms/'+host.code+'/resume',{token:'鹽鹽鹽'})).status,403);
  assert.equal((await post('/v1/rooms/'+host.code+'/input',{position:{x:5}})).status,404);
  assert.equal((await post('/v1/rooms/'+host.code+'/leave',{token:host.token})).status,200);
  assert.equal((await post('/v1/rooms/'+host.code+'/resume',{token:other.token})).status,404);
 } finally {s.close();await once(s,'close');}
});

test('room browser reports only host-confirmed players and keeps full rooms visible', async () => {
 const server=createCoordinator({port:0,host:'127.0.0.1'});
 await once(server,'listening');
 const base='http://127.0.0.1:'+server.address().port+'/v1/rooms';
 const post=async(path,body)=>{
  const result=await fetch(base+path,{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify(body)});
  return result.json();
 };
 const list=async(query='')=>(await(await fetch(base+query)).json()).rooms;
 try{
  const host=await post('',{map:'dry-channel',capacity:2,name:'夜雨',port:7777,confirmRoster:true,protocol:4});
  const room='/'+host.code;
  assert.equal(host.ok,true);
  assert.equal((await post(room+'/join',{name:'旧版本'})).error,'incompatible version');
  const guest=await post(room+'/join',{name:'海风',protocol:4});
  assert.equal((await post(room+'/approve',{token:guest.token,member:guest.token})).error,'host only');
  assert.equal((await post(room+'/approve',{token:host.token,member:'invalid'})).error,'invalid member');
  assert.equal((await post(room+'/approve',{token:host.token,member:guest.token})).ok,true);
  const [reserved]=await list('?view=all');
  assert.deepEqual(reserved,{code:host.code,map:'dry-channel',players:1,capacity:2,phase:'lobby',
   hostName:'夜雨',full:true,protocol:4,roster:[{name:'夜雨',host:true}]});
  assert.deepEqual(await list(),[]);
  await post(room+'/heartbeat',{token:guest.token,connected:[guest.token]});
  assert.equal((await list('?view=all'))[0].players,1);
  await post(room+'/heartbeat',{token:host.token,connected:[guest.token]});
  const [confirmed]=await list('?view=all');
  assert.equal(confirmed.players,2);
  assert.deepEqual(confirmed.roster,[{name:'夜雨',host:true},{name:'海风',host:false}]);
  await post(room+'/leave',{token:guest.token});
  assert.equal((await list('?view=all'))[0].players,1);
  await post(room+'/leave',{token:host.token});
  assert.deepEqual(await list('?view=all'),[]);
 } finally {server.close();await once(server,'close');}
});

test('deployment proxy preserves the host address and direct mode ignores spoofed headers', async () => {
  for (const loopbackProxy of [true, false]) {
    const server=createCoordinator({port:0,host:'127.0.0.1',loopbackProxy});
    await once(server,'listening');
    const origin='http://127.0.0.1:'+server.address().port;
    const create=async forwarded=>{
      const headers={'content-type':'application/json'};
      if(forwarded)headers['x-saltline-client-ip']=forwarded;
      return fetch(origin+'/v1/rooms',{method:'POST',headers,
        body:JSON.stringify({map:'tidal',capacity:2,name:'测试',port:7777,protocol:4})});
    };
    try {
      assert.equal((await fetch(origin+'/healthz')).status,200);
      if(loopbackProxy) {
        assert.equal((await create()).status,400);
        assert.equal((await create('192.0.2.4, 192.0.2.5')).status,400);
      }
      const result=await create('192.0.2.4');
      assert.equal(result.status,201);
      const host=await result.json();
      assert.equal(host.hostIp,loopbackProxy?'192.0.2.4':'127.0.0.1');
      const joined=await fetch(origin+'/v1/rooms/'+host.code+'/join',{
        method:'POST', headers:{'content-type':'application/json','x-saltline-client-ip':'192.0.2.5'},
        body:JSON.stringify({name:'Guest',protocol:4})
      });
      assert.equal(joined.status,200);
      assert.equal((await joined.json()).hostIp,host.hostIp);
    } finally {server.close();await once(server,'close');}
  }
});

test('room probes require a public compatible room and a host-advertised UDP port', async () => {
 const server=createCoordinator({port:0,host:'127.0.0.1'});
 await once(server,'listening');
 const base='http://127.0.0.1:'+server.address().port+'/v1/rooms';
 const post=async(path,body)=>{
  const r=await fetch(base+path,{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify(body)});
  return {status:r.status,...await r.json()};
 };
 try{
  const open=await post('',{map:'tidal',capacity:2,port:7777,protocol:4});
  const closed=await post('',{map:'tidal',capacity:2,port:7777,protocol:4,listed:false});
  const openPath='/'+open.code, closedPath='/'+closed.code;
  assert.equal((await post(openPath+'/probe',{protocol:4})).status,404);
  await post(openPath+'/heartbeat',{token:open.token,probePort:7789});
  assert.equal((await post(openPath+'/probe',{protocol:4})).status,404);
  await post(openPath+'/heartbeat',{token:open.token,probePort:7778});
  await post(closedPath+'/heartbeat',{token:closed.token,probePort:7778});
  assert.equal((await post(closedPath+'/probe',{protocol:4})).status,404);
  assert.equal((await post(openPath+'/probe',{protocol:3})).status,404);
  const ticket=await post(openPath+'/probe',{protocol:4});
  assert.equal(ticket.ok,true);
  assert.equal(ticket.port,7778);
  assert.equal(ticket.hostIp,'127.0.0.1');
  const data=Buffer.from(ticket.challenge,'base64');
  assert.equal(data.length,32);
  assert.deepEqual(data.subarray(16),createHmac('sha256',open.token).update(data.subarray(0,16)).digest().subarray(0,16));
  assert.ok(data.readUInt32BE(12)>Date.now()/1000);
 } finally {server.close();await once(server,'close');}
});

test('fixed /gameapi deployment supports protocol 5 and rejects legacy root routes',async()=>{
 const server=createCoordinator({port:0,host:'127.0.0.1',basePath:'/gameapi',loopbackProxy:true});
 await once(server,'listening');
 const origin='http://127.0.0.1:'+server.address().port;
 const post=async(path,body,ip)=>{
  const r=await fetch(origin+'/gameapi/v1/rooms'+path,{method:'POST',
   headers:{'content-type':'application/json','x-saltline-client-ip':ip},body:JSON.stringify(body)});
  return {status:r.status,...await r.json()};
 };
 try{
  assert.equal((await fetch(origin+'/healthz')).status,404);
  assert.equal((await fetch(origin+'/gameapiX/healthz')).status,404);
  assert.equal((await fetch(origin+'/gameapi/healthz')).status,200);
  assert.equal((await fetch(origin+'/gameapi/v1/rooms')).status,400);
  const host=await post('',{map:'junction',capacity:2,port:7777,protocol:5},'203.0.113.10');
  assert.equal(host.status,201);
  assert.equal(host.hostIp,'203.0.113.10');
  assert.equal((await post('/'+host.code+'/join',{protocol:4},'203.0.113.20')).status,409);
  const guest=await post('/'+host.code+'/join',{protocol:5},'203.0.113.20');
  assert.equal(guest.status,200);
  assert.equal(guest.hostIp,'203.0.113.10');
 } finally {server.close();await once(server,'close');}
});

test('solo host starts, late guest joins, host bot roster consumes capacity',async t=>{
 const s=createCoordinator({port:0,host:'127.0.0.1',easyTierEnabled:true});t.after(()=>s.close());await once(s,'listening');
 const base='http://127.0.0.1:'+s.address().port;
 const post=async(path,body)=>{const r=await fetch(base+path,{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify(body)});return {status:r.status,...await r.json()};};
 const host=await post('/v1/rooms',{map:'tidal',capacity:3,name:'Host',port:7777,protocol:8,confirmRoster:true});
 const path='/v1/rooms/'+host.code;
 assert.equal((await post(path+'/heartbeat',{token:host.token,ready:true})).phase,'lobby');
 assert.equal((await post(path+'/start',{token:'fake'})).status,403);
 assert.equal((await post(path+'/start',{token:host.token})).status,200);
 const guest=await post(path+'/join',{protocol:8,name:'Late'});assert.equal(guest.status,200);
 assert.equal((await post(path+'/approve',{token:host.token,member:guest.token})).status,200);
 assert.equal((await post(path+'/heartbeat',{token:guest.token,bots:[{id:'4',name:'Fake'}]})).players,1);
 const hb=await post(path+'/heartbeat',{token:host.token,connected:[guest.token],bots:[{id:'100',name:'Nova'}]});
 assert.equal(hb.players,3);
 const rooms=(await(await fetch(base+'/v1/rooms?view=all')).json()).rooms;
 assert.equal(rooms[0].full,true);assert.equal(rooms[0].players,3);assert.equal(rooms[0].roster[2].name,'Nova');
 assert.equal((await post(path+'/join',{protocol:8,name:'Full'})).status,409);
 await post(path+'/heartbeat',{token:host.token,connected:[guest.token],bots:[]});
 assert.equal((await post(path+'/join',{protocol:8,name:'Third'})).status,200);
});

test('feature grants restrict panels per member, validate host roster and revoke live', async t => {
 const server=createCoordinator({port:0,host:'127.0.0.1',basePath:'/gameapi',adminToken:'test-administrator'});
 t.after(()=>server.close());await once(server,'listening');
 const base='http://127.0.0.1:'+server.address().port+'/gameapi';
 const post=async(path,body,admin=false)=>{
  const response=await fetch(base+path,{method:'POST',headers:{'content-type':'application/json',...(admin?{authorization:'Bearer test-administrator'}:{})},body:JSON.stringify(body)});
  return {status:response.status,...await response.json()};
 };
 const host=await post('/v1/rooms',{map:'relay-yard',name:'Host',capacity:4,port:7777,protocol:9});
 assert.equal(host.status,201);
 const guest=await post('/v1/rooms/'+host.code+'/join',{name:'Guest',protocol:9});
 assert.equal((await post('/v1/admin/rooms',{})).status,403);
 const rooms=(await post('/v1/admin/rooms',{},true)).rooms;
 const member=rooms[0].members.find(m=>m.name==='Guest');
 assert.equal((await post('/v1/admin/grant',{room:host.code,member:member.id,panels:['character','weapon']},true)).status,200);
 const presence={room:host.code,roomToken:guest.token,classicMembers:[host.token,guest.token]};
 const reply=await post('/v1/access/presence',presence);
 assert.deepEqual(reply.panels,['character','weapon']);assert.equal(reply.level,1);
 assert.equal(reply.canAddBot,false);assert.equal(reply.classicRoster,undefined);
 assert.equal((await post('/v1/access/test-bot',presence)).status,403);
 const roster=await post('/v1/access/presence',{...presence,roomToken:host.token});
 assert.deepEqual(roster.classicRoster.map(r=>r.panels),[[],['character','weapon']]);
 assert.ok(!JSON.stringify(rooms).includes(guest.token));
 assert.equal((await post('/v1/access/presence',{...presence,roomToken:'forged',panels:['players'],level:2})).status,403);
 assert.equal((await post('/v1/admin/grant',{room:host.code,member:member.id,panels:['unknown']},true)).status,400);
 await post('/v1/admin/grant',{room:host.code,member:member.id,panels:['vehicles']},true);
 const vehicleGrant=await post('/v1/access/presence',presence);
 assert.equal(vehicleGrant.level,2);assert.deepEqual(vehicleGrant.panels,['vehicles']);
 assert.equal(vehicleGrant.canAddBot,false);
 const vehicleRoster=await post('/v1/access/presence',{...presence,roomToken:host.token});
 assert.equal(vehicleRoster.classicRoster[1].level,2);
 assert.deepEqual(vehicleRoster.classicRoster[1].panels,['vehicles']);
 const oldNotice=reply.notice;
 await post('/v1/admin/grant',{room:host.code,member:member.id,panels:['training']},true);
 const training=await post('/v1/access/test-bot',presence);
 assert.equal(training.canAddBot,true);assert.notEqual(training.notice,oldNotice);
 await post('/v1/admin/grant',{room:host.code,member:member.id,panels:[]},true);
 const revoked=await post('/v1/access/presence',presence);
 assert.equal(revoked.level,0);assert.deepEqual(revoked.panels,[]);
 assert.equal((await post('/v1/access/test-bot',presence)).status,403);
 const page=await fetch(base+'/admin');assert.equal(page.status,200);
 assert.ok((await page.text()).includes('枪械与枪械模型切换'));
});

test('admin grant API stays closed when no backend token is configured',async t=>{
 const server=createCoordinator({port:0,host:'127.0.0.1',adminToken:''});
 t.after(()=>server.close());await once(server,'listening');
 const response=await fetch('http://127.0.0.1:'+server.address().port+'/v1/admin/rooms',{
  method:'POST',headers:{'Content-Type':'application/json',Authorization:'Bearer '},body:'{}'});
 assert.equal(response.status,403);
});
