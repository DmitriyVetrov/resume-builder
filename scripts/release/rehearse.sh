#!/usr/bin/env bash
# P15 rehearsal (DD-P15-14, ADR-057 §8): the release images in Production on infrastructure/rehearsal/compose.yml.
#   rehearse.sh image          AC-P15-01: non-root, no shell, health, readiness 503 without Mongo, reconcile-restore
#   rehearse.sh deploy-drill   AC-P15-07: previous -> candidate -> rollback -> forward, smoke after each; smoke fails with no API
#   rehearse.sh restore-drill  AC-P15-08: runbook §2 step by step with the release images
#   rehearse.sh load           AC-P15-09: k6, 100 users for 10 minutes, and NFR-02 in the browser under that load
#   rehearse.sh chrome         AC-P15-15: J01 in the host's Google Chrome stable
#   rehearse.sh all | down
#   rehearse.sh --images <api> <web>   deploy two image references into the running stack (what rollback.sh calls)
# Evidence goes to $REHEARSAL_EVIDENCE (default docs/phases/P15/qa-evidence). One stack at a time on this machine.
set -euo pipefail
ROOT=$(git -C "$(dirname "${BASH_SOURCE[0]}")" rev-parse --show-toplevel)
cd "$ROOT"
S=${REHEARSAL_TMP:-${TMPDIR:-/tmp}/resumiser-rehearsal}; mkdir -p "$S"
EVIDENCE=${REHEARSAL_EVIDENCE:-$ROOT/docs/phases/P15/qa-evidence}; mkdir -p "$EVIDENCE"
PROJECT=resumiser-rehearsal
NETWORK=${PROJECT}_rehearsal
ORIGIN=https://localhost:4443
MAILPIT=http://127.0.0.1:18025
BLOB_PORT=20000
INSECURE=1
TMPD=$S
JAR=$S/jar
# shellcheck source=scripts/release/lib.sh
source "$ROOT/scripts/release/lib.sh"

lock() { sed -n "s/^$1=//p" infrastructure/images.lock; }
log() { echo "[$(date -u +%T)] $*"; }

prepare() {
  export MONGO_IMAGE AZURITE_IMAGE MAILPIT_IMAGE NGINX_IMAGE TLS_DIR AZURITE_KEY API_ENV_FILE
  MONGO_IMAGE=$(lock MONGO); AZURITE_IMAGE=$(lock AZURITE); MAILPIT_IMAGE=$(lock MAILPIT); NGINX_IMAGE=$(lock NGINX_WEB)
  TLS_DIR=$S/tls
  if [[ ! -f $TLS_DIR/tls.crt ]]; then
    mkdir -p "$TLS_DIR"
    openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj /CN=localhost -addext subjectAltName=DNS:localhost,IP:10.213.0.10 \
      -keyout "$TLS_DIR/tls.key" -out "$TLS_DIR/tls.crt" >/dev/null 2>&1
    chmod 644 "$TLS_DIR/tls.key" "$TLS_DIR/tls.crt"
  fi
  [[ -f $S/azurite.key ]] || openssl rand -base64 64 | tr -d '\n' > "$S/azurite.key"
  AZURITE_KEY=$(cat "$S/azurite.key")
}

compose() { docker compose -p "$PROJECT" -f infrastructure/rehearsal/compose.yml "$@"; }
blob_connection() { echo "DefaultEndpointsProtocol=http;AccountName=rehearsal;AccountKey=$AZURITE_KEY;BlobEndpoint=http://127.0.0.1:$BLOB_PORT/rehearsal;"; }
inner_blob_connection() { echo "DefaultEndpointsProtocol=http;AccountName=rehearsal;AccountKey=$AZURITE_KEY;BlobEndpoint=http://azurite:10000/rehearsal;"; }

