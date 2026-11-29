"""Real core processes on loopback. This does not test Android VPN or Internet NAT."""
import argparse
import json
from pathlib import Path
import secrets
import socket
import subprocess
import tempfile
import time


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--bin-dir', required=True, type=Path)
    args = parser.parse_args()
    core, cli = (args.bin_dir / name for name in ('easytier-core', 'easytier-cli'))
    processes = []
    with tempfile.TemporaryDirectory(prefix='saltline-network-test-') as folder:
        folder = Path(folder)
        network, key = 'saltline-' + secrets.token_hex(16), secrets.token_hex(32)

        def start(name, rpc, address, identity, secret, server=False):
            config = {
                'instance_name': name, 'hostname': name,
                'listeners': ['udp://127.0.0.1:18600'] if server else
                    ['udp://127.0.0.1:' + str(rpc + 100)],
                'stun_servers': [], 'tcp_stun_servers': [], 'stun_servers_v6': [],
                'network_identity': {'network_name': identity, 'network_secret': secret},
                'flags': {'no_tun': True, 'bind_device': False, 'enable_ipv6': False,
                          'enable_encryption': True, 'disable_upnp': True,
                          'relay_network_whitelist': 'saltline-*' if server else '',
                          'disable_relay_data': not server},
            }
            if address:
                config['ipv4'] = address + '/24'
                config['peer'] = [{'uri': 'udp://127.0.0.1:18600'}]
            if name == 'guest':
                config['port_forward'] = [{'bind_addr': '127.0.0.1:19500',
                    'dst_addr': '10.203.77.1:19501', 'proto': 'udp'}]
            lines = []
            for field, value in config.items():
                if isinstance(value, dict):
                    lines.append('[' + field + ']')
                    lines.extend(k + '=' + json.dumps(v) for k, v in value.items())
                elif field in ('peer', 'port_forward'):
                    for item in value:
                        lines.append('[[' + field + ']]')
                        lines.extend(k + '=' + json.dumps(v) for k, v in item.items())
                else:
                    lines.insert(0, field + '=' + json.dumps(value))
            path = folder / (name + '.toml')
            path.write_text('\n'.join(lines), encoding='utf-8')
            path.chmod(0o600)
            processes.append(subprocess.Popen([str(core), '-c', str(path), '--rpc-portal',
                '127.0.0.1:' + str(rpc)], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                env={'RUST_LOG': 'warn'}))

        def command(port, *commands):
            return subprocess.run([str(cli), '-p', '127.0.0.1:' + str(port), '-o', 'json',
                *commands], capture_output=True, text=True, timeout=3)

        def routes(port):
            response = command(port, 'route')
            return json.loads(response.stdout) if response.returncode == 0 else []

        def round_trip():
            payload = secrets.token_bytes(64)
            with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as echo, \
                    socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sender:
                echo.bind(('127.0.0.1', 19501))
                echo.settimeout(4)
                sender.settimeout(4)
                sender.sendto(payload, ('127.0.0.1', 19500))
                received, source = echo.recvfrom(4096)
                assert received == payload, 'payload changed before reaching host'
                echo.sendto(received, source)
                assert sender.recvfrom(4096)[0] == payload, 'reply did not reach guest'

        try:
            start('rendezvous', 18500, None, 'saltline-rendezvous', '', True)
            start('host', 18501, '10.203.77.1', network, key)
            start('guest', 18502, '10.203.77.2', network, key)
            start('other-room', 18503, '10.203.77.9', 'saltline-' + secrets.token_hex(16),
                secrets.token_hex(32))
            deadline = time.monotonic() + 15
            while time.monotonic() < deadline:
                if any(p.poll() is not None for p in processes):
                    raise RuntimeError('core exited before test completed')
                host, guest, other = (routes(port) for port in (18501, 18502, 18503))
                names = [{r['hostname'] for r in rows} for rows in (host, guest, other)]
                if 'guest' in names[0] and 'host' in names[1] and 'other-room' in names[2]:
                    assert 'other-room' not in names[0] | names[1]
                    assert not {'host', 'guest'} & names[2]
                    break
                time.sleep(.3)
            else:
                raise RuntimeError('room discovery did not complete')
            round_trip()
            print('PASS: rendezvous discovery, room isolation and encrypted UDP payload/reply via shared node')
            # Production intentionally filters loopback from automatic P2P candidates.
            # An explicit local connector tests direct transport without pretending to test NAT.
            assert command(18501, 'connector', 'add', 'udp://127.0.0.1:18602').returncode == 0
            deadline = time.monotonic() + 10
            while time.monotonic() < deadline:
                if any(r['hostname'] == 'guest' and r['path_len'] == 1
                       and r['next_hop_hostname'] == 'DIRECT' for r in routes(18501)):
                    break
                time.sleep(.3)
            else:
                raise RuntimeError('explicit direct tunnel did not establish')
            round_trip()
            print('PASS: explicit encrypted direct tunnel and UDP payload/reply')
            print('NOT TESTED: automatic NAT traversal, Android TUN/consent and Internet latency')
        finally:
            for process in processes:
                process.terminate()
            for process in processes:
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()


if __name__ == '__main__':
    main()
