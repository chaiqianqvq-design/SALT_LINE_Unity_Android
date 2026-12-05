import {BrainService} from './brain.mjs';
import {accessRoute} from './access.mjs';
/** SALT LINE room coordinator and optional UDP relay. The room host runs the game. */
import {createServer} from 'node:http';
import {readFile} from 'node:fs/promises';
import {activePunchPort, disablePunch, enablePunch, punchReply, startPunchServer} from './punch.mjs';
import {isIP} from 'node:net';
import {createHmac, randomBytes, randomInt, randomUUID, timingSafeEqual} from 'node:crypto';

const ABC='ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
const GRACE=45_000, HOST_TTL=20_000, MAX_ROOMS=128;
const capacityValid=n=>Number.isInteger(n)&&n>=2&&n<=8;
const mapIds=new Set(['junction','tidal','dry-channel','relay-yard']);
const validMap=m=>mapIds.has(m);
const protocolVersion=n=>Number.isInteger(n)&&n>0&&n<=65535?n:0;
const code=()=>Array.from({length:5},()=>ABC[randomInt(ABC.length)]).join('');
const token=()=>randomBytes(24).toString('base64url');
const cleanName=n=>typeof n==='string'?[...n.trim()].slice(0,18).join('')||'游骑兵':'游骑兵';
const safeEqual=(a,b)=>{if(typeof a!=='string'||typeof b!=='string')return false;const x=Buffer.from(a),y=Buffer.from(b);return x.length===y.length&&timingSafeEqual(x,y);};
const json=(res,status,obj)=>{res.writeHead(status,{'content-type':'application/json; charset=utf-8','cache-control':'no-store','x-content-type-options':'nosniff'});res.end(JSON.stringify(obj));};
const routeError=(res,status,message)=>json(res,status,{ok:false,error:message});
function overlayReply(room, member) {
  if (!room.overlay) return {};
  return {overlay: {
    network: room.overlay.network,
    secret: room.overlay.secret,
    address: member.overlayAddress,
    hostAddress: '10.203.77.1',
    peer: 'udp://156.254.6.107:11010'
  }};
}

