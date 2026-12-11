#!/usr/bin/env python3
"""AgriMunim activation keygen (keeps with the seller, never ships to the shop PC).

A customer sends their Machine ID (shown on the activation screen, e.g. 9A3F21C7-5B0D4E8F)
and this prints the key that unlocks AgriMunim on that PC only.

Usage:  python tools/keygen.py 9A3F21C7-5B0D4E8F

An already-shown Machine ID is used as-is. A raw machine seed (such as the Windows
MachineGuid) is turned into its Machine ID first, so both inputs give the same key the
activation screen expects.
"""
import hashlib
import hmac
import re
import sys

SECRET = bytes.fromhex(
    "5A17C20E9B31D6F4A8C05E7B2D91F638C4A07E59D1B36F82"
)
ALPHABET = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"
KEY_CHARS = 15
GROUP_SIZE = 5
ID_PATTERN = re.compile(r"^[0-9A-F]{8}-[0-9A-F]{8}$")


def machine_id(seed: str) -> str:
    digest = hashlib.sha256(seed.strip().upper().encode("utf-8")).hexdigest().upper()
    return f"{digest[:8]}-{digest[8:16]}"


def resolve_id(value: str) -> str:
    """The Machine ID the activation screen shows: passed through if already in that form."""
    cleaned = value.strip().upper()
    return cleaned if ID_PATTERN.match(cleaned) else machine_id(cleaned)


def key_for(machine_id: str) -> str:
    normalized = machine_id.strip().upper().replace("-", "")
    mac = hmac.new(SECRET, normalized.encode("utf-8"), hashlib.sha256).digest()
    buffer = 0
    bits = 0
    chars = []
    for byte in mac:
        buffer = (buffer << 8) | byte
        bits += 8
        while bits >= 5 and len(chars) < KEY_CHARS:
            bits -= 5
            chars.append(ALPHABET[(buffer >> bits) & 0x1F])
    return "-".join(
        "".join(chars[i : i + GROUP_SIZE]) for i in range(0, KEY_CHARS, GROUP_SIZE)
    )


def main() -> None:
    if len(sys.argv) != 2:
        print(__doc__)
        sys.exit(1)
    mid = resolve_id(sys.argv[1])
    print(f"Machine ID : {mid}")
    print(f"License key: {key_for(mid)}")


if __name__ == "__main__":
    main()
