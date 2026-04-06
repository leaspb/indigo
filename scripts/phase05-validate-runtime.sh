#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

VALIDATION_SECONDS=60
TEN_SECOND_TARGET=100
MIN_PER_SECOND_TARGET=50
WARMUP_SAMPLES=10
STALL_SECONDS=5
MAX_SAMPLE_WAIT_SECONDS=180

worker_log_file=""
api_log_file=""

cleanup() {
  :
}
trap cleanup EXIT

require_command() {
  if ! command -v "$1" >/dev/null 2>&1; then
    echo "FAIL: required command '$1' is not available" >&2
    exit 1
  fi
}

require_command docker
require_command python3
require_command grep
require_command awk

export INDIGO_DOTNET_ENVIRONMENT=Validation

echo "==> Resetting compose stack"
docker compose down -v >/dev/null 2>&1 || true
rm -f logs/api-*.log logs/worker-*.log

echo "==> Starting compose stack"
docker compose up --build -d

wait_for_state() {
  local service="$1"
  local expected="$2"
  local timeout="${3:-120}"
  local started_at
  started_at="$(date +%s)"

  while true; do
    local container_id
    container_id="$(docker compose ps -q "$service")"
    if [[ -n "$container_id" ]]; then
      local state
      state="$(docker inspect "$container_id" --format "{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}")"
      if [[ "$state" == "$expected" ]]; then
        return 0
      fi
    fi

    if (( "$(date +%s)" - started_at >= timeout )); then
      echo "FAIL: service '$service' did not reach state '$expected' within ${timeout}s" >&2
      docker compose ps
      exit 1
    fi

    sleep 2
  done
}

wait_for_state postgres healthy
wait_for_state redis healthy
wait_for_state indigo-api healthy
wait_for_state indigo-worker running
wait_for_state indigo-ui running

echo "==> Verifying API health from inside the container"
docker compose exec -T indigo-api sh -lc 'wget -qO- http://localhost:8080/api/health >/dev/null'

worker_log_file="$(ls -1t logs/worker-*.log | head -n 1)"
api_log_file="$(ls -1t logs/api-*.log | head -n 1)"

if [[ -z "$worker_log_file" || -z "$api_log_file" ]]; then
  echo "FAIL: expected worker/api log files were not created under ./logs" >&2
  exit 1
fi

query_row_count() {
  docker compose exec -T postgres psql -U postgres -d indigo -t -A -c "SELECT COUNT(*) FROM ticks;" | tr -d '[:space:]'
}

start_row_count="$(query_row_count)"
echo "==> Initial row count: $start_row_count"

declare -a throughput_samples=()
last_seen_total=""
stall_counter=0
sample_deadline=$(( $(date +%s) + MAX_SAMPLE_WAIT_SECONDS ))

target_sample_count=$(( WARMUP_SAMPLES + VALIDATION_SECONDS ))

