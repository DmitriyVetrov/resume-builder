#!/usr/bin/env bash
# W-IMP-01 (AC-IMP-08 finding): the real web image serves the pdf.js worker module (`.mjs`) as JavaScript, so a
# browser under `nosniff` loads it and PDF import can read a file. nginx 1.29's mime.types has no `.mjs` entry.
set -euo pipefail
cd "$(dirname "$0")/../../../.."
image_tag=resumiser-imp01-web:local
docker build --pull -q -t "$image_tag" -f frontend/Dockerfile frontend >/dev/null
container_id="$(docker run -d --rm -p 127.0.0.1::8080 "$image_tag")"
trap 'docker rm -f "$container_id" >/dev/null 2>&1 || true' EXIT
port="$(docker port "$container_id" 8080/tcp | sed 's/.*://')"
base="http://127.0.0.1:$port"
for _ in 1 2 3 4 5 6 7 8 9 10; do curl --fail --silent "$base/" -o /dev/null && break; sleep 1; done
worker="$(docker exec "$container_id" sh -c 'cd /usr/share/nginx/html/assets && ls pdf.worker*.mjs | head -1')"
[ -n "$worker" ] || { echo "FAIL: no pdf.js worker module in the image"; exit 1; }
headers="$(curl --fail --silent --show-error -D - -o /dev/null -H 'Accept-Encoding: gzip' "$base/assets/$worker" | tr -d '\r')"
echo "$headers" | grep -qiE '^content-type: (text|application)/javascript' || { echo "FAIL: $worker is not served as JavaScript"; echo "$headers"; exit 1; }
echo "$headers" | grep -qi '^x-content-type-options: nosniff' || { echo "FAIL: $worker lacks nosniff"; exit 1; }
echo "$headers" | grep -qi '^cache-control: public, max-age=31536000, immutable' || { echo "FAIL: $worker lacks the asset cache policy"; exit 1; }
echo "PASS worker module $worker"
