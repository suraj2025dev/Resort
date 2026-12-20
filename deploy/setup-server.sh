#!/usr/bin/env bash
# One-time setup of a fresh Ubuntu 24.04 VPS for God Valley Resort.
# Run as root on the server:
#   sudo bash setup-server.sh <domain> <email-for-ssl> [admin-password] [deploy-public-key-file]
# Example:
#   sudo bash setup-server.sh godvalley.com.np you@example.com 'S0me-Strong-Pass!' ~/github_deploy.pub
#
# Safe to run again: it keeps the existing database password and settings.
set -euo pipefail

DOMAIN="${1:?Usage: setup-server.sh <domain> <email> [admin-password] [deploy-public-key-file]}"
EMAIL="${2:?Give an email address for the Let's Encrypt certificate}"
ADMIN_PASSWORD="${3:-}"
DEPLOY_KEY_FILE="${4:-}"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if [[ $EUID -ne 0 ]]; then echo "Run this as root (sudo)." >&2; exit 1; fi

echo "==> Installing packages (.NET 10 runtime, PostgreSQL, Nginx, Certbot)"
export DEBIAN_FRONTEND=noninteractive
apt-get update -q
apt-get install -y -q aspnetcore-runtime-10.0 postgresql nginx certbot python3-certbot-nginx ufw rsync

echo "==> Creating the godvalley user and folders"
id godvalley &>/dev/null || useradd --system --create-home --home-dir /home/godvalley --shell /bin/bash godvalley
usermod -aG systemd-journal godvalley
install -d -o godvalley -g godvalley /opt/godvalley /opt/godvalley/releases
install -d -o godvalley -g godvalley -m 750 /var/lib/godvalley /var/lib/godvalley/uploads /var/lib/godvalley/keys
install -d -m 750 -g godvalley /etc/godvalley

if [[ -n "$DEPLOY_KEY_FILE" ]]; then
  install -d -o godvalley -g godvalley -m 700 /home/godvalley/.ssh
  touch /home/godvalley/.ssh/authorized_keys
  grep -qxF "$(cat "$DEPLOY_KEY_FILE")" /home/godvalley/.ssh/authorized_keys || cat "$DEPLOY_KEY_FILE" >> /home/godvalley/.ssh/authorized_keys
  chown godvalley:godvalley /home/godvalley/.ssh/authorized_keys
  chmod 600 /home/godvalley/.ssh/authorized_keys
fi

# The deploy user may restart the site and nothing else as root.
cat > /etc/sudoers.d/godvalley <<'EOF'
godvalley ALL=(root) NOPASSWD: /usr/bin/systemctl restart godvalley, /usr/bin/systemctl status godvalley, /usr/bin/systemctl is-active godvalley
EOF
chmod 440 /etc/sudoers.d/godvalley

ENV_FILE=/etc/godvalley/godvalley.env
if [[ ! -f "$ENV_FILE" ]]; then
  echo "==> Creating the database"
  DB_PASSWORD="$(openssl rand -hex 24)"
  sudo -u postgres psql -v ON_ERROR_STOP=1 -q <<SQL
DO \$\$ BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'godvalley') THEN
    CREATE ROLE godvalley LOGIN PASSWORD '$DB_PASSWORD';
  ELSE
    ALTER ROLE godvalley PASSWORD '$DB_PASSWORD';
  END IF;
END \$\$;
SQL
  sudo -u postgres psql -tAc "SELECT 1 FROM pg_database WHERE datname='godvalley'" | grep -q 1 \
    || sudo -u postgres createdb -O godvalley godvalley

  echo "==> Writing settings to $ENV_FILE"
  cat > "$ENV_FILE" <<EOF
ConnectionStrings__DefaultConnection=Host=localhost;Port=5432;Database=godvalley;Username=godvalley;Password=$DB_PASSWORD
Site__BaseUrl=https://$DOMAIN
DataProtection__KeysPath=/var/lib/godvalley/keys
Storage__UploadsPath=/var/lib/godvalley/uploads
Seed__AdminUserName=admin
Seed__AdminEmail=admin@$DOMAIN
Seed__AdminPassword=$ADMIN_PASSWORD
# Mail server for booking confirmations. While Smtp__Host is empty, emails go to the log.
Smtp__Host=
Smtp__Port=587
Smtp__EnableSsl=true
Smtp__UserName=
Smtp__Password=
Smtp__FromAddress=reservation@$DOMAIN
Smtp__FromName=God Valley Resort
EOF
  chown root:godvalley "$ENV_FILE"
  chmod 640 "$ENV_FILE"
else
  echo "==> $ENV_FILE already exists, keeping it"
fi

echo "==> Installing the systemd service"
install -m 644 "$HERE/godvalley.service" /etc/systemd/system/godvalley.service
systemctl daemon-reload
systemctl enable godvalley

echo "==> Configuring Nginx for $DOMAIN"
SERVER_NAMES="$DOMAIN"
# Add www.<domain> only when its DNS already exists, so the certificate request doesn't fail on it.
if [[ "$DOMAIN" != www.* ]] && getent hosts "www.$DOMAIN" >/dev/null; then SERVER_NAMES="$DOMAIN www.$DOMAIN"; fi
if [[ ! -f /etc/nginx/sites-available/godvalley ]]; then
  sed "s/__DOMAIN__/$SERVER_NAMES/" "$HERE/nginx-godvalley.conf" > /etc/nginx/sites-available/godvalley
fi
ln -sf /etc/nginx/sites-available/godvalley /etc/nginx/sites-enabled/godvalley
rm -f /etc/nginx/sites-enabled/default
nginx -t
systemctl reload nginx

echo "==> Firewall: allow SSH, HTTP and HTTPS"
ufw allow OpenSSH >/dev/null
ufw allow 'Nginx Full' >/dev/null
ufw --force enable >/dev/null

echo "==> HTTPS certificate"
CERT_DOMAINS=()
for d in $SERVER_NAMES; do CERT_DOMAINS+=(-d "$d"); done
if certbot --nginx --non-interactive --agree-tos --redirect -m "$EMAIL" "${CERT_DOMAINS[@]}"; then
  echo "Certificate installed."
else
  echo "!! Certbot failed. Point the domain's DNS A record at this server, then run:"
  echo "   sudo certbot --nginx --redirect -m $EMAIL ${CERT_DOMAINS[*]}"
fi

echo
echo "Server is ready. Deploy the app with deploy/deploy.sh or the 'Deploy to VPS' GitHub Action."
echo "Settings live in $ENV_FILE (edit it, then: sudo systemctl restart godvalley)."
