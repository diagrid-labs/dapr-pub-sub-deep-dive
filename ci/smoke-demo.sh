#!/usr/bin/env bash
# Smoke test for one demo folder: starts the folder's dapr.yaml with `dapr run -f`, sends the
# request(s) from the folder's .http file and waits until the receiver's log shows the message
# (the line the README tells the presenter to look for). Fails on a timeout, on a failed
# request, when `dapr run` exits early, or on an exception in any app log. Always stops what
# it started.
#
# Usage: ci/smoke-demo.sh <DemoFolder>   (for example ci/smoke-demo.sh Demo4-Bulk)
#
# Run from anywhere; the script changes to the repo root. Needs Dapr initialized: Redis on
# localhost:6379 is the pub/sub broker of every demo. Demo8-Outbox also needs PostgreSQL on
# localhost:5432, which `dapr init` doesn't start: this script starts a pinned postgres image
# and stops it again.
set -euo pipefail

# Job control puts the background `dapr run` in its own process group, so the EXIT trap
# can kill the group (dapr, daprd and the apps) even when `dapr stop` can't.
set -m

if [[ $# -ne 1 ]]; then
  echo "Usage: $0 <DemoFolder>" >&2
  exit 2
fi

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"
demo="${1%/}"
run_file="$demo/dapr.yaml"
if [[ ! -f "$run_file" ]]; then
  echo "No $run_file. Pass one of the Demo<N>-<Name> folders." >&2
  exit 2
fi

postgres_image="postgres:17.6" # same tag as the outbox scene in .demo/4-pubsub-advanced.json
postgres_name="smoke-postgres-$$"
broker_port=6379 # Redis, the pub/sub broker in <demo>/Resources
log="$root/smoke-$demo.log"
run_pid=""
started_postgres=""
created_secrets=""

cleanup() {
  local code=$?
  trap - EXIT
  dapr stop -f "$run_file" >/dev/null 2>&1 || true
  if [[ -n "$run_pid" ]]; then
    kill -TERM -- "-$run_pid" 2>/dev/null || true
    for _ in 1 2 3 4 5 6 7 8 9 10; do
      kill -0 "$run_pid" 2>/dev/null || break
      sleep 1
    done
    kill -KILL -- "-$run_pid" 2>/dev/null || true
    wait "$run_pid" 2>/dev/null || true
  fi
  # When a sidecar fails to start, `dapr run` exits and can leave the app it started behind
  # (it runs in its own process group), so sweep up anything launched from this demo folder
  # of this checkout. Nothing outside "$root/$demo" is matched.
  pkill -TERM -f "$root/$demo/.*/bin/" 2>/dev/null || true
  pkill -TERM -f "daprd.*$root/$demo" 2>/dev/null || true
  if [[ -n "$started_postgres" ]]; then
    docker stop "$postgres_name" >/dev/null 2>&1 || true
  fi
  if [[ -n "$created_secrets" ]]; then
    rm -f "$created_secrets"
  fi
  if [[ $code -ne 0 && -f "$log" ]]; then
    echo "--- dapr run output (last 200 lines) ---" >&2
    tail -n 200 "$log" >&2 || true
  fi
  exit $code
}
trap cleanup EXIT
trap 'exit 143' TERM
trap 'exit 130' INT

port_open() { (exec 3<>"/dev/tcp/127.0.0.1/$1") 2>/dev/null; }

# Values from the run file: `ports` lists every port, `app_port <appID>` and `dapr_port <appID>`
# look one app up.
ports() { awk '$1 ~ /^(appPort|daprHTTPPort):$/ {print $2}' "$run_file"; }
app_field() { awk -v id="$1" -v field="$2" '
  $1 == "-" && $2 == "appID:" { current = $3 }
  $1 == field ":" && current == id { print $2 }' "$run_file"; }
app_port() { app_field "$1" appPort; }
dapr_port() { app_field "$1" daprHTTPPort; }
app_ids() { awk '$2 == "appID:" {print $3}' "$run_file"; }

fail() { echo "$*" >&2; exit 1; }

# Fail fast when `dapr run` has exited or a sidecar died (for example on a broken component
# file; `dapr run` keeps running then): nothing would ever show up in the log or on a port.
require_running() {
  if ! kill -0 "$run_pid" 2>/dev/null; then
    fail "dapr run exited before the demo was ready (while $1)."
  fi
  if grep -qF 'level=fatal' "$log"; then
    fail "A Dapr sidecar stopped with a fatal error (while $1). See the output below."
  fi
}

wait_healthy() {
  local app="$1" port deadline=$((SECONDS + 120)) code
  port="$(dapr_port "$app")"
  while true; do
    require_running "waiting for the $app sidecar"
    code="$(curl -s -o /dev/null -w '%{http_code}' --max-time 5 "http://localhost:${port}/v1.0/healthz" || true)"
    [[ "$code" =~ ^2[0-9][0-9]$ ]] && return 0
    ((SECONDS < deadline)) || fail "Timed out waiting for the $app sidecar on port ${port}."
    sleep 1
  done
}

# wait_log <app> <text> [timeout]: waits for "== APP - <app> == <text>" (fixed text) in the dapr run output.
wait_log() {
  local app="$1" text="$2" deadline=$((SECONDS + ${3:-60}))
  while true; do
    if grep -qF -- "== APP - $app == $text" "$log"; then
      echo "ok: $app logged: $text"
      return 0
    fi
    require_running "waiting for $app to log: $text"
    ((SECONDS < deadline)) || fail "Timed out waiting for $app to log: $text"
    sleep 1
  done
}

# wait_log_re <app> <extended regex> [timeout]: same, with a regular expression.
wait_log_re() {
  local app="$1" pattern="$2" deadline=$((SECONDS + ${3:-60}))
  while true; do
    if grep -qE -- "== APP - $app == $pattern" "$log"; then
      echo "ok: $app logged a line matching: $pattern"
      return 0
    fi
    require_running "waiting for $app to log: $pattern"
    ((SECONDS < deadline)) || fail "Timed out waiting for $app to log a line matching: $pattern"
    sleep 1
  done
}

# post <app> <endpoint> <json> <expected status>
post() {
  local app="$1" endpoint="$2" body="$3" expected="$4" status
  status="$(curl -sS -o /dev/null -w '%{http_code}' -X POST "http://localhost:$(app_port "$app")${endpoint}" \
    -H "Content-Type: application/json" -d "$body")"
  [[ "$status" == "$expected" ]] || fail "POST $app$endpoint returned $status, expected $expected."
  echo "ok: POST $app$endpoint -> $status"
}

new_id() { python3 -c 'import uuid; print(uuid.uuid4())'; }
message() { printf '{"id": "%s", "timeStamp": "%s"}' "$1" "$(date -u +%Y-%m-%dT%H:%M:%SZ)"; }
typed_message() { printf '{"id": "%s", "timeStamp": "%s", "type": "%s", "amount": %s}' "$1" "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$2" "${3:-0}"; }

for port in $(ports); do
  if port_open "$port"; then
    fail "Something already listens on port ${port}. Stop it first (dapr stop -f $run_file)."
  fi
done
port_open "$broker_port" || fail "Nothing listens on port ${broker_port}. The pub/sub broker is Redis (dapr init starts it)."

# Demo-specific setup.
case "$demo" in
  Demo1-Declarative)
    # The local secret store component loads this git-ignored file. The devcontainer creates it too.
    secrets="$demo/Resources/secrets.json"
    if [[ ! -f "$secrets" ]]; then
      cp "$demo/Resources/secrets.json.example" "$secrets"
      created_secrets="$root/$secrets"
    fi
    ;;
  Demo8-Outbox)
    # The outbox needs a transactional state store. See $demo/Resources/state.yaml.
    port_open 5432 && fail "Something already listens on port 5432. The outbox demo needs PostgreSQL there."
    docker run -d --rm --name "$postgres_name" -e POSTGRES_PASSWORD=postgres123 -p 5432:5432 "$postgres_image" >/dev/null
    started_postgres=1
    deadline=$((SECONDS + 60))
    until docker exec "$postgres_name" pg_isready -h 127.0.0.1 -U postgres >/dev/null 2>&1; do
      ((SECONDS < deadline)) || fail "Timed out waiting for PostgreSQL."
      sleep 1
    done
    ;;
  Demo[1-7]-*) ;;
  *) fail "No smoke scenario for $demo." ;;
