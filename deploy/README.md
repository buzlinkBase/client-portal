# Deploying the Client Portal (two droplets)

```
browser ──https──> portal.<domain>      (web droplet:  Caddy -> front:3300)
   │                     │ server-side calls, X-Forwarded-For = visitor
   │                     v
   └──wss (live hub)──> portal-api.<domain>  (API droplet: Caddy 172.30.0.10 -> api:8080)
HRIS (ingest, agency) ──https──┘
```

`.github/workflows/deploy.yml` runs on every push to `main`. It tests, builds and pushes only the side whose folder changed, then
SSHes into that side's droplet and restarts it. **Actions > main-deploy > Run workflow** deploys both. Database migrations are
**not** run by CI: apply them yourself before the deploy that needs them.

## 1. GitHub settings (repo > Settings > Secrets and variables > Actions)

| Kind | Name | Value |
|---|---|---|
| Secret | `DOCKERHUB_USERNAME`, `DOCKERHUB_TOKEN` | Same as hrms-api / tenantstore |
| Secret | `API_DROPLET_HOST` | API droplet's IP |
| Secret | `FRONT_DROPLET_HOST` | Web droplet's IP |
| Secret | `DROPLET_USER` | SSH user on both droplets (must be able to run `docker`) |
| Secret | `DROPLET_SSH_KEY` | Private key whose public half is in both droplets' `~/.ssh/authorized_keys` |
| Variable | `PORTAL_HUB_URL` | `https://portal-api.<domain>` — baked into the web app's Content-Security-Policy at build time; changing it needs a rebuild (Run workflow) |

## 2. One-time setup on each droplet

Install Docker (with the compose plugin), point a DNS A record at the droplet, and open only 22/80/443 in the firewall.

**API droplet**

```
sudo mkdir -p /opt/clientportal-api && sudo chown $USER /opt/clientportal-api
# copy deploy/api/docker-compose.yml and deploy/api/Caddyfile here
cp clientportal-api/.env.example /opt/clientportal-api/.env   # then fill it in
```

- In `Caddyfile`: set the API domain and replace `WEB_DROPLET_PUBLIC_IP` with the web droplet's public IP.
- In `.env`, besides the values in `.env.example`:
  - `Portal__TrustedProxies__0=172.30.0.10` (the Caddy container; fixed in docker-compose.yml)
  - `Portal__PortalBaseUrl` and `Cors__Origins__0` = `https://portal.<domain>`
  - `ConnectionStrings__PortalConnection` → your MySQL (managed DB or the existing DB server; allow this droplet in its firewall)
  - `RabbitMqSettings__Uri` → the broker Notification Service uses (reach it over the DO VPC if they share one)
- Then `docker compose up -d`.

**Web droplet**

```
sudo mkdir -p /opt/clientportal-front && sudo chown $USER /opt/clientportal-front
# copy deploy/front/docker-compose.yml and deploy/front/Caddyfile here
cp clientportal-front/.env.example /opt/clientportal-front/.env   # then fill it in
```

- In `Caddyfile`: set the portal domain.
- In `.env`: `PORTAL_API_URL=https://portal-api.<domain>`, `SESSION_SECRET` (`openssl rand -base64 32`), `COOKIE_SECURE=true`,
  `PORTAL_HUB_URL=https://portal-api.<domain>`, `HRIS_APP_URL` (optional).
- Then `docker compose up -d`.

Run the first deploy (Run workflow) after both droplets are set up; until then the CI deploy step has nothing to restart.

## 3. Values that must agree across systems

| Where | Setting | Must equal |
|---|---|---|
| AuthApi | `PortalAuth:ServiceKey` | API `.env` `ClientAuth__ServiceKey` |
| AuthApi | `PortalAuth:PortalUrl` | `https://portal.<domain>` (password-reset links) |
| HRIS > Client Portal > Portal Connection | API address | `https://portal-api.<domain>` |
| GitHub variable `PORTAL_HUB_URL` | | web `.env` `PORTAL_HUB_URL` |

## Rolling back

Every image is also tagged with its commit sha. On the droplet, set the service's `image:` to `jhoncee2018/clientportal-api:<sha>`
(or `clientportal-front:<sha>`) and `docker compose up -d`; put `:latest` back once a fixed commit is deployed.
