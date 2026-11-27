import test from 'node:test';
import assert from 'node:assert/strict';
import {once} from 'node:events';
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
