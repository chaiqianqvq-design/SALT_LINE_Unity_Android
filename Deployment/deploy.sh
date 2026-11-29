#!/bin/sh
set -eu
cd "$(dirname "$0")"

usage() {
    printf '%s\n' '用法：sh deploy.sh [start|proxy|check|status|logs|stop]'
}
action=${1:-start}
case "$action" in
    start|proxy|check|status|logs|stop) ;;
    --help|-h) usage; exit 0 ;;
    *) usage; exit 2 ;;
esac
if [ "$#" -gt 1 ]; then usage; exit 2; fi
if ! docker compose version >/dev/null 2>&1; then
    printf '%s\n' '需要 Docker Engine 和 Docker Compose v2。' >&2
    exit 1
fi

check_https() {
    docker compose exec -T coordinator node --input-type=module - <<'NODE'
const url = 'https://156.254.6.107/gameapi';
for (let attempt = 0; attempt < 12; attempt++) {
    try {
        const response = await fetch(url + '/healthz', {
            redirect: 'error', signal: AbortSignal.timeout(4000),
        });
        const health = await response.json();
        if (!response.ok || health.service !== 'lobby-only' || health.punchPort !== 17877 || health.integratedNetworking !== true)
            throw new Error('HTTPS response does not announce UDP 17877');
        console.log('大厅地址 ' + url);
        process.exit(0);
    } catch (error) {
        if (attempt === 11) {
            console.error('HTTPS 验证失败：' + (error.cause?.code ?? error.message));
            process.exit(1);
        }
        await new Promise(resolve => setTimeout(resolve, 2500));
    }
}
NODE
}

case "$action" in
    start)
        docker compose --profile standalone config --quiet
        docker compose --profile standalone pull
        docker compose --profile standalone run --rm --no-deps https caddy adapt --config /etc/caddy/Caddyfile --adapter caddyfile >/dev/null
        docker compose --profile standalone up -d --wait --wait-timeout 60
        python3 check_network.py
        check_https
        ;;
    proxy)
        docker compose config --quiet
        command -v python3 >/dev/null 2>&1 || { echo '需要 Python 3 验证组网端口。' >&2; exit 1; }
        docker compose pull room-network room-stun coordinator
        docker compose up -d --wait --wait-timeout 90 room-network room-stun
        python3 check_network.py
        docker compose up -d --wait --wait-timeout 60 coordinator
        printf '%s\n' '本机大厅已启动。合入 baota-gameapi.conf 后运行 sh deploy.sh check。'
        ;;
    check) check_https ;;
    status) docker compose --profile standalone ps ;;
    logs) docker compose --profile standalone logs --tail 80 ;;
    stop) docker compose --profile standalone stop ;;
esac
