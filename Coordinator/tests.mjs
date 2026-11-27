import test from 'node:test';
import assert from 'node:assert/strict';
import {once} from 'node:events';
import {createHmac} from 'node:crypto';
import {createCoordinator} from './server.mjs';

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
