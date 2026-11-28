import {createHash, createHmac, randomBytes, timingSafeEqual} from 'node:crypto';
import {createSocket} from 'node:dgram';

const ipv4 = address => Buffer.from(address.split('.').map(Number));
const sign = (key, data) => createHmac('sha256', key).update(data).digest().subarray(0, 16);
const ticketId = ticket => createHash('sha256').update(ticket).digest().subarray(0, 16);
const fresh = (member, now) => member.punchEndpoint && now - member.punchSeen < 9000;
const peerId = key => createHash('sha256').update(key).digest('hex').slice(0, 16);
const relayFlag = 0x40, hostFlag = 0x80, overhead = 29, maxPayload = 1500;
const relayBurst = 512 * 1024;

export function startPunchServer(port, tickets, relayEnabled = false) {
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
  function forward(packet, client) {
    const kind = packet[0] & ~(relayFlag | hostFlag);
    if (kind < 1 || kind > 3 || (kind === 3 ? packet.length <= overhead : packet.length !== overhead))
      return;
    const entry = tickets.get('relay:' + packet.toString('hex', 1, 9));
    if (!entry) return;
    const {room, member: guest} = entry;
    const now = Date.now();
    const host = room.members.get(room.hostId);
    if (!host || now - room.hostSeen >= 20000 || now - guest.seen > 45000 ||
        !fresh(host, now) || !fresh(guest, now)) return;
    const fromHost = (packet[0] & hostFlag) !== 0;
    const sender = fromHost ? host : guest;
    if (client.address !== sender.punchEndpoint.address || client.port !== sender.punchEndpoint.port) return;
    const tagAt = packet.length - 16;
    if (!timingSafeEqual(sign(guest.punchKey, packet.subarray(0, tagAt)), packet.subarray(tagAt))) return;
    if (fromHost && !guest.relayRequested) return;
    const credit = Math.min(relayBurst, (sender.relayCredit ?? relayBurst) +
      Math.max(0, now - (sender.relayCreditAt ?? now)) * relayBurst / 1000);
    if (credit < packet.length) return;
    sender.relayCredit = credit - packet.length;
    sender.relayCreditAt = now;
    if (!fromHost && kind === 1) guest.relayRequested = true;
    if (!guest.relayRequested) return;
    const destination = (fromHost ? guest : host).punchEndpoint;
    socket.send(packet, destination.port, destination.address, () => {});
  }
  socket.on('message', (packet, client) => {
    if (relayEnabled && packet.length >= overhead && packet.length <= overhead + maxPayload &&
        (packet[0] & relayFlag) !== 0 && packet[0] !== 0x52) {
      forward(packet, client);
      return;
    }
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
  if (member.relayId) tickets.delete(member.relayId);
}

export function enablePunch(tickets, room, member) {
  disablePunch(tickets, member);
  member.punchTicket = randomBytes(16);
  member.punchId = ticketId(member.punchTicket).toString('hex');
  member.punchEndpoint = null;
  member.punchSeen = 0;
  member.punchRelayAvailable = room.relayAvailable === true;
  const entry = {room, member};
  if (member.id !== room.hostId) {
    member.punchKey = randomBytes(16);
    if (room.relayAvailable) {
      member.relayRequested = false;
      member.relayId = 'relay:' + peerId(member.punchKey);
      tickets.set(member.relayId, entry);
    }
  }
  tickets.set(member.punchId, entry);
}

export function activePunchPort(socket) {
  try { return socket?.address().port ?? 0; }
  catch { return 0; }
}

export function punchReply(member, socket) {
  const punchPort = activePunchPort(socket);
  return member.punchTicket && punchPort
    ? {punchTicket: member.punchTicket.toString('hex'), punchPort, relayAvailable: member.punchRelayAvailable}
    : {};
}