function cleanup(rooms,ipActions,tickets)
{
  const now=Date.now();
  for(const [id,r] of rooms)
  {
    if(now-r.hostSeen>(r.phase==='preparing'?90_000:HOST_TTL))
    {
      for(const member of r.members.values())disablePunch(tickets,member);
      r.closed=true;rooms.delete(id);
      continue;
    }
    for(const [memberId,m] of r.members)
      if(memberId!==r.hostId&&now-m.seen>GRACE)
      {
        disablePunch(tickets,m);
        r.members.delete(memberId);
      }
  }
  for(const [ip,b] of ipActions)if(now-b.seen>120_000)ipActions.delete(ip);
}
function allow(ipActions,ip)
{
  const now=Date.now(),b=ipActions.get(ip)||{tokens:25,seen:now};
  b.tokens=Math.min(25,b.tokens+(now-b.seen)*.004);b.seen=now;
  ipActions.set(ip,b);
  if(b.tokens<1)return false;b.tokens--;return true;
}
function payload(req,limit=4096)
{
  return new Promise((resolve,reject)=>{
    let buf='',size=0;
    req.on('data',chunk=>{size+=chunk.length;if(size>limit){reject(new Error('payload too large'));req.destroy();return;}buf+=chunk;});
    req.on('end',()=>{try{resolve(JSON.parse(buf||'{}'));}catch{reject(new Error('invalid JSON'));}});
    req.on('error',reject);
  });
}
function memberFor(room,b)
{
  for(const m of room.members.values())if(safeEqual(m.token,b.token))return m;
  return null;
}
const normalizeIp=value=>String(value||'').replace(/^::ffff:/i,'');
export function createCoordinator({
  port=Number(process.env.PORT||3001),
  host=process.env.SALTLINE_BIND||'0.0.0.0',
  loopbackProxy=process.env.SALTLINE_LOOPBACK_PROXY==='1',
  basePath=process.env.SALTLINE_BASE_PATH||'',
  punchPort=process.env.SALTLINE_PUNCH_PORT ? Number(process.env.SALTLINE_PUNCH_PORT) : null,
  relayEnabled=process.env.SALTLINE_UDP_RELAY==='1',
  easyTierEnabled=process.env.SALTLINE_EASYTIER==='1',
  adminToken=process.env.SALTLINE_ADMIN_TOKEN||'',
  aiConfigPath=process.env.SALTLINE_AI_CONFIG,
  aiFetch=fetch
}={})
{
  if(basePath!=='' && basePath!=='/gameapi')throw new Error('Invalid lobby base path');
  if(punchPort!==null && (!Number.isInteger(punchPort)||punchPort<0||punchPort>65535))
    throw new Error('Invalid UDP rendezvous port');
  const rooms=new Map(), ipActions=new Map(), tickets=new Map();
  const brain=new BrainService({configPath:aiConfigPath,fetcher:aiFetch});
  const punch=punchPort===null ? null : startPunchServer(punchPort,tickets,relayEnabled);
  const server=createServer(async(req,res)=>{
    let url;
    try{url=new URL(req.url,'http://localhost');}catch{return routeError(res,400,'bad URL');}
    if(!url.pathname.startsWith(basePath+'/'))return routeError(res,404,'not found');
    const path=url.pathname.slice(basePath.length);
    if(req.method==='GET' && path==='/client-config.json')
    {
      try
      {
        const config=JSON.parse(await readFile(new URL('./client-config.json',import.meta.url),'utf8'));
        const {schema,udpHandshakeSeconds,transportTimeoutSeconds}=config;
        if(schema===1 && Number.isInteger(udpHandshakeSeconds) && udpHandshakeSeconds>=4 && udpHandshakeSeconds<=16 &&
          Number.isInteger(transportTimeoutSeconds) && transportTimeoutSeconds>=4 && transportTimeoutSeconds<=12)
          return json(res,200,{schema,udpHandshakeSeconds,transportTimeoutSeconds});
      }
      catch {}
      return routeError(res,503,'client configuration unavailable');
    }
    if(req.method==='GET'&&path==='/admin')
    {
      res.writeHead(200,{'content-type':'text/html; charset=utf-8','cache-control':'no-store','x-content-type-options':'nosniff'});
      res.end(await readFile(new URL('./admin.html',import.meta.url),'utf8'));return;
    }
    if(req.method==='GET'&&path==='/healthz')
    {
      const result={ok:true,service:'lobby-only',rooms:rooms.size};
      if(easyTierEnabled)result.integratedNetworking=true;
      if(punch) {
        result.punchPort=activePunchPort(punch);
        if(relayEnabled && result.punchPort)result.relayAvailable=true;
      }
      return json(res,200,result);
    }
    let ip=normalizeIp(req.socket.remoteAddress);
    if(loopbackProxy)
    {
      if(ip!=='127.0.0.1'&&ip!=='::1')return routeError(res,403,'proxy required');
      const forwarded=req.headers['x-saltline-client-ip'];
      if(typeof forwarded!=='string'||!isIP(forwarded))return routeError(res,400,'invalid proxy address');
      ip=normalizeIp(forwarded);
    }
    if(!allow(ipActions,ip))return routeError(res,429,'rate limited');
    if(req.method==='GET'&&path==='/v1/rooms')
    {
      const includeUnavailable=url.searchParams.get('view')==='all';
      const published=[...rooms.values()].filter(r=>r.listed && r.phase!=='preparing' &&
        (includeUnavailable || (r.protocol===0 && r.phase==='lobby' && r.members.size<r.capacity)));
      return json(res,200,{ok:true,rooms:published.map(r=>{
        const hostName=r.members.get(r.hostId).name;
        const result={code:r.code,map:r.map,players:r.members.size+(r.bots?.length||0),capacity:r.capacity,phase:r.phase,
          hostName,full:r.members.size+(r.bots?.length||0)>=r.capacity};
        if(r.protocol>0)result.protocol=r.protocol;
        if(r.confirmRoster)
        {
          result.roster=[...r.members.values()].filter(m=>m.confirmed)
            .map(m=>({name:m.name,host:m.id===r.hostId})).concat((r.bots||[]).map(m=>({name:m.name,host:false})));
          result.players=result.roster.length;
        }
        return result;
      })});
    }
    if(req.method!=='POST')return routeError(res,404,'not found');
    let b;
    try{b=await payload(req,path==='/v1/brain/voice'?300000:path==='/v1/access/presence'?65536:8192);}catch{return routeError(res,400,'invalid payload');}
    if(b===null || typeof b!=='object' || Array.isArray(b))return routeError(res,400,'invalid payload');
    if(await accessRoute({path,body:b,req,res,rooms,adminToken,json,brain}))return;
    if(path==='/v1/rooms')
    {
      if(!capacityValid(b.capacity)||!validMap(b.map))return routeError(res,400,'capacity 2-8 and map required');
      if(!Number.isInteger(b.port)||b.port<1||b.port>65535)return routeError(res,400,'invalid UDP port');
      if(rooms.size>=MAX_ROOMS)return routeError(res,503,'rooms full');
      let id=code();while(rooms.has(id))id=code();
      const hostMember={id:randomUUID(),name:cleanName(b.name),token:token(),seen:Date.now(),confirmed:true};
      const r={code:id,capacity:b.capacity,map:b.map,hostId:hostMember.id,hostSeen:Date.now(),
        endpointIp:ip,port:b.port,protocol:protocolVersion(b.protocol),probePort:0,listed:b.listed!==false,phase:'lobby',confirmRoster:b.confirmRoster===true,members:new Map([[hostMember.id,hostMember]])};
      if(r.protocol===8) {
        if(!easyTierEnabled)return routeError(res,503,'integrated networking unavailable');
        r.overlay={network:'saltline-'+randomBytes(16).toString('hex'),secret:randomBytes(32).toString('hex')};
        hostMember.overlayAddress='10.203.77.1';
        r.phase='preparing';
      }
      if(punch && r.protocol===7) {
        r.relayAvailable=relayEnabled && b.relayCapable===true;
        enablePunch(tickets,r,hostMember);
      }
      rooms.set(id,r);
      return json(res,201,{ok:true,code:id,token:hostMember.token,map:r.map,capacity:r.capacity,hostIp:ip,port:r.port,...punchReply(hostMember,punch),...overlayReply(r,hostMember)});
    }
    const found=path.match(/^\/v1\/rooms\/([A-Z2-9]{5})\/(join|resume|heartbeat|leave|start|approve|probe)$/);
    if(!found)return routeError(res,404,'not found');
    const r=rooms.get(found[1]),act=found[2];
    if(!r)return routeError(res,404,'room missing');
    if(act==='probe')
    {
      if(!r.listed || r.probePort===0 || r.phase!=='lobby' || protocolVersion(b.protocol)!==r.protocol)
        return routeError(res,404,'probe unavailable');
      const host=r.members.get(r.hostId);
      const data=randomBytes(32);
      data.writeUInt32BE(Math.floor(Date.now()/1000)+16,12);
      const mac=createHmac('sha256',host.token).update(data.subarray(0,16)).digest();
      mac.copy(data,16,0,16);
      return json(res,200,{ok:true,hostIp:r.endpointIp,port:r.probePort,challenge:data.toString('base64')});
    }
    if(act==='join')
    {
      if(protocolVersion(b.protocol)!==r.protocol)return routeError(res,409,'incompatible version');
      if(r.phase==='preparing')return routeError(res,409,'room preparing');
      if(r.phase!=='lobby' && r.phase!=='live')return routeError(res,409,'room unavailable');
      if(r.members.size+(r.bots?.length||0)>=r.capacity)return routeError(res,409,'room full');
      const m={id:randomUUID(),name:cleanName(b.name),token:token(),seen:Date.now()};
      if(r.overlay) {
        const assigned=new Set([...r.members.values()].map(member=>member.overlayAddress));
        let last=2;
        while(assigned.has('10.203.77.'+last))last++;
        m.overlayAddress='10.203.77.'+last;
      }
      if(r.members.get(r.hostId).punchTicket)enablePunch(tickets,r,m);
      r.members.set(m.id,m);
      return json(res,200,{ok:true,code:r.code,token:m.token,map:r.map,hostIp:r.endpointIp,port:r.port,capacity:r.capacity,players:r.members.size,...punchReply(m,punch),...overlayReply(r,m)});
    }
    const m=memberFor(r,b);
    if(!m)return routeError(res,403,'invalid member token');
    if(act==='approve')
    {
      if(m.id!==r.hostId)return routeError(res,403,'host only');
      const guest=memberFor(r,{token:b.member});
      if(!guest || guest.id===r.hostId)return routeError(res,403,'invalid member');
      if(Date.now()-guest.seen>GRACE)return routeError(res,403,'join window expired');
      return json(res,200,{ok:true});
    }
    if(act==='resume')
    {
      if(Date.now()-m.seen>GRACE&&m.id!==r.hostId)return routeError(res,403,'resume window expired');
      m.seen=Date.now();
      if(m!==r.members.get(r.hostId) && m.punchTicket)enablePunch(tickets,r,m);
      return json(res,200,{ok:true,code:r.code,token:m.token,map:r.map,hostIp:r.endpointIp,port:r.port,phase:r.phase,...punchReply(m,punch),...overlayReply(r,m)});
    }
    if(act==='heartbeat')
    {
      m.seen=Date.now();
      if(m.id===r.hostId)
      {
        r.hostSeen=m.seen;
        if(Array.isArray(b.bots)) {
          const ids=new Set();
          r.bots=b.bots.slice(0,Math.max(0,r.capacity-r.members.size)).filter(bot=>
            bot && typeof bot.id==='string' && /^\d{1,10}$/.test(bot.id) && !ids.has(bot.id) && ids.add(bot.id))
            .map(bot=>({id:bot.id,name:cleanName(bot.name)}));
        }
        if(r.protocol===8 && r.phase==='preparing' && b.ready===true)r.phase='lobby';
        if(Number.isInteger(b.probePort) && b.probePort===r.port+1 && b.probePort<=65535)
          r.probePort=b.probePort;
        if(r.confirmRoster && Array.isArray(b.connected) && b.connected.length<=r.capacity)
          for(const member of r.members.values())
            member.confirmed=member.id===r.hostId || b.connected.some(value=>safeEqual(member.token,value));
      }
      return json(res,200,{ok:true,players:(r.confirmRoster?[...r.members.values()].filter(member=>member.confirmed).length:r.members.size)+(r.bots?.length||0),phase:r.phase});
    }
    if(act==='leave')
    {
      if(m.id===r.hostId)
      {
        for(const member of r.members.values())disablePunch(tickets,member);
        r.closed=true;rooms.delete(r.code);
      }
      else
      {
        disablePunch(tickets,m);
        r.members.delete(m.id);
      }
      return json(res,200,{ok:true});
    }
    if(act==='start')
    {
      if(m.id!==r.hostId)return routeError(res,403,'host only');
      r.phase='live';return json(res,200,{ok:true,phase:r.phase});
    }
  });
  server.listen(port,host);
  const sweep=setInterval(()=>cleanup(rooms,ipActions,tickets),5000);sweep.unref();
  server.punch=punch;
  server.on('close',()=>{
    clearInterval(sweep);
    if(!punch)return;
    try{punch.close();}
    catch(error){if(error.code!=='ERR_SOCKET_DGRAM_NOT_RUNNING')throw error;}
  });
  return server;
}
if(process.argv[1]&&import.meta.url===new URL('file://'+process.argv[1]).href)
  createCoordinator();
