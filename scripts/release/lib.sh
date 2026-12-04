#!/usr/bin/env bash
# P15 (ADR-057): a small API client for the release scripts. Content-free: synthetic @example.invalid accounts only.
# Source it, set ORIGIN (https origin), JAR (cookie jar path) and TMPD (scratch directory); INSECURE=1 accepts a
# self-signed certificate (rehearsal only). Every call leaves the body in $TMPD/body and headers in $TMPD/headers.

ROOT=${ROOT:-$(git rev-parse --show-toplevel)}

uuid() { cat /proc/sys/kernel/random/uuid 2>/dev/null || python3 -c 'import uuid; print(uuid.uuid4())'; }
fail() { echo "FAIL: $*" >&2; exit 1; }

# api METHOD PATH [JSON-BODY] [HEADER...] -> prints the status code
api() {
  local method=$1 path=$2 body=${3:-}; shift 3 2>/dev/null || shift $#
  local args=(-sS -o "$TMPD/body" -D "$TMPD/headers" -w '%{http_code}' -b "$JAR" -c "$JAR" -X "$method")
  [[ ${INSECURE:-0} == 1 ]] && args+=(-k)
  local csrf; csrf=$(awk '$6 == "XSRF-TOKEN" { print $7 }' "$JAR" 2>/dev/null | tail -1)
  [[ -n $csrf ]] && args+=(-H "X-XSRF-TOKEN: $csrf")
  [[ -n $body ]] && args+=(-H 'Content-Type: application/json' --data-binary "$body")
  local header; for header in "$@"; do args+=(-H "$header"); done
  curl "${args[@]}" "$ORIGIN$path"
}

# Operation and status only: an answer can hold an e-mail address or content (delta 5, rule 03).
expect_status() { # expected actual what
  [[ $2 == "$1" ]] || fail "$3: expected $1, got $2"
}

# One check for every image reference that can reach Azure (deltas 5 and 6): <host>[:port]/<path>@sha256:<64 hex>. The host
# is DNS labels (letters, digits, hyphens; no underscore); every path component is lowercase and non-empty.
image_ref_ok() { # reference
  local label='[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?' component='[a-z0-9]+([._-][a-z0-9]+)*'
  [[ $1 =~ ^(${label}(\.${label})*)(:([0-9]+))?(/${component})+@sha256:[0-9a-f]{64}$ ]] || return 1
  local host=${BASH_REMATCH[1]} port=${BASH_REMATCH[6]} part
  # DNS: labels of at most 63 characters, a name of at most 253; a usable port is 1-65535 (delta 7).
  ((${#host} <= 253)) || return 1
  for part in ${host//./ }; do ((${#part} <= 63)) || return 1; done
  [[ -z $port ]] || { [[ $port =~ ^[1-9][0-9]{0,4}$ ]] && ((port <= 65535)); }
}
# A bare local image ID (sha256:<64 hex>) exists only in the rehearsal, never on the Azure path.
local_image_id() { [[ $1 =~ ^sha256:[0-9a-f]{64}$ ]]; }

header_value() { grep -i "^$1:" "$TMPD/headers" | tail -1 | cut -d' ' -f2- | tr -d '\r'; }
json() { jq -r "$1" "$TMPD/body"; }

new_jar() { JAR=$(mktemp "$TMPD/jar.XXXXXX"); expect_status 200 "$(api GET /api/v1/session)" "session bootstrap"; }

sign_up() { # email password
  expect_status 202 "$(api POST /api/v1/auth/sign-up "$(jq -cn --arg e "$1" --arg p "$2" '{email: $e, password: $p}')")" "sign-up"
}

log_in() { # email password
  expect_status 200 "$(api POST /api/v1/auth/login "$(jq -cn --arg e "$1" --arg p "$2" '{email: $e, password: $p}')")" "login"
}

reauthenticate() { # password
  expect_status 204 "$(api POST /api/v1/auth/reauthenticate "$(jq -cn --arg p "$1" '{password: $p}')")" "re-authentication"
}

# The contract's blank document (CreateFromDocumentExample) with a title.
blank_document() {
  jq -cn --arg t "$1" '{title: $t, templateId: "T1", accentPreset: 0, language: "en", dateFormat: "MonthYearLong",
    layout: {fontPreset: "M", sectionSpacing: 10, entrySpacing: 10, lineSpacing: 1, pageSize: "A4", margins: {top: 23, right: 23, bottom: 23, left: 23}, bodyFont: null},
    header: {fullName: "", headline: "", showPhoto: true, contacts: []}, sections: []}'
}

# shellcheck disable=SC2034 # RESUME_ID and ETAG are read by the scripts that source this file.
create_resume() { # title -> sets RESUME_ID and ETAG
  expect_status 201 "$(api POST /api/v1/resumes "$(jq -cn --argjson d "$(blank_document "$1")" '{source: "document", copyPhotoFromResumeId: null, document: $d}')" "Idempotency-Key: $(uuid)")" "create resume"
  RESUME_ID=$(json .id); ETAG=$(header_value ETag)
}

delete_account() { # password
  reauthenticate "$1"
  expect_status 202 "$(api DELETE /api/v1/account)" "account deletion request"
}

# Mailpit (rehearsal only): the token of the newest message to an address whose body holds a path.
mailed_token() { # mailpit-url email path
  local list id
  # The outbox worker sends once a minute, so the first message can take a minute and a bit.
  for _ in $(seq 90); do
    list=$(curl -fsS "$1/api/v1/search?query=$(jq -rn --arg q "to:\"$2\"" '$q | @uri')")
    id=$(jq -r '.messages[0].ID // empty' <<<"$list")
    [[ -n $id ]] && break; sleep 1
  done
  [[ -n $id ]] || fail "no mail to $2"
  curl -fsS "$1/api/v1/message/$id" | jq -r '.Text' | grep -o "$3[^ ]*#t=[^ &]*" | head -1 | sed 's/.*#t=//' | python3 -c 'import sys, urllib.parse; print(urllib.parse.unquote(sys.stdin.read().strip()))'
}