echo "==> Collecting ${VALIDATION_SECONDS} one-second throughput samples after ${WARMUP_SAMPLES} warm-up samples"
while (( ${#throughput_samples[@]} < target_sample_count )); do
  if (( $(date +%s) >= sample_deadline )); then
    echo "FAIL: timed out waiting for ${target_sample_count} throughput samples" >&2
    exit 1
  fi

  current_sample_count="${#throughput_samples[@]}"

  while IFS='|' read -r rate total; do
    [[ -z "${rate:-}" || -z "${total:-}" ]] && continue
    if [[ -n "$last_seen_total" && "$total" -le "$last_seen_total" ]]; then
      continue
    fi

    last_seen_total="$total"
    throughput_samples+=("$rate")
  done < <(
    python3 - "$worker_log_file" <<'PY'
import re
import sys

pattern = re.compile(r"Current throughput:\s*([0-9]+(?:\.[0-9]+)?)\s*ticks/sec\s*\(total\s+([0-9]+)\)\.")
with open(sys.argv[1], "r", encoding="utf-8") as handle:
    for line in handle:
        match = pattern.search(line)
        if match:
            print(f"{match.group(1)}|{match.group(2)}")
PY
  )

  if grep -q "Unhandled exception" "$worker_log_file" || grep -q "Unhandled exception" "$api_log_file"; then
    echo "FAIL: unhandled exception detected in runtime logs" >&2
    exit 1
  fi

  if (( ${#throughput_samples[@]} == current_sample_count )); then
    stall_counter=$((stall_counter + 1))
  else
    stall_counter=0
  fi

  if (( stall_counter >= STALL_SECONDS )); then
    echo "FAIL: throughput signal stalled for ${STALL_SECONDS}s" >&2
    exit 1
  fi

  sleep 1
done

throughput_samples=("${throughput_samples[@]:$WARMUP_SAMPLES:$VALIDATION_SECONDS}")

metrics_json="$(
python3 - "${throughput_samples[@]}" <<'PY'
import json
import sys

samples = [float(value) for value in sys.argv[1:]]
min_rate = min(samples)
average_rate = sum(samples) / len(samples)
best_window = max(samples)

print(json.dumps({
    "min_rate": min_rate,
    "average_rate": average_rate,
    "best_window": best_window,
    "sample_count": len(samples),
}))
PY
)"

min_rate="$(python3 -c 'import json,sys; print(json.loads(sys.argv[1])["min_rate"])' "$metrics_json")"
average_rate="$(python3 -c 'import json,sys; print(json.loads(sys.argv[1])["average_rate"])' "$metrics_json")"
best_window="$(python3 -c 'import json,sys; print(json.loads(sys.argv[1])["best_window"])' "$metrics_json")"
sample_count="$(python3 -c 'import json,sys; print(json.loads(sys.argv[1])["sample_count"])' "$metrics_json")"

end_row_count="$(query_row_count)"
row_delta=$(( end_row_count - start_row_count ))

sustained_pass="$(python3 -c 'import sys; print("true" if float(sys.argv[1]) >= float(sys.argv[2]) else "false")' "$average_rate" "$MIN_PER_SECOND_TARGET")"
window_pass="$(python3 -c 'import sys; print("true" if float(sys.argv[1]) >= float(sys.argv[2]) else "false")' "$best_window" "$TEN_SECOND_TARGET")"
row_delta_pass="false"
if (( row_delta > 0 )); then
  row_delta_pass="true"
fi

logs_pass="true"
if grep -q "Unhandled exception" "$worker_log_file" || grep -q "Unhandled exception" "$api_log_file"; then
  logs_pass="false"
fi

format_result() {
  if [[ "$1" == "true" ]]; then
    echo "PASS"
  else
    echo "FAIL"
  fi
}

overall_pass="true"
if [[ "$sustained_pass" != "true" || "$window_pass" != "true" || "$row_delta_pass" != "true" || "$logs_pass" != "true" ]]; then
  overall_pass="false"
fi

echo
echo "Phase 05 Runtime Validation"
echo "---------------------------"
echo "Samples collected: $sample_count"
printf 'Min per-second throughput: %.2f ticks/sec\n' "$min_rate"
printf 'Average throughput across validation window: %.2f ticks/sec\n' "$average_rate"
printf 'Best rolling 10-second throughput: %.2f ticks/sec\n' "$best_window"
echo "Row-count delta: $row_delta"
echo "API health: PASS"
echo "60-second sustained threshold (${MIN_PER_SECOND_TARGET} ticks/sec average): $(format_result "$sustained_pass")"
echo "10-second threshold (${TEN_SECOND_TARGET} ticks/sec): $(format_result "$window_pass")"
echo "Unhandled exceptions check: $(format_result "$logs_pass")"
echo "Persisted row growth check: $(format_result "$row_delta_pass")"
echo "Overall result: $(format_result "$overall_pass")"

if [[ "$overall_pass" != "true" ]]; then
  echo "FAIL: validation failed. Inspect docker compose logs and ./logs for details." >&2
  exit 1
fi