esac

for project in "$demo"/*/*.csproj; do
  dotnet build "$project" --nologo -v q
done

dapr run -f "$run_file" >"$log" 2>&1 &
run_pid=$!

for app in $(app_ids); do
  # The streaming receiver never listens on its app port (it has no app.Run()), so its sidecar
  # never reports healthy. The scenario below waits for its subscription instead.
  [[ "$demo" == "Demo3-Streaming" && "$app" == "receiver" ]] && continue
  wait_healthy "$app"
done

case "$demo" in
  Demo1-Declarative)
    # declarative.http: publish JSON and publish bytes.
    id="$(new_id)"
    post sender /send "$(message "$id")" 202
    wait_log receiver "Received message $id."
    id="$(new_id)"
    post sender /sendasbytes "$(message "$id")" 202
    wait_log receiver "Received message $id."
    ;;
  Demo2-Programmatic)
    id="$(new_id)"
    post sender /send "$(message "$id")" 202
    wait_log receiver "Received message $id via programmatic subscription."
    ;;
  Demo3-Streaming)
    # The receiver subscribes at startup and drops the subscription after 30 seconds, so
    # send as soon as the subscription exists.
    deadline=$((SECONDS + 60))
    until grep -qF "Subscribing to pubsub 'demo3-pubsub' topic 'incoming-messages-streaming'" "$log"; do
      require_running "waiting for the streaming subscription"
      ((SECONDS < deadline)) || fail "Timed out waiting for the streaming subscription."
      sleep 1
    done
    id="$(new_id)"
    post sender /send "$(message "$id")" 202
    wait_log_re receiver "Received \{\"id\":\"$id\".*\} via streaming subscription\\."
    ;;
  Demo4-Bulk)
    # bulk.http: three messages in one request. receiver1 gets them one by one,
    # receiver2 gets them as a bulk.
    id1="$(new_id)"; id2="$(new_id)"; id3="$(new_id)"
    post sender /send "[$(message "$id1"), $(message "$id2"), $(message "$id3")]" 202
    wait_log receiver1 "Received message $id1."
    wait_log receiver1 "Received message $id2."
    wait_log receiver1 "Received message $id3."
    wait_log_re receiver2 'Received [0-9]+ messages\.'
    ;;
  Demo5-CloudEvents)
    id="$(new_id)"
    post sender /send "$(message "$id")" 201
    wait_log receiver "Received CloudEvent of type: com.dapr.event.sent from source: sender."
    wait_log_re receiver "Message received with ID: $id at .*\\."
    id="$(new_id)"
    post sender /sendwithmetadata "$(message "$id")" 202
    wait_log receiver "Received CloudEvent of type: special.type from source: sender."
    wait_log_re receiver "Message received with ID: $id at .*\\."
    ;;
  Demo6-Routing)
    # routing.http: type1 goes to receiver1, type2 to receiver2 and type1 with amount > 10
    # to the large amount handler of receiver1.
    id="$(new_id)"
    post sender /send "$(typed_message "$id" dapr.demo.type1)" 202
    wait_log receiver1 "Type1 - Received message $id: dapr.demo.type1."
    id="$(new_id)"
    post sender /send "$(typed_message "$id" dapr.demo.type2)" 202
    wait_log receiver2 "Type2 - Received message $id: dapr.demo.type2."
    id="$(new_id)"
    post sender /send "$(typed_message "$id" dapr.demo.type1 100)" 202
    wait_log receiver1 "Large amount - Received message $id: dapr.demo.type1."
    ;;
  Demo7-Resiliency)
    id="$(new_id)"
    post sender /send "$(message "$id")" 201
    wait_log receiver "Received message $id."
    ;;
  Demo8-Outbox)
    # outbox.http: /save writes the state and the outbox publishes the change to the receiver.
    id="$(new_id)"
    post sender /save "$(message "$id")" 201
    wait_log sender "State transaction executed $id."
    wait_log receiver "Received message $id."
    ;;
esac

# An exception in an app doesn't have to break the request above, so check the logs too.
errors="$(grep -E '== APP - [^=]+ == (fail:|crit:|.*(Exception|Unhandled))' "$log" || true)"
if [[ -n "$errors" ]]; then
  echo "Found an exception in an app log:" >&2
  echo "$errors" >&2
  exit 1
fi

echo "smoke-demo $demo OK"