build() { # release source-dir
  local release=$1 src=$2
  log "building $release images from $src"
  docker build -q --build-context contracts="$src/contracts" -t "resumiser-api:$release" -f "$src/backend/Dockerfile" "$src/backend" >/dev/null
  docker build -q -t "resumiser-web:$release" -f "$src/frontend/Dockerfile" "$src/frontend" >/dev/null
  jq -n --arg sha "$(git -C "$src" rev-parse HEAD)" --arg api "$(docker image inspect -f '{{.Id}}' "resumiser-api:$release")" \
    --arg web "$(docker image inspect -f '{{.Id}}' "resumiser-web:$release")" --arg at "$(date -u +%FT%TZ)" \
    '{gitSha: $sha, apiImage: $api, webImage: $web, deployedAt: $at}' > "$S/release-$release.json"
}

build_candidate() { build candidate "$ROOT"; }

# DD-P15-15: the previous release is main at the merge base, with this phase's Dockerfile (main has none).
build_previous() {
  local base; base=$(git merge-base main HEAD)
  rm -rf "$S/previous"; git worktree prune
  git worktree add --detach "$S/previous" "$base" >/dev/null 2>&1
  cp backend/Dockerfile backend/.dockerignore "$S/previous/backend/"
  # main's API project has no linux-x64 runtime identifier in its lock file, so it publishes for every platform.
  sed -i 's/ -r linux-x64 --self-contained false//' "$S/previous/backend/Dockerfile"
  build previous "$S/previous"
  git worktree remove --force "$S/previous"
}

replica_ready() { curl -fsS -o /dev/null --max-time 2 "http://$1:8080/api/v1/health/ready"; }

wait_ready() { # replicas (1 or 2)
  local ips=(10.213.0.21); [[ $1 == 2 ]] && ips+=(10.213.0.22)
  for _ in $(seq 120); do
    local ok=1 ip
    for ip in "${ips[@]}"; do replica_ready "$ip" || ok=0; done
    curl -kfsS -o /dev/null --max-time 2 "$ORIGIN/" || ok=0
    ((ok)) && return 0
    sleep 1
  done
  compose logs --tail 30 api-1 api-2 >&2 || true
  fail "the stack did not become ready"
}

write_env() {
  {
    echo ASPNETCORE_ENVIRONMENT=Production
    echo "Mongo__ConnectionString=mongodb://mongo:27017/?replicaSet=rs0"
    echo "Blob__ConnectionString=$(inner_blob_connection)"
    echo Email__Smtp__Host=mailpit; echo Email__Smtp__Port=1025; echo Email__Smtp__Sender=noreply@resumiser.invalid; echo Email__Smtp__EnableSsl=false
    echo Accounts__PublicBaseUrl=$ORIGIN
    echo Accounts__DataProtection__BlobContainer=dataprotection
    echo ReverseProxy__TrustedNetworks__0=10.213.0.10/32
  } > "$S/api.env"
  API_ENV_FILE=$S/api.env
}

# Deploy two image references; REHEARSAL_REPLICAS=1 runs one API replica (a build without a shared ring, DD-P15-15).
deploy_images() { # api web
  export API_IMAGE=$1 WEB_IMAGE=$2
  local replicas=${REHEARSAL_REPLICAS:-2}
  log "deploying images ${API_IMAGE: -12} and ${WEB_IMAGE: -12} (API, web; $replicas API replica(s))"
  if ((replicas == 2)); then compose up -d --no-deps api-1 api-2 web; else compose up -d --no-deps api-1 web; compose stop api-2 >/dev/null 2>&1 || true; fi
  wait_ready "$replicas"
}

up() { # release
  down
  prepare; write_env
  local record=$S/release-$1.json
  export API_IMAGE WEB_IMAGE; API_IMAGE=$(jq -r .apiImage "$record"); WEB_IMAGE=$(jq -r .webImage "$record")
  compose up -d mongo azurite mailpit web ingress
  compose up -d --wait mongo azurite mailpit
  deploy_images "$API_IMAGE" "$WEB_IMAGE"
}

