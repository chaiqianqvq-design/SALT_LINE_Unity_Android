#!/bin/sh
set -eu
cd "$(dirname "$0")"
if [ "$(id -u)" -ne 0 ]; then
    printf '%s\n' '请在宝塔的 root 终端运行 sh baota.sh。' >&2
    exit 1
fi
if ! command -v python3 >/dev/null 2>&1; then
    printf '%s\n' '服务器需要 Python 3。' >&2
    exit 1
fi
exec python3 baota_install.py
