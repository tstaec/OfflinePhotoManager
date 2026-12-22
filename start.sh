#!/usr/bin/env bash
set -Eeuo pipefail

root_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
web_dir="$root_dir/src/OfflinePhotoManager.Web"

for command_name in dotnet npm; do
  if ! command -v "$command_name" >/dev/null 2>&1; then
    printf 'Required command not found: %s\n' "$command_name" >&2
    exit 1
  fi
done

if [[ ! -d "$web_dir/node_modules" ]]; then
  printf 'Frontend dependencies are missing. Run: npm --prefix "%s" install\n' "$web_dir" >&2
  exit 1
fi

dotnet run \
  --project "$root_dir/src/OfflinePhotoManager.Api" \
  --urls http://127.0.0.1:5000 &
api_pid=$!

npm --prefix "$web_dir" start &
web_pid=$!

cleanup() {
  local exit_status=$?
  trap - EXIT INT TERM

  for process_id in "$web_pid" "$api_pid"; do
    if kill -0 "$process_id" 2>/dev/null; then
      kill "$process_id" 2>/dev/null || true
    fi
  done

  wait "$web_pid" 2>/dev/null || true
  wait "$api_pid" 2>/dev/null || true
  exit "$exit_status"
}

trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

printf 'API: http://127.0.0.1:5000\n'
printf 'Web: http://localhost:4200\n'
printf 'Press Ctrl+C to stop both services.\n'

wait -n "$api_pid" "$web_pid"