down() { prepare; export API_IMAGE=${API_IMAGE:-none} WEB_IMAGE=${WEB_IMAGE:-none}; API_ENV_FILE=${API_ENV_FILE:-/dev/null}; compose down -v --remove-orphans >/dev/null 2>&1 || true; }

smoke() { SMOKE_INSECURE=1 bash scripts/release/smoke.sh "$ORIGIN" http://localhost:4480; }

# --- AC-P15-01 -------------------------------------------------------------------------------------------------
image_check() {
  build_candidate
  local image=resumiser-api:candidate user
  user=$(docker image inspect -f '{{.Config.User}}' "$image")
  [[ -n $user && $user != 0 && $user != root && $user != 0:0 ]] || fail "the API image runs as '$user'"
  if docker run --rm --entrypoint sh "$image" -c true >/dev/null 2>&1; then fail "the API image has a shell"; fi
  up candidate
  replica_ready 10.213.0.21 || fail "readiness"
  curl -fsS -o /dev/null "http://10.213.0.21:8080/api/v1/health/live" || fail "liveness"
  compose stop mongo >/dev/null
  # MongoReadiness caches its answer for 5 s, so the probe turns within a few seconds, not at once.
  local code=
  for _ in $(seq 30); do
    code=$(curl -sS -o /dev/null -w '%{http_code}' --max-time 10 "http://10.213.0.21:8080/api/v1/health/ready" || true)
    [[ $code == 503 ]] && break; sleep 1
  done
  [[ $code == 503 ]] || fail "readiness answered $code with Mongo stopped"
  compose start mongo >/dev/null; compose up -d --wait mongo >/dev/null
  wait_ready 2
  local out; out=$(docker run --rm --network "$NETWORK" --env-file "$S/api.env" "$(jq -r .apiImage "$S/release-candidate.json")" reconcile-restore)
  grep -q '^restore_reconciled ' <<<"$out" || grep -q 'restore_reconciled ' <<<"$out" || fail "reconcile-restore printed: $out"
  { echo "user=$user"; echo "shell=none"; echo "readiness without Mongo=$code"; echo "$out"; } > "$EVIDENCE/image-check.txt"
  down
  log "IMAGE PASS"
}

# --- AC-P15-07 -------------------------------------------------------------------------------------------------
png() { python3 - "$1" <<'PY'
import struct, sys, zlib
w = h = 96
raw = b''.join(b'\x00' + b''.join(bytes((x * 2 % 256, y * 2 % 256, 128)) for x in range(w)) for y in range(h))
chunk = lambda t, d: struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
open(sys.argv[1], 'wb').write(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(raw)) + chunk(b'IEND', b''))
PY
}

upload_photo() { # resume-id etag file -> sets ETAG
  local code; code=$(curl -sS -k -o "$TMPD/body" -D "$TMPD/headers" -w '%{http_code}' -b "$JAR" -c "$JAR" \
    -H "X-XSRF-TOKEN: $(awk '$6 == "XSRF-TOKEN" { print $7 }' "$JAR" | tail -1)" -H "If-Match: $2" -H "Idempotency-Key: $(uuid)" \
    -F "file=@$3;type=image/png" "$ORIGIN/api/v1/resumes/$1/photo")
  expect_status 200 "$code" "photo upload"; ETAG=$(header_value ETag)
}

data_written() { # -> D_EMAIL D_PASSWORD D_RESUME D_VERSION
  D_EMAIL="drill-$(date +%s)-$RANDOM@example.invalid"; D_PASSWORD="drill-$(uuid)"
  new_jar; sign_up "$D_EMAIL" "$D_PASSWORD"
  local token; token=$(mailed_token "$MAILPIT" "$D_EMAIL" /verify-email)
  expect_status 204 "$(api POST /api/v1/auth/verify-email "$(jq -cn --arg t "$token" '{token: $t}')")" "verify"
  log_in "$D_EMAIL" "$D_PASSWORD"
  create_resume "Drill resume"; D_RESUME=$RESUME_ID
  png "$S/photo.png"; upload_photo "$D_RESUME" "$ETAG" "$S/photo.png"
  expect_status 200 "$(api GET "/api/v1/resumes/$D_RESUME")" "read back"; D_VERSION=$(json .version)
  log "data written: resume $D_RESUME version $D_VERSION with a photo"
}

