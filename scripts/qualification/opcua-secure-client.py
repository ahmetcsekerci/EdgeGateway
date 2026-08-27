#!/usr/bin/env python3
"""Exercise a secure OPC UA endpoint without accepting an unpinned server certificate."""

import argparse
import asyncio
import json
from datetime import datetime, timezone

from asyncua import Client


async def qualify(args):
    client = Client(args.endpoint)
    client.application_uri = "urn:edgegateway:opcua:qualification-client"
    client.set_user("admin")
    client.set_password("qualification-only")
    await client.set_security_string(
        f"Basic256Sha256,SignAndEncrypt,{args.client_cert},{args.client_key},{args.server_cert}")
    async with client:
        endpoint = await client.get_endpoints()
        secure = [x for x in endpoint if x.SecurityMode.name == "SignAndEncrypt" and x.SecurityPolicyUri.endswith("#Basic256Sha256")]
        if not secure:
            raise RuntimeError("Basic256Sha256/SignAndEncrypt endpoint is unavailable")
        children = await client.nodes.objects.get_children()
        if not children:
            raise RuntimeError("secure browse returned no Objects children")
        node = client.get_node(args.node)
        before = float(await node.read_value())
        target = before + 1.25
        await node.write_value(target)
        after = float(await node.read_value())
        if abs(after - target) > 1e-9:
            raise RuntimeError(f"secure write/read mismatch: expected {target}, got {after}")
        await asyncio.sleep(0.25)
        history = await node.read_raw_history()
        if not history:
            raise RuntimeError("secure historical read returned no samples")
        return {
            "pass": True,
            "generatedAtUtc": datetime.now(timezone.utc).isoformat(),
            "cases": {
                "basic256Sha256SignAndEncrypt": True,
                "pinnedServerCertificate": True,
                "browse": True,
                "writeAndRead": True,
                "historicalRead": True,
            },
        }


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--endpoint", required=True)
    parser.add_argument("--client-cert", required=True)
    parser.add_argument("--client-key", required=True)
    parser.add_argument("--server-cert", required=True)
    parser.add_argument("--node", default="ns=2;s=QualificationSetpoint")
    parser.add_argument("--output")
    args = parser.parse_args()
    result = asyncio.run(qualify(args))
    encoded = json.dumps(result, indent=2) + "\n"
    if args.output:
        with open(args.output, "w", encoding="utf-8") as stream:
            stream.write(encoded)
    print(encoded, end="")


if __name__ == "__main__":
    main()
