#!/usr/bin/env python3
"""Attach the fixed SaltLine endpoint to an existing Baota HTTPS vhost."""
import http.client
import json
import os
from pathlib import Path
import re
import socket
import ssl
import stat
import subprocess
import sys
import tempfile
import time

IP = "156.254.6.107"
API = "/gameapi"
VHOST = Path("/www/server/panel/vhost/nginx")
NGINX = "/www/server/nginx/sbin/nginx"
BEGIN = "# BEGIN SALTLINE GAMEAPI"
END = "# END SALTLINE GAMEAPI"
SNIPPET = f"""
    {BEGIN}
    location ^~ {API}/ {{
        proxy_set_header X-Saltline-Client-IP $remote_addr;
        proxy_pass http://127.0.0.1:3001;
    }}
    {END}
"""
TOKENS = re.compile(r"""\s+|\#[^\n]*|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|[{};]|(?:\\.|\$\{[^}]*\}|[^\s{};#"'\\])+""")
FILE_HEADER = re.compile(r"^# configuration file (/.+):\s*$", re.MULTILINE)


def nginx_output(*args):
    result = subprocess.run([NGINX, *args], stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if result.returncode:
        raise RuntimeError("Nginx 配置检查或重载失败。请在宝塔中查看 Nginx 状态和错误日志。")
    return result.stdout.decode("utf-8", "surrogateescape")


def blocks(source):
    """Yield top-level server blocks with direct server_name and listen declarations."""
    depth = 0
    pending = []
    current = None
    for token in TOKENS.finditer(source):
        value = token.group()
        if value.isspace() or value.startswith("#"):
            continue
        if value == "{":
            if depth == 0 and pending == ["server"]:
                current = {"start": token.end(), "names": [], "listeners": []}
            depth += 1
            pending = []
        elif value == "}":
            if depth == 1 and current is not None:
                current["end"] = token.start()
                yield current
                current = None
            depth -= 1
            pending = []
        elif value == ";":
            if depth == 1 and current and pending:
                if pending[0] == "server_name":
                    current["names"].extend(pending[1:])
                if pending[0] == "listen":
                    current["listeners"].append(pending[1:])
            pending = []
        else:
            pending.append(value.strip("'\042"))


def target_from_config(dump):
    headers = list(FILE_HEADER.finditer(dump))
    matches = []
    for i, header in enumerate(headers):
        path = Path(header.group(1))
        if path.parent != VHOST or path.suffix != ".conf":
            continue
        if path.is_symlink():
            continue
        source = path.read_bytes().decode("utf-8", "surrogateescape")
        loaded = dump[header.end():headers[i + 1].start() if i + 1 < len(headers) else len(dump)]
        if source.strip() != loaded.strip():
            raise RuntimeError("宝塔站点配置在检查时发生变化，请重新运行。")
        for entry in blocks(source):
            tls = any(parts and parts[0] in {"443", "*:443", "0.0.0.0:443", IP + ":443"}
                      and "ssl" in parts[1:] for parts in entry["listeners"])
            if tls and IP in entry["names"]:
                matches.append((path, source, entry))
    if len(matches) != 1:
        raise RuntimeError(f"找不到唯一的宝塔 HTTPS 站点（server_name {IP}，listen 443 ssl）。")
    path, source, entry = matches[0]
    body = source[entry["start"]:entry["end"]]
    managed = body.count(BEGIN) == 1 and body.count(END) == 1 and SNIPPET.strip() in body
    config_without_managed = dump.replace(SNIPPET, "", 1) if managed else dump
    if re.search(r"\blocation\s+[^\r\n{]*gameapi", config_without_managed, flags=re.IGNORECASE):
        raise RuntimeError("Nginx 已有 /gameapi 配置。为避免覆盖，安装已停止。")
    return path, source, entry, managed


def request_tls(target, uri):
    context = ssl.create_default_context()
    with socket.create_connection((target, 443), timeout=3) as raw:
        with context.wrap_socket(raw, server_hostname=IP) as tls:
            tls.sendall(f"GET {uri} HTTP/1.1\r\nHost: {IP}\r\nConnection: close\r\n\r\n".encode("ascii"))
            response = http.client.HTTPResponse(tls)
            response.begin()
            return response.status, response.read(4096)


def tls_target():
    for host in ("127.0.0.1", IP):
        try:
            request_tls(host, "/")
            return host
        except (OSError, http.client.HTTPException):
            continue
    raise RuntimeError(f"443 没有向客户端提供覆盖 {IP} 的受信任 HTTPS 证书，未修改站点。")


def health(target):
    try:
        status, body = request_tls(target, API + "/healthz")
        payload = json.loads(body)
        return status == 200 and payload.get("service") == "lobby-only" and payload.get("punchPort") == 17877 and payload.get("integratedNetworking") is True
    except (OSError, http.client.HTTPException, ValueError, AttributeError):
        return False


def atomic_write(path, source, metadata):
    fd, scratch = tempfile.mkstemp(prefix=".saltline-", suffix=".tmp", dir=str(path.parent))
    try:
        with os.fdopen(fd, "wb") as file:
            os.fchown(file.fileno(), metadata.st_uid, metadata.st_gid)
            os.fchmod(file.fileno(), stat.S_IMODE(metadata.st_mode))
            file.write(source.encode("utf-8", "surrogateescape"))
            file.flush()
            os.fsync(file.fileno())
        os.replace(scratch, path)
    finally:
        if os.path.exists(scratch):
            os.unlink(scratch)


def main():
    if not Path(NGINX).is_file():
        raise RuntimeError("未找到宝塔 Nginx。")
    path, source, entry, managed = target_from_config(nginx_output("-T"))
    target = tls_target()
    subprocess.run(["sh", "deploy.sh", "proxy"], check=True)
    if not managed:
        if path.read_bytes() != source.encode("utf-8", "surrogateescape"):
            raise RuntimeError("站点配置发生变化，未写入。请重新运行。")
        backup_folder = Path("/var/backups/saltline")
        backup_folder.mkdir(mode=0o700, parents=True, exist_ok=True)
        backup = backup_folder / f"{time.time_ns()}-{path.name}"
        with os.fdopen(os.open(backup, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), "wb") as file:
            file.write(source.encode("utf-8", "surrogateescape"))
        metadata = path.stat()
        changed = source[:entry["end"]] + SNIPPET + source[entry["end"]:]
        atomic_write(path, changed, metadata)
        reloaded = False
        try:
            nginx_output("-t")
            nginx_output("-s", "reload")
            reloaded = True
            for _ in range(8):
                if health(target):
                    break
                time.sleep(1)
            else:
                raise RuntimeError("HTTPS 大厅健康检查未通过。")
        except (Exception, KeyboardInterrupt):
            atomic_write(path, source, metadata)
            if reloaded:
                nginx_output("-t")
                nginx_output("-s", "reload")
            raise RuntimeError(f"接入未通过，已恢复原配置。备份：{backup}")
    elif not health(target):
        raise RuntimeError("此前配置的大厅路径未通过 HTTPS 健康检查。")
    print(f"大厅已启动，本机 HTTPS 检查通过：https://{IP}{API}/healthz")


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, subprocess.CalledProcessError) as error:
        print(error, file=sys.stderr)
        sys.exit(1)
