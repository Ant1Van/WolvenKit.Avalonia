#!/bin/zsh
set -eu
peer_directory="${0:A:h}"
mkdir -p "$peer_directory/logs"
peer_log="$peer_directory/logs/peer-$(date -u +%Y%m%dT%H%M%SZ).log"
set -o pipefail
python3 "$peer_directory/peer.py" "$peer_directory/network-peer.json" 2>&1 | tee "$peer_log"
