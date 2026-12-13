#!/usr/bin/env python3
"""
tunnel client - 跑在内网机器上

连接公网中转站的 WebSocket，注册一个子域名，然后把公网转来的 HTTP 请求
转发给本机（或内网其它机器）的 HTTP 服务，并把响应原路送回。

用法：
  python client.py --server wss://tunnel.example.com/_tunnel/ws \
                   --name myapp --local http://127.0.0.1:8080

依赖：aiohttp>=3.9
"""

from __future__ import annotations

import argparse
import asyncio
import base64
import json
import logging
import os
import signal
import sys
from typing import Any

import aiohttp
from aiohttp import ClientSession, WSMsgType, ClientWebSocketResponse
from multidict import CIMultiDict

STRIP_REQ = {
    "host", "connection", "keep-alive", "proxy-authenticate", "proxy-authorization",
    "te", "trailer", "transfer-encoding", "upgrade", "content-length",
}
STRIP_RESP = {
    "connection", "keep-alive", "proxy-authenticate", "proxy-authorization",
    "te", "trailer", "transfer-encoding", "upgrade", "content-length",
}

logging.basicConfig(
    level=os.getenv("TUNNEL_LOG_LEVEL", "INFO").upper(),
    format="%(asctime)s %(levelname)s %(message)s",
)
log = logging.getLogger("tunnel.client")

stop_event = asyncio.Event()


class FatalRegistration(Exception):
    """注册被永久拒绝（保留名 / 鉴权失败），没必要重连"""


def b64(data: bytes) -> str:
    return base64.b64encode(data).decode("ascii")


def unb64(data: str | None) -> bytes:
    return base64.b64decode(data) if data else b""


def local_origin(url: str) -> str:
    return url.rstrip("/")


def rewrite_location(loc: str, origin: str, public: str) -> str:
    """把本地服务的绝对跳转地址改写成公网穿透地址"""
    if not loc:
        return loc
    if loc.startswith(origin + "/"):
        return public + loc[len(origin):]
    if loc == origin:
        return public + "/"
    return loc


async def send(ws: ClientWebSocketResponse, lock: asyncio.Lock, obj: dict[str, Any]) -> None:
    async with lock:
        await ws.send_json(obj)


async def handle_request(
    session: ClientSession,
    ws: ClientWebSocketResponse,
    lock: asyncio.Lock,
    target: str,
    public: str,
    data: dict[str, Any],
) -> None:
    rid = data.get("id")
    if not rid:
        return
    origin = local_origin(target)
    try:
        body = unb64(data.get("b"))
        headers = CIMultiDict()
        for k, v in data.get("h") or []:
            if k.lower() not in STRIP_REQ:
                headers.add(str(k), str(v))

        original_host = data.get("host", "")
        xff = data.get("ip") or ""
        old_xff = headers.get("X-Forwarded-For", "")
        headers["X-Forwarded-For"] = ", ".join(x for x in (old_xff, xff) if x)
        headers["X-Forwarded-Host"] = original_host
        headers["X-Forwarded-Proto"] = "https"

        url = origin + str(data.get("p", "/"))
        timeout = aiohttp.ClientTimeout(total=120)
        async with session.request(
            data.get("m", "GET"), url,
            headers=headers,
            data=body,
            allow_redirects=False,
            timeout=timeout,
        ) as resp:
            resp_body = await resp.read()
            resp_headers = CIMultiDict()
            for k, v in resp.headers.items():
                lk = k.lower()
                if lk in STRIP_RESP:
                    continue
                if lk == "location":
                    v = rewrite_location(v, origin, public)
                resp_headers.add(k, v)

            await send(ws, lock, {
                "v": 1, "t": "resp", "id": rid,
                "s": resp.status,
                "h": [[k, v] for k, v in resp_headers.items()],
                "b": b64(resp_body),
            })
        log.debug("%s %s -> %s", data.get("m"), data.get("p"), resp.status)
    except asyncio.CancelledError:
        raise
    except Exception as exc:
        log.warning("forward %s failed: %s", data.get("p"), exc)
        try:
            err = json.dumps({"error": str(exc)}, ensure_ascii=False).encode()
            await send(ws, lock, {
                "v": 1, "t": "resp", "id": rid,
                "s": 502,
                "h": [["Content-Type", "application/json; charset=utf-8"]],
                "b": b64(err),
            })
        except Exception:
            pass


