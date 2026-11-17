#!/usr/bin/env python3
"""Bounded test peer. Sends only to the host connected to the authenticated control socket."""
import argparse
import asyncio
import hmac
import ipaddress
import json
import re
import socket
from datetime import datetime, timezone
from pathlib import Path

ID = re.compile(rb"[0-9a-f]{32}\Z")
IO_TIMEOUT = 2.5
MAX_RECEIPTS = 512


def log(message):
    print(f"{datetime.now(timezone.utc).isoformat()} {message}", flush=True)


class Peer:
    def __init__(self, address, control_port, data_port, token):
        self.address = address
        self.family = socket.AF_INET if address.version == 4 else socket.AF_INET6
        self.control_port = control_port
        self.data_port = data_port
        self.token = token
        self.seen = set()

    def local_source(self, source):
        host = ipaddress.ip_address(source[0])
        return host.version == self.address.version and (
            host.is_private or host in ipaddress.ip_network(f"{self.address}/{24 if host.version == 4 else 64}", strict=False)
        )

    def parse(self, message):
        parts = message.rstrip(b"\r\n").split(b" ")
        if not parts or not hmac.compare_digest(parts[0], self.token):
            return []
        return parts[1:]

    def receipt(self, message, source, protocol):
        parts = self.parse(message)
        if not self.local_source(source) or len(parts) != 1 or not ID.fullmatch(parts[0]):
            return False
        if len(self.seen) >= MAX_RECEIPTS:
            return False
        self.seen.add((protocol, parts[0]))
        log(f"RECEIVED {protocol} case={parts[0].decode()} from={source} at={self.address}:{self.data_port}")
        return True

    async def data_client(self, reader, writer):
        try:
            message = await asyncio.wait_for(reader.readline(), IO_TIMEOUT)
            if self.receipt(message, writer.get_extra_info("peername"), "TCP"):
                writer.write(b"OK\n")
                await asyncio.wait_for(writer.drain(), IO_TIMEOUT)
        except (TimeoutError, OSError, ValueError):
            pass
        finally:
            writer.close()

    async def send_to_caller(self, protocol, caller, port, nonce):
        kind = socket.SOCK_STREAM if protocol == b"TCP" else socket.SOCK_DGRAM
        remote = (caller[0], port, *caller[2:])
        payload = self.token + b" " + nonce + b"\n"
        with socket.socket(self.family, kind) as outbound:
            outbound.setblocking(False)
            outbound.bind((str(self.address), 0))
            local = outbound.getsockname()
            loop = asyncio.get_running_loop()
            status = "SENT"
            try:
                if kind == socket.SOCK_STREAM:
                    await asyncio.wait_for(loop.sock_connect(outbound, remote), IO_TIMEOUT)
                    status = "CONNECTED"
                    await asyncio.wait_for(loop.sock_sendall(outbound, payload), IO_TIMEOUT)
                else:
                    await asyncio.wait_for(loop.sock_sendto(outbound, payload, remote), IO_TIMEOUT)
            except (OSError, TimeoutError) as error:
                status = f"{status if status == 'CONNECTED' else 'BLOCKED'}:{getattr(error, 'errno', None) or 'timeout'}"
            log(f"{status} {protocol.decode()} case={nonce.decode()} from={local} to={remote}")
            return f"{status} {local[1]}".encode()

    async def control_client(self, reader, writer):
        try:
            source = writer.get_extra_info("peername")
            if not self.local_source(source):
                return
            parts = self.parse(await asyncio.wait_for(reader.readline(), IO_TIMEOUT))
            if parts == [b"PING"]:
                result = b"READY"
            elif len(parts) == 3 and parts[0] == b"SEEN" and parts[1] in (b"TCP", b"UDP") and ID.fullmatch(parts[2]):
                result = b"YES" if (parts[1].decode(), parts[2]) in self.seen else b"NO"
            elif (len(parts) == 4 and parts[0] == b"SEND" and parts[1] in (b"TCP", b"UDP")
                  and parts[2].isdigit() and 1024 <= int(parts[2]) <= 65535 and ID.fullmatch(parts[3])):
                result = await self.send_to_caller(parts[1], source, int(parts[2]), parts[3])
            else:
                return
            writer.write(result + b"\n")
            await asyncio.wait_for(writer.drain(), IO_TIMEOUT)
        except (TimeoutError, OSError, ValueError):
            pass
        finally:
            writer.close()

    async def run(self, seconds):
        servers = []
        transport = None
        try:
            servers.append(await asyncio.start_server(self.control_client, str(self.address), self.control_port,
                                                      family=self.family, limit=256))
            servers.append(await asyncio.start_server(self.data_client, str(self.address), self.data_port,
                                                      family=self.family, limit=256))
            peer = self

            class Datagram(asyncio.DatagramProtocol):
                def datagram_received(self, data, source):
                    if len(data) <= 256:
                        peer.receipt(data, source, "UDP")

            transport, _ = await asyncio.get_running_loop().create_datagram_endpoint(
                Datagram, local_addr=(str(self.address), self.data_port), family=self.family)
            log(f"READY IPv{self.address.version} {self.address} TCP control={self.control_port} TCP/UDP data={self.data_port}")
            await asyncio.sleep(seconds)
        except OSError as error:
            log(f"BLOCKED IPv{self.address.version} {self.address}: {error}")
        finally:
            for server in servers:
                server.close()
            await asyncio.gather(*(server.wait_closed() for server in servers))
            if transport is not None:
                transport.close()


async def main(config, seconds):
    token = config["token"].encode("ascii")
    if not ID.fullmatch(token):
        raise ValueError("The lab token must be 32 lowercase hex digits.")
    ports = (config["controlPort"], config["dataPort"])
    if ports[0] == ports[1] or any(not 1024 <= port <= 65535 for port in ports):
        raise ValueError("Use distinct, non-privileged ports.")
    peers = []
    for key in ("ipv4", "ipv6"):
        if config.get(key):
            address = ipaddress.ip_address(config[key])
            if address.is_unspecified or address.is_multicast or address.is_link_local:
                raise ValueError("Specify a bound host address. Link-local IPv6 is not supported by this fixture.")
            peers.append(Peer(address, *ports, token))
    if not peers:
        raise ValueError("Specify at least one host address.")
    await asyncio.gather(*(peer.run(seconds) for peer in peers))
    log("Peer stopped.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("config", type=Path)
    parser.add_argument("--seconds", type=int, default=1200)
    options = parser.parse_args()
    if not 1 <= options.seconds <= 1800:
        parser.error("seconds must be between 1 and 1800")
    try:
        asyncio.run(main(json.loads(options.config.read_text()), options.seconds))
    except KeyboardInterrupt:
        pass
