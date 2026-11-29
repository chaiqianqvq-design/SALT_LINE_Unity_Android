"""Local STUN deployment check. Public reachability still requires a remote client."""
import secrets
import socket
import struct


def check(kind, port):
    transaction = secrets.token_bytes(12)
    query = struct.pack('!HHI', 1, 0, 0x2112A442) + transaction
    with socket.socket(socket.AF_INET, kind) as sock:
        sock.settimeout(3)
        sock.connect(('127.0.0.1', port))
        sock.sendall(query)
        response = b''
        while len(response) < 20:
            chunk = sock.recv(4096)
            if not chunk:
                raise RuntimeError('STUN closed before returning a response')
            response += chunk
        if response[:2] != b'\x01\x01' or response[4:20] != query[4:20]:
            raise RuntimeError('STUN response was not a matching binding success')


if __name__ == '__main__':
    check(socket.SOCK_DGRAM, 3478)
    check(socket.SOCK_DGRAM, 3479)
    check(socket.SOCK_STREAM, 3478)
    print('STUN 本机 UDP 3478/3479、TCP 3478 响应正常；公网防火墙仍需放行。')