async def run_once(args: argparse.Namespace) -> None:
    timeout = aiohttp.ClientTimeout(total=None, sock_connect=10)
    async with ClientSession(timeout=timeout) as session:
        async with session.ws_connect(
            args.server,
            heartbeat=30,
            max_msg_size=args.max_msg,
            ssl=False if args.insecure else None,
        ) as ws:
            lock = asyncio.Lock()
            reg: dict[str, Any] = {"v": 1, "t": "register", "name": args.name}
            if args.token:
                reg["token"] = args.token
            await ws.send_json(reg)

            try:
                ack_msg = await asyncio.wait_for(ws.receive(), timeout=15)
            except asyncio.TimeoutError:
                log.error("register ack timeout")
                return
            if ack_msg.type != WSMsgType.TEXT:
                log.error("register failed: %s", ack_msg.type)
                return
            ack = ack_msg.json()
            if ack.get("t") == "error":
                msg = str(ack.get("msg", ""))
                log.error("register rejected: %s", msg)
                if "invalid or reserved" in msg or "unauthorized" in msg:
                    raise FatalRegistration(msg)
                return
            if ack.get("t") != "registered":
                log.error("unexpected ack: %s", ack)
                return

            public = ack["url"]
            log.info("tunnel ready: %s -> %s", public, args.local)
            print(f"\n  >>> {public}  ->  {args.local}\n", flush=True)

            tasks: set[asyncio.Task] = set()
            try:
                async for msg in ws:
                    if msg.type == WSMsgType.TEXT:
                        try:
                            data = msg.json()
                        except ValueError:
                            continue
                        if isinstance(data, dict) and data.get("t") == "req":
                            task = asyncio.create_task(
                                handle_request(session, ws, lock, args.local, public, data)
                            )
                            tasks.add(task)
                            task.add_done_callback(tasks.discard)
                    elif msg.type in (WSMsgType.CLOSED, WSMsgType.CLOSING, WSMsgType.ERROR):
                        log.warning("connection lost: %s", msg.type)
                        break
            finally:
                for task in tasks:
                    task.cancel()
                if tasks:
                    await asyncio.gather(*tasks, return_exceptions=True)


async def main_async(args: argparse.Namespace) -> None:
    delay = 2
    while not stop_event.is_set():
        try:
            await run_once(args)
            delay = 2
        except asyncio.CancelledError:
            break
        except FatalRegistration:
            break
        except aiohttp.ClientConnectorError as exc:
            log.error("cannot reach server: %s", exc)
        except Exception as exc:
            log.warning("connection error: %s", exc)

        if stop_event.is_set():
            break
        log.info("reconnect in %ss ...", delay)
        try:
            await asyncio.wait_for(stop_event.wait(), timeout=delay)
        except asyncio.TimeoutError:
            pass
        delay = min(delay * 2, 30)


def parse_args() -> argparse.Namespace:
    p = argparse.ArgumentParser(description="HTTP tunnel client")
    p.add_argument("--server", default=os.getenv(
        "TUNNEL_SERVER", "wss://tunnel.example.com/_tunnel/ws"),
        help="中转站 WebSocket 地址")
    p.add_argument("--name", default=os.getenv("TUNNEL_NAME", ""),
                   help="要注册的子域名，如 myapp（对应 myapp.example.com）")
    p.add_argument("--local", default=os.getenv("TUNNEL_LOCAL", "http://127.0.0.1:8080"),
                   help="本地 HTTP 服务地址，如 http://127.0.0.1:8080")
    p.add_argument("--token", default=os.getenv("TUNNEL_TOKEN", ""),
                   help="服务端鉴权 token（服务端未开启时留空）")
    p.add_argument("--insecure", action="store_true",
                   help="跳过 TLS 证书校验（仅用于自签证书测试）")
    p.add_argument("--max-msg", type=int, default=32 * 1024 * 1024,
                   help="WebSocket 单条消息上限，默认 32MB")
    args = p.parse_args()
    if not args.name:
        p.error("--name 不能为空（也可用环境变量 TUNNEL_NAME）")
    return args


def main() -> None:
    args = parse_args()
    loop = asyncio.new_event_loop()
    asyncio.set_event_loop(loop)
    for sig in (signal.SIGINT, signal.SIGTERM):
        try:
            loop.add_signal_handler(sig, stop_event.set)
        except NotImplementedError:
            pass
    try:
        loop.run_until_complete(main_async(args))
    except KeyboardInterrupt:
        pass
    finally:
        loop.close()


if __name__ == "__main__":
    main()
