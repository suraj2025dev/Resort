# Deploying God Valley Resort to the VPS

The site runs as a Docker container named `resort` in `/opt/apps/resort`, on the existing `shared-network`, with its own database on the `shared-postgres` container. It listens on `127.0.0.1:5080`; the reverse proxy sends `resort.nephoenix.com` there (a proxy container on `shared-network` can use `http://resort:8080` instead).

| Path on the VPS | What it holds |
|---|---|
| `/opt/apps/resort/releases/<time>-<commit>` | Each deployed build. The last 5 are kept. |
| `/opt/apps/resort/current` | Link to the live release. |
| `/opt/apps/resort/compose.yml` | The container definition (copied from `deploy/compose.yml`). |
| `/opt/apps/resort/resort.env` | Settings, written from GitHub secrets on each deploy. |
| `/opt/apps/resort/data/uploads` | Uploaded pictures. Back up with the database. |
| `/opt/apps/resort/data/chat` | Photos and videos from customer chats. Private: no proxy may serve this folder. Back up with the database. |
| `/opt/apps/resort/data/keys` | Keys for login cookies and booking links. |

## One-time setup

1. **SSH key for the deploy user.** On your computer:
   ```bash
   ssh-keygen -t ed25519 -f ~/.ssh/resort_deploy -N "" -C resort-github-deploy
   ssh-copy-id -i ~/.ssh/resort_deploy.pub deploy@194.164.149.237
   ```
   The `deploy` user must be able to run `docker` and write to `/opt/apps/resort`:
   ```bash
   sudo mkdir -p /opt/apps/resort && sudo chown deploy: /opt/apps/resort
   sudo usermod -aG docker deploy
   ```
2. **GitHub secrets** (repository *Settings > Secrets and variables > Actions*):
   - `VPS_SSH_KEY`: contents of `~/.ssh/resort_deploy` (the private key)
   - `RESORT_DB_PASSWORD`: a new password for the site's own database user. The first deploy creates the `resort` user and database on `shared-postgres`.
   - `RESORT_ADMIN_PASSWORD`: password for the first `admin` login
   - Optional: `SMTP_HOST`, `SMTP_USERNAME`, `SMTP_PASSWORD` for booking emails

   Passwords can't contain quote characters (`'` or `"`).
3. **Reverse proxy and HTTPS.** Point the DNS A record for `resort.nephoenix.com` at the VPS. If Nginx runs on the host, use `deploy/nginx-resort.conf`:
   ```bash
   sudo cp nginx-resort.conf /etc/nginx/sites-available/resort
   sudo ln -s /etc/nginx/sites-available/resort /etc/nginx/sites-enabled/resort
   sudo nginx -t && sudo systemctl reload nginx
   sudo certbot --nginx -d resort.nephoenix.com --redirect
   ```
   Blazor needs WebSockets, so any proxy must pass `Upgrade`/`Connection` headers.

## Deploy

*Actions > Deploy to VPS > Run workflow.* It runs the tests, builds, uploads a new release, creates the database the first time, restarts the container and checks the site answers. If the new build doesn't start, it switches back to the previous one and the run fails with the container log.

After the first deploy, sign in at `https://resort.nephoenix.com/Account/Login` as `admin`, change the password from *Profile*, then delete the `RESORT_ADMIN_PASSWORD` secret.

## Day to day

- Logs: `cd /opt/apps/resort && docker compose logs -f`
- Restart: `cd /opt/apps/resort && docker compose restart`
- Database backup: `docker exec shared-postgres pg_dump -U <postgres-user> resort | gzip > resort-$(date +%F).sql.gz`
- Pictures and chat files backup: `tar czf uploads-$(date +%F).tgz -C /opt/apps/resort/data uploads chat`
