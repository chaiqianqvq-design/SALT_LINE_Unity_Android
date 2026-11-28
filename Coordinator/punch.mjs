import {createHash, createHmac, randomBytes, timingSafeEqual} from 'node:crypto';
import {createSocket} from 'node:dgram';

const ipv4 = address => Buffer.from(address.split('.').map(Number));
const sign = (key, data) => createHmac('sha256', key).update(data).digest().subarray(0, 16);
const ticketId = ticket => createHash('sha256').update(ticket).digest().subarray(0, 16);
const fresh = (member, now) => member.punchEndpoint && now - member.punchSeen < 9000;

export function startPunchServer(port, tickets) {
  const socket = createSocket('udp4');
  const secret = randomBytes(32);
  const cookie = (ticket, client) => sign(secret, Buffer.concat([ticket, Buffer.from(client.address + ':' + client.port)]));
  socket.on('error', error => console.error('UDP rendezvous:', error.message));
  function send(member, message) {
    socket.send(Buffer.concat([message, sign(member.punchTicket, message)]),
      member.punchEndpoint.port, member.punchEndpoint.address, error => {
        if (error && error.code !== 'EBADF') console.error('UDP introduction:', error.code);
      });
  }
  function introduce(recipient, peer, key) {
    const body = Buffer.alloc(39);
    body[0] = 0x49;
    ipv4(peer.punchEndpoint.address).copy(body, 1);
    body.writeUInt16BE(peer.punchEndpoint.port, 5);
    randomBytes(16).copy(body, 7);
    const mask = sign(recipient.punchTicket, body.subarray(0, 23));
    for (let i = 0; i < key.length; i++) body[23 + i] = key[i] ^ mask[i];
    send(recipient, body);
  }
  socket.on('message', (packet, client) => {
    if ((packet.length !== 17 && packet.length !== 49) || packet[0] !== 0x52) return;
    const id = packet.subarray(1, 17);
    const proof = cookie(id, client);
    if (packet.length === 17) {
      // Prove the return path before the server contacts another player. This reply
      // is the same size as the request.
      socket.send(Buffer.concat([Buffer.from('C'), proof]), client.port, client.address, () => {});
      return;
    }
    if (!timingSafeEqual(proof, packet.subarray(17, 33))) {
      socket.send(Buffer.concat([Buffer.from('C'), proof]), client.port, client.address, () => {});
      return;
    }
    const now = Date.now();
    const entry = tickets.get(id.toString('hex'));
    if (!entry) return;
    const {room, member} = entry;
    if (!timingSafeEqual(sign(member.punchTicket, packet.subarray(0, 33)), packet.subarray(33))) return;
    const host = room.members.get(room.hostId);
    if (now - room.hostSeen >= 20000 || (member !== host && now - member.seen > 45000)) return;
    if (now - (member.punchSeen ?? 0) < 350) return;
    member.punchEndpoint = client;
    member.punchSeen = now;
    send(member, Buffer.from('W'));
    if (member !== host && fresh(host, now)) {
      introduce(host, member, member.punchKey);
      introduce(member, host, member.punchKey);
    }
  });
  socket.bind(port);
  return socket;
}

export function disablePunch(tickets, member) {
  if (member.punchId) tickets.delete(member.punchId);
}

export function enablePunch(tickets, room, member) {
  disablePunch(tickets, member);
  member.punchTicket = randomBytes(16);
  member.punchId = ticketId(member.punchTicket).toString('hex');
  member.punchEndpoint = null;
  member.punchSeen = 0;
  if (member.id !== room.hostId) member.punchKey = randomBytes(16);
  tickets.set(member.punchId, {room, member});
}

export function activePunchPort(socket) {
  try { return socket?.address().port ?? 0; }
  catch { return 0; }
}

export function punchReply(member, socket) {
  const punchPort = activePunchPort(socket);
  return member.punchTicket && punchPort
    ? {punchTicket: member.punchTicket.toString('hex'), punchPort}
    : {};
}
