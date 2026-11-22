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
