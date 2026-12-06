# VPS Telemetry Worker Deployment (`/opt/universal_downloader`)

Zero-dependency HTTPS-ready telemetry & version-policy proxy for **Universal Media Downloader**.
Holds your Neon PostgreSQL credentials privately on your VPS while accepting only the 4 allowlisted SQL RPC calls (`record_device_heartbeat`, `record_crash_report`, `delete_device_telemetry`, `get_version_policy`) from public Desktop, Android, and CLI apps.

---

## 1. Security Features

- **Zero raw SQL exposure**: Strictly validates single `SELECT <allowed_rpc>(...)` statements with scalar string/UUID/NULL/numeric literals—stacked `;` queries, `DROP`, `SELECT * FROM ...`, comments, and subqueries return `403 Forbidden`.
- **No public DB password**: `NEON_DATABASE_URL` lives exclusively in `/opt/universal_downloader/.env` (`chmod 0600`, owned by non-login user `ud-telemetry`).
- **Built-in protection**: `16 KB` max request cap and per-IP `60 req/min` sliding-window rate limiter.
- **Zero extra dependencies**: Pure Python 3 stdlib—no `pip install` or virtual environment required.

---

## 2. Deploy onto Your VPS in `/opt/universal_downloader`

Upload `deploy/vps_telemetry_worker/` from your local machine to the VPS:

```bash
scp -r deploy/vps_telemetry_worker root@YOUR_VPS_IP:/tmp/ud-worker
```

Then SSH into your VPS and run the installer:

```bash
ssh root@YOUR_VPS_IP
cd /tmp/ud-worker
sudo bash install_vps.sh
rm -rf /tmp/ud-worker
```

`install_vps.sh` creates `/opt/universal_downloader`, writes `/opt/universal_downloader/.env` (prompting securely for your rotated Neon connection string), installs `universal-downloader-telemetry.service` under `systemd`, and starts it on `127.0.0.1:8787`.

Verify locally on the VPS:

```bash
curl -s http://127.0.0.1:8787/health
curl -s http://127.0.0.1:8787/version-policy
```

---

## 3. Enable HTTPS Reverse Proxy

Point an `A` DNS record (e.g. `telemetry.yourdomain.com`) at your VPS IP and open ports `80`/`443`, then pick **one**:

### Option A: Caddy (Automatic HTTPS Certificate)

```bash
sudo apt install -y caddy
sudo cp /path/to/Caddyfile.example /etc/caddy/Caddyfile
# Edit domain name in /etc/caddy/Caddyfile, then:
sudo systemctl reload caddy
```

### Option B: Nginx + Certbot

```bash
sudo apt install -y nginx certbot python3-certbot-nginx
sudo cp /path/to/nginx.conf.example /etc/nginx/sites-available/ud-telemetry
# Edit domain name in /etc/nginx/sites-available/ud-telemetry, then:
sudo ln -sf /etc/nginx/sites-available/ud-telemetry /etc/nginx/sites-enabled/ud-telemetry
sudo nginx -t && sudo systemctl reload nginx
sudo certbot --nginx -d telemetry.yourdomain.com
```

### Option C: Isolated Docker Nginx Gateway on Dedicated Port `8443`
If another container already owns ports `80`/`443` on your VPS, keep Universal Downloader completely isolated on port `8443` using the included `docker-compose.yml` + `nginx-8443.conf`:

```bash
sed -i 's/^HOST=.*/HOST=0.0.0.0/' /opt/universal_downloader/.env
systemctl restart universal-downloader-telemetry
ufw deny 8787/tcp
ufw allow from 172.16.0.0/12 to any port 8787 proto tcp
ufw allow 8443/tcp
cp docker-compose.yml nginx-8443.conf /opt/universal_downloader/
docker compose -f /opt/universal_downloader/docker-compose.yml up -d
```

---

## 4. Connect Universal Downloader Clients

Once `https://telemetry.yourdomain.com:8443/health` returns `{"status": "ok"}`:

1. Set `"telemetry_url": "https://telemetry.yourdomain.com:8443/sql"` in `app_config.json` (and rebuild Desktop/Android releases), **or**
2. Set `NEON_DATABASE_URL=https://telemetry.yourdomain.com:8443/sql` in client `.env` / environment variables.

> **Maintainer Tip:** Keep your own **local `.env`** pointing directly to Neon (`NEON_DATABASE_URL=postgresql://...`) so `python downloader.py --analytics` can still query `v_device_stats` and `v_device_breakdown`, while public apps only talk to `https://telemetry.yourdomain.com:8443/sql`!