data_intact() { # label
  new_jar; log_in "$D_EMAIL" "$D_PASSWORD"
  expect_status 200 "$(api GET "/api/v1/resumes/$D_RESUME")" "$1: read the resume"
  [[ $(json .version) == "$D_VERSION" ]] || fail "$1: version $(json .version), expected $D_VERSION"
  [[ $(json '.photo.id // empty') != "" ]] || fail "$1: the photo reference is gone"
  expect_status 200 "$(api GET "/api/v1/resumes/$D_RESUME/photo/master")" "$1: photo master"
  log "$1: resume, version and photo intact"
}

deploy_drill() {
  build_previous; build_candidate
  {
    log "1. previous release ($(jq -r .gitSha "$S/release-previous.json"))"
    REHEARSAL_REPLICAS=1 up previous; smoke
    log "2. candidate over it ($(jq -r .gitSha "$S/release-candidate.json"))"
    deploy_images "$(jq -r .apiImage "$S/release-candidate.json")" "$(jq -r .webImage "$S/release-candidate.json")"; smoke
    data_written
    log "3. rollback to the previous release record"
    REHEARSAL=1 REHEARSAL_REPLICAS=1 RELEASE_DEPLOY="$ROOT/scripts/release/rehearse.sh" bash scripts/release/rollback.sh "$S/release-previous.json"; smoke
    data_intact "after rollback"
    log "4. forward to the candidate again"
    REHEARSAL=1 RELEASE_DEPLOY="$ROOT/scripts/release/rehearse.sh" bash scripts/release/rollback.sh "$S/release-candidate.json"; smoke
    data_intact "after roll-forward"
    log "5. negative: no API replica, smoke must fail"
    compose stop api-1 api-2 >/dev/null
    if smoke > "$S/smoke-negative.log" 2>&1; then fail "smoke passed with no API"; fi
    tail -1 "$S/smoke-negative.log"
    compose start api-1 api-2 >/dev/null; wait_ready 2
    log "DEPLOY DRILL PASS"
  } 2>&1 | tee "$EVIDENCE/deploy-drill.log"
  down
  grep -q 'DEPLOY DRILL PASS' "$EVIDENCE/deploy-drill.log"
}

# --- AC-P15-08 -------------------------------------------------------------------------------------------------
az_blob() { az storage "$@" --connection-string "$(blob_connection)" --only-show-errors; }

