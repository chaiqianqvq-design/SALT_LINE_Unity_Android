import {timingSafeEqual,randomUUID} from 'node:crypto';
export const panelNames=['overlay','aim','tracking','flight','character','weapon','players','training','vehicles'];
const same=(a,b)=>typeof a==='string'&&typeof b==='string'&&Buffer.byteLength(a)===Buffer.byteLength(b)&&timingSafeEqual(Buffer.from(a),Buffer.from(b));
export async function accessRoute({path,body,req,res,rooms,adminToken,json,brain}) {
  const admin=path.startsWith('/v1/admin/');
  if(!admin&&!path.startsWith('/v1/access/')&&!path.startsWith('/v1/brain/'))return false;
  const fail=(status,error)=>json(res,status,{ok:false,error});
  if(admin) {
    if(!adminToken||!same(req.headers.authorization,'Bearer '+adminToken)){fail(403,'admin authentication required');return true;}
    if(path.startsWith('/v1/admin/ai/')) {
      try {
        const action=path.slice('/v1/admin/ai/'.length);let reply;
        if(action==='config')reply=body.save?await brain.save(body):await brain.getConfig();
        else if(action==='models')reply=await brain.models(body);
        else if(action==='test')reply=await brain.test();
        else {
          const room=rooms.get(body.room);if(!room)throw Object.assign(new Error('room missing'),{status:404});
          if(action==='status')reply=brain.status(room);
          else if(action==='command')reply=await brain.command(room,null,body);
          else throw Object.assign(new Error('not found'),{status:404});
        }
        json(res,200,{ok:true,...reply});
      } catch(error){fail(error.status||502,error.status?error.message:'小冉服务暂时不可用');}
      return true;
    }
    if(path==='/v1/admin/rooms') {
      json(res,200,{ok:true,rooms:[...rooms.values()].map(r=>({code:r.code,map:r.map,members:[...r.members.values()].map(m=>({id:m.id,name:m.name,panels:m.access?.panels||[]}))}))});return true;
    }
    if(path!=='/v1/admin/grant'){fail(404,'not found');return true;}
    const room=rooms.get(body.room),member=room?.members.get(body.member);
    if(!member){fail(404,'member missing');return true;}
    if(!Array.isArray(body.panels)||body.panels.some(p=>!panelNames.includes(p))){fail(400,'invalid panels');return true;}
    member.access={panels:[...new Set(body.panels)],notice:randomUUID()};
    json(res,200,{ok:true,panels:member.access.panels});return true;
  }
  const room=rooms.get(body.room);
  const member=room&&[...room.members.values()].find(m=>same(m.token,body.roomToken));
  if(!member){fail(403,'invalid member token');return true;}
  if(path.startsWith('/v1/brain/')) {
    try {
      await brain.ready;
      if(member.id===room.hostId&&body.brainState)brain.sync(room,body,same);
      let speaker=member;
      if(body.speaker) {
        const player=room.brain?.state?.players.find(p=>p.id===body.speaker&&!p.bot);
        if(!player || (member.id!==room.hostId && player.member!==member.id))throw Object.assign(new Error('invalid speaker'),{status:403});
        speaker=room.members.get(player.member);
        if(!speaker)throw Object.assign(new Error('speaker has left'),{status:403});
      }
      let reply;
      if(path==='/v1/brain/command')reply=await brain.command(room,speaker,body);
      else if(path==='/v1/brain/voice')reply=await brain.voice(room,speaker,body);
      else throw Object.assign(new Error('not found'),{status:404});
      json(res,200,reply);
    } catch(error){fail(error.status||502,error.status?error.message:'小冉服务暂时不可用');}
    return true;
  }
  const snapshot=m=>{
    const panels=m?.access?.panels||[];
    return {panels,level:panels.length?((panels.includes('players')||panels.includes('vehicles'))?2:1):0,canAddBot:panels.includes('training'),notice:m?.access?.notice||''};
  };
  if(!['/v1/access/status','/v1/access/presence','/v1/access/test-bot'].includes(path)){fail(400,'use the administration panel to assign features');return true;}
  if(path==='/v1/access/test-bot'&&!snapshot(member).canAddBot){fail(403,'training panel required');return true;}
  const reply={ok:true,...snapshot(member),netStats:false,forceStats:false};
  if(member.id===room.hostId&&Array.isArray(body.classicMembers)&&body.classicMembers.length<=room.capacity)
    reply.classicRoster=body.classicMembers.map(token=>snapshot([...room.members.values()].find(m=>same(m.token,token))));
  if(member.id===room.hostId&&path==='/v1/access/presence') {
    await brain.ready;
    Object.assign(reply,brain.sync(room,body,same));
  }
  json(res,200,reply);return true;
}
