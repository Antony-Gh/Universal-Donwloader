#!/usr/bin/env bash
set -euo pipefail

INSTALL_DIR="/opt/universal_downloader"
SERVICE_NAME="universal-downloader-telemetry"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if [[ "${EUID}" -ne 0 ]]; then
  echo "Please run as root (e.g. sudo bash install_vps.sh)" >&2
  exit 1
fi

echo "==> Installing Universal Downloader Telemetry Worker into ${INSTALL_DIR}"

if ! command -v python3 >/dev/null 2>&1; then
  echo "Error: python3 is required on the VPS." >&2
  exit 1
fi

id -u ud-telemetry >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin ud-telemetry

mkdir -p "${INSTALL_DIR}"
install -m 0755 "${SCRIPT_DIR}/worker.py" "${INSTALL_DIR}/worker.py"

if [[ ! -f "${INSTALL_DIR}/.env" ]]; then
  NEON_DSN="${NEON_DATABASE_URL:-}"
  if [[ -z "${NEON_DSN}" ]]; then
    read -r -s -p "Paste your rotated Neon postgresql:// connection string: " NEON_DSN
    echo ""
  fi
  if [[ -z "${NEON_DSN}" ]]; then
    echo "Error: NEON_DATABASE_URL cannot be empty." >&2
    exit 1
  fi
  cat > "${INSTALL_DIR}/.env" <<EOF
NEON_DATABASE_URL=${NEON_DSN}
HOST=127.0.0.1
PORT=8787
RATE_LIMIT_PER_MIN=60
MAX_BODY_BYTES=16384
# Optional: require Authorization: Bearer <token> from clients
# PUBLIC_BEARER_TOKEN=
EOF
fi

chown -R ud-telemetry:ud-telemetry "${INSTALL_DIR}"
chmod 0750 "${INSTALL_DIR}"
chmod 0600 "${INSTALL_DIR}/.env"

install -m 0644 "${SCRIPT_DIR}/universal-downloader-telemetry.service" "/etc/systemd/system/${SERVICE_NAME}.service"
systemctl daemon-reload
systemctl enable --now "${SERVICE_NAME}"

sleep 1
systemctl --no-pager --full status "${SERVICE_NAME}" || true

echo ""
echo "==> Health Check:"
curl -s http://127.0.0.1:8787/health || true
echo ""
echo "==> Next: Configure Caddy or Nginx TLS reverse proxy to forward https://telemetry.yourdomain.com -> 127.0.0.1:8787"
