#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo_root="${1:-$(cd "$script_dir/.." && pwd)}"

worker_root="$repo_root/workers/faster-whisper-cli"
requirements_path="$worker_root/requirements.txt"
venv_root="$repo_root/.venv"
venv_python="$venv_root/bin/python"
stamp_path="$venv_root/.whishper-worker-requirements.sha256"

if [[ ! -f "$requirements_path" ]]; then
    echo "Worker requirements file was not found at $requirements_path." >&2
    exit 1
fi

if [[ -n "${WHISHPER_DESKTOP_PYTHON:-}" ]]; then
    echo "WHISHPER_DESKTOP_PYTHON is set; skipping workspace Python bootstrap."
    exit 0
fi

find_python() {
    local candidate
    local python_info
    for candidate in python3 python; do
        if ! command -v "$candidate" >/dev/null 2>&1; then
            continue
        fi

        if python_info="$("$candidate" - "$candidate" <<'PY'
import shutil
import sys

command = sys.argv[1]
if sys.version_info >= (3, 10):
    print(f"{command}|{shutil.which(command) or command}|{sys.version_info.major}.{sys.version_info.minor}")
    raise SystemExit(0)

raise SystemExit(1)
PY
        )"; then
            echo "$python_info"
            return 0
        fi
    done

    return 1
}

hash_file() {
    if command -v shasum >/dev/null 2>&1; then
        shasum -a 256 "$1" | awk '{print $1}'
    elif command -v sha256sum >/dev/null 2>&1; then
        sha256sum "$1" | awk '{print $1}'
    else
        echo "Neither shasum nor sha256sum was found." >&2
        exit 1
    fi
}

test_venv_python() {
    [[ -x "$venv_python" ]] && "$venv_python" -c "import sys; print(sys.executable)" >/dev/null 2>&1
}

requirements_hash="$(hash_file "$requirements_path")"
existing_hash=""
if [[ -f "$stamp_path" ]]; then
    existing_hash="$(tr -d '\r\n' < "$stamp_path")"
fi

if test_venv_python && [[ "$existing_hash" == "$requirements_hash" ]]; then
    echo "Python worker environment is up to date."
    exit 0
fi

if ! test_venv_python; then
    python_info="$(find_python || true)"
    if [[ -z "$python_info" ]]; then
        cat >&2 <<'EOF'
Python 3.10 or newer was not found. Install Python from https://www.python.org/downloads/macos/
or set WHISHPER_DESKTOP_PYTHON to an existing interpreter before running dotnet run.
EOF
        exit 1
    fi

    python_command="${python_info%%|*}"
    python_rest="${python_info#*|}"
    python_executable="${python_rest%%|*}"
    python_version="${python_info##*|}"
    echo "Creating Python worker environment with $python_executable ($python_version)..."
    "$python_command" -m venv "$venv_root"
fi

echo "Installing Python worker dependencies from $requirements_path..."
"$venv_python" -m pip install --upgrade pip
"$venv_python" -m pip install -r "$requirements_path"

printf '%s\n' "$requirements_hash" > "$stamp_path"
echo "Python worker environment is ready at $venv_root."
