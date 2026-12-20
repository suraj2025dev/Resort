# Deploying God Valley Resort to a VPS

Target: a fresh **Ubuntu 24.04** VPS (1 GB RAM is enough to start, 2 GB is comfortable), with a domain whose DNS A record points at the server.

The site runs as a systemd service (`godvalley`) on `127.0.0.1:5000`, behind Nginx with a free Let's Encrypt certificate. PostgreSQL runs on the same server.

| Path on the server | What it holds |
|---|---|
| `/opt/godvalley/releases/<time>` | Each deployed build. The last 5 are kept. |
| `/opt/godvalley/current` | Link to the live release. |
| `/etc/godvalley/godvalley.env` | Settings: database password, SMTP, admin seed, site URL. |
| `/var/lib/godvalley/uploads` | Uploaded pictures. Back up with the database. |
| `/var/lib/godvalley/keys` | Keys for login cookies and booking links. |

## 1. Set up the server (once)

On your computer, make a key the deploys will use:
```bash
ssh-keygen -t ed25519 -f ~/.ssh/godvalley_deploy -N "" -C godvalley-deploy
scp -r deploy ~/.ssh/godvalley_deploy.pub root@<server-ip>:/root/
```
On the server:
```bash
sudo bash /root/deploy/setup-server.sh <domain> <your-email> '<first-admin-password>' /root/godvalley_deploy.pub
```
This installs the .NET 10 runtime, PostgreSQL, Nginx and Certbot, creates the database with a random password, the service, the Nginx site, the firewall rules and the HTTPS certificate.

## 2. Deploy

**From GitHub (recommended).** In the repository, open *Settings > Secrets and variables > Actions* and add:
- `VPS_HOST`: the server's IP or hostname
- `VPS_SSH_KEY`: the contents of `~/.ssh/godvalley_deploy` (the private key)
- `VPS_PORT`: only if SSH isn't on port 22

Then *Actions > Deploy to VPS > Run workflow*. It runs the tests, builds, uploads, restarts and checks the site answers. If the new build doesn't start, it switches back to the previous one.

**From your computer** (needs the .NET 10 SDK and rsync):
```bash
ssh-add ~/.ssh/godvalley_deploy
deploy/deploy.sh godvalley@<server-ip>
```

## 3. After the first deploy

1. Open `https://<domain>/Account/Login` and sign in as `admin` with the password from step 1. Change it from *Profile*.
2. Remove the seed password: `sudo sed -i 's/^Seed__AdminPassword=.*/Seed__AdminPassword=/' /etc/godvalley/godvalley.env`
3. Fill in the `Smtp__*` lines in `/etc/godvalley/godvalley.env` so booking emails are sent, then `sudo systemctl restart godvalley`.

## Day to day

- Logs: `sudo journalctl -u godvalley -f`
- Restart: `sudo systemctl restart godvalley`
- Database backup: `sudo -u postgres pg_dump godvalley | gzip > godvalley-$(date +%F).sql.gz`
- Pictures backup: `sudo tar czf uploads-$(date +%F).tgz -C /var/lib/godvalley uploads`