restore_drill() {
  build_candidate
  {
    up candidate
    local started; started=$(date +%s)
    log "seed: account A (to be erased), account B with R1 (to be purged from the trash) and R2 with a photo (to be removed)"
    local a_email="restore-a-$RANDOM@example.invalid" b_email="restore-b-$RANDOM@example.invalid" pw; pw="drill-$(uuid)"
    new_jar; sign_up "$a_email" "$pw"; log_in "$a_email" "$pw"; local a_jar=$JAR
    new_jar; sign_up "$b_email" "$pw"; log_in "$b_email" "$pw"; local b_jar=$JAR
    create_resume "R1"; local r1=$RESUME_ID r1_etag=$ETAG
    create_resume "R2"; local r2=$RESUME_ID
    png "$S/photo.png"; upload_photo "$r2" "$ETAG" "$S/photo.png"; local r2_etag=$ETAG
    local a_id; JAR=$a_jar; expect_status 200 "$(api GET /api/v1/session)" "A session"; a_id=$(json .user.id)

    log "T0 backup: mongodump of resumebuilder, copy of the photos container"
    compose exec -T mongo mongodump --quiet --uri 'mongodb://localhost:27017/?directConnection=true' --db resumebuilder --archive > "$S/t0.archive"
    rm -rf "$S/t0-photos"; mkdir -p "$S/t0-photos"
    az_blob blob download-batch -d "$S/t0-photos" -s photos >/dev/null
    local t0_blobs; t0_blobs=$(find "$S/t0-photos" -type f | wc -l)
    ((t0_blobs > 0)) || fail "no photo blob at T0"

    log "deletions after T0"
    JAR=$a_jar; delete_account "$pw"
    JAR=$b_jar
    expect_status 200 "$(api DELETE "/api/v1/resumes/$r1" "" "If-Match: $r1_etag" "Idempotency-Key: $(uuid)")" "trash R1"
    expect_status 204 "$(api POST "/api/v1/resumes/$r1/purge" "" "If-Match: $(header_value ETag)" "Idempotency-Key: $(uuid)")" "purge R1"
    expect_status 200 "$(api DELETE "/api/v1/resumes/$r2/photo" "" "If-Match: $r2_etag" "Idempotency-Key: $(uuid)")" "remove the R2 photo"

    log "waiting for the account-purge job (first tick 15 min after start) to erase A and ledger it"
    local entry=ledger/account/${a_id//-/}
    until az_blob blob exists -c deletion-ledger -n "$entry" -o tsv | grep -q True; do
      (( $(date +%s) - started < 1200 )) || fail "account A was not purged within 20 minutes"
      sleep 15
    done
    log "A erased at +$(( $(date +%s) - started )) s"

    log "runbook §2 step 2: traffic and jobs off (API replicas stopped)"
    compose stop api-1 api-2 >/dev/null
    log "step 3: restore the database to T0 (dropped first: a point-in-time restore leaves no collection newer than T0)"
    compose exec -T mongo mongosh --quiet 'mongodb://localhost:27017/resumebuilder?directConnection=true' --eval 'db.dropDatabase()' >/dev/null
    compose exec -T mongo mongorestore --quiet --uri 'mongodb://localhost:27017/?directConnection=true' --drop --nsInclude 'resumebuilder.*' --archive < "$S/t0.archive"
    log "step 4: restore the photos container to T0 (never deletion-ledger)"
    az_blob blob delete-batch -s photos >/dev/null
    az_blob blob upload-batch -d photos -s "$S/t0-photos" >/dev/null
    log "step 5: reconcile-restore from the release image"
    local api_image; api_image=$(jq -r .apiImage "$S/release-candidate.json")
    local first; first=$(docker run --rm --network "$NETWORK" --env-file "$S/api.env" "$api_image" reconcile-restore | grep -o 'restore_reconciled .*')
    echo "$first"
    for field in ledger_loaded accounts_erased resumes_purged photos_deleted; do
      [[ $(grep -o "$field=[0-9]*" <<<"$first" | cut -d= -f2) -ge 1 ]] || fail "$field is 0: $first"
    done
    log "step 6: traffic back"
    compose start api-1 api-2 >/dev/null; wait_ready 2

    log "verify: A cannot log in, R1 is gone, R2 has no photo"
    new_jar
    expect_status 401 "$(api POST /api/v1/auth/login "$(jq -cn --arg e "$a_email" --arg p "$pw" '{email: $e, password: $p}')")" "A login after the restore"
    log_in "$b_email" "$pw"
    expect_status 404 "$(api GET "/api/v1/resumes/$r1")" "R1 after the restore"
    expect_status 200 "$(api GET "/api/v1/resumes/$r2")" "R2 after the restore"
    [[ $(json .photo) == null ]] || fail "R2 still references a photo"
    expect_status 404 "$(api GET "/api/v1/resumes/$r2/photo/master")" "R2 photo after the restore"

    log "a second reconciliation changes nothing"
    local second; second=$(docker run --rm --network "$NETWORK" --env-file "$S/api.env" "$api_image" reconcile-restore | grep -o 'restore_reconciled .*')
    echo "$second"
    local counts; counts=$(grep -o '[a-z_]*=[0-9]*' <<<"$second" | grep -v '^ledger_loaded=' | cut -d= -f2 | sort -u | tr '\n' ' ')
    [[ $counts == "0 " ]] || fail "second run: $second"
    log "RESTORE DRILL PASS"
  } 2>&1 | tee "$EVIDENCE/restore-drill.log"
  down
  grep -q 'RESTORE DRILL PASS' "$EVIDENCE/restore-drill.log"
}

# --- AC-P15-09 -------------------------------------------------------------------------------------------------
load() {
  build_candidate
  local k6; k6=$(lock LOAD_TEST)
  local pw; pw=$(lock PLAYWRIGHT)
  up candidate
  {
    log "host: $(nproc) CPUs, $(awk '/MemTotal/ { printf "%.1f GiB", $2 / 1048576 }' /proc/meminfo), load $(cut -d' ' -f1-3 /proc/loadavg)"
    log "k6: 100 virtual users, 1 min ramp, 10 min plateau"
    docker run --rm --network "$NETWORK" --ip 10.213.0.50 --user "$(id -u):$(id -g)" \
      -v "$ROOT/tests/load:/load:ro" -v "$ROOT/tests/fixtures/resumes:/fixtures:ro" -v "$EVIDENCE:/out" \
      -e ORIGIN=https://10.213.0.10:8443 "$k6" run --quiet --summary-export /out/k6-summary.json /load/editor-load.js > "$S/k6.log" 2>&1 &
    local k6_pid=$!
    sleep 120
    log "browser: NFR-02 at 10 Mbit/s under the load (Chromium, 20 samples each)"
    local browser=0
    docker run --rm --ipc=host --network host --user "$(id -u):$(id -g)" -e HOME=/tmp -e RESUMISER_REAL_URL=$ORIGIN \
      -e "RESUMISER_QA_EVIDENCE=/work/${EVIDENCE#"$ROOT"/}" -v "$ROOT:/work" -w /work/tests/e2e "$pw" \
      npx playwright test -c playwright.load.config.ts --project=chromium --output=test-results/load || browser=$?
    log "browser measurement exit $browser; waiting for k6"
    local k6_rc=0; wait "$k6_pid" || k6_rc=$?
    tail -40 "$S/k6.log"
    log "k6 exit $k6_rc, load $(cut -d' ' -f1-3 /proc/loadavg)"
    if ((browser == 0 && k6_rc == 0)); then log "LOAD PASS"; else log "LOAD FAIL"; fi
  } 2>&1 | tee "$EVIDENCE/load.log"
  down
  grep -q 'LOAD PASS' "$EVIDENCE/load.log"
}

# --- AC-P15-15 -------------------------------------------------------------------------------------------------
branded_chrome() {
  build_candidate
  up candidate
  local rc=0
  (cd tests/e2e && RESUMISER_REAL_URL=$ORIGIN RESUMISER_MAILPIT_URL=$MAILPIT npx playwright test -c playwright.real.config.ts \
    --project=chrome real-stack/journey.spec.ts --output=test-results/real-chrome-journey) 2>&1 | tee "$EVIDENCE/branded-chrome.log" || rc=$?
  google-chrome --version >> "$EVIDENCE/branded-chrome.log"
  down
  return "$rc"
}

case "${1:-}" in
  --images) prepare; write_env; deploy_images "${2:?api image}" "${3:?web image}" ;;
  image) image_check ;;
  deploy-drill) deploy_drill ;;
  restore-drill) restore_drill ;;
  load) load ;;
  chrome) branded_chrome ;;
  all) image_check; deploy_drill; restore_drill; load ;;
  down) down ;;
  *) echo "usage: rehearse.sh image|deploy-drill|restore-drill|load|chrome|all|down|--images <api> <web>" >&2; exit 2 ;;
esac
