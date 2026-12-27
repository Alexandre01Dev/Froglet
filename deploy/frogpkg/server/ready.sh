#!/bin/bash
set -euo pipefail
exec 3<>/dev/tcp/127.0.0.1/8790
printf 'GET /readyz HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' >&3
IFS= read -r status <&3
[[ "$status" == "HTTP/1.1 200 "* ]]
grep -q 'ok schema ' <&3
