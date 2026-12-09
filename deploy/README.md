# Deploying the Client Portal

```
browser ──https──> portal.<domain>      (web droplet: Caddy -> front:3300)
   │                     │ server-side calls to /api/v1/portal, X-Forwarded-For = visitor
   │                     v
   └──wss (live hub)──> hrms-api        (deployed from `../../api/hrms-api`; hub at /hubs/portal)
```

The portal's API is **hrms-api**: it reads the HRIS tables directly, so there is no separate portal API or database to deploy.
(The old `clientportal-api` was retired.)

`.github/workflows/deploy.yml` runs on every push to `main` that changes `clientportal-front/`. It lints, type-checks, builds and
pushes the web image, then SSHes into the web droplet and restarts it. **Actions > main-deploy > Run workflow** deploys it on demand.

## 1. GitHub settings (repo > Settings > Secrets and variables > Actions)

| Kind | Name | Value |
|---|---|---|
| Secret | `DOCKERHUB_USERNAME`, `DOCKERHUB_TOKEN` | Same as `api/hrms-api` / `api/tenant` |
| Secret | `FRONT_DROPLET_HOST` | Web droplet's IP |
| Secret | `DROPLET_USER` | SSH user on the droplet (must be able to run `docker`) |
| Secret | `FRONT_DROPLET_SSH_KEY` | Private key whose public half is in the droplet's `~/.ssh/authorized_keys` |
| Secret | `PORTAL_HUB_URL` | hrms-api's public address — baked into the web app's Content-Security-Policy at build time; changing it needs a rebuild (Run workflow) |

## 2. One-time setup on the web droplet

Install Docker (with the compose plugin), point a DNS A record at the droplet, and open only 22/80/443 in the firewall.

```
sudo mkdir -p /opt/clientportal-front && sudo chown $USER /opt/clientportal-front
# copy deploy/front/docker-compose.yml and deploy/front/Caddyfile here
cp clientportal-front/.env.example /opt/clientportal-front/.env   # then fill it in
```

- In `Caddyfile`: set the portal domain.
- In `.env`: `PORTAL_API_URL` = hrms-api's public address (the app calls `<it>/api/v1/portal`), `SESSION_SECRET`
  (`openssl rand -base64 32`), `COOKIE_SECURE=true`, `PORTAL_HUB_URL` = the same address, `HRIS_APP_URL` (optional).
- Then `docker compose up -d`.

## 3. Values that must agree across systems

| Where | Setting | Must equal |
|---|---|---|
| AuthApi | `PortalAuth:ServiceKey` | hrms-api `ClientPortal:ServiceKey` |
| hrms-api | `ClientPortal:ApiSigningKey` | web `.env` `PORTAL_SIGNING_KEY` |
| AuthApi | `PortalAuth:PortalUrl` | `https://portal.<domain>` (password-reset links) |
| hrms-api | `ClientPortal:WebOrigins` | `https://portal.<domain>` (lets the browser open the portal hub) |
| GitHub secret `PORTAL_HUB_URL` | | web `.env` `PORTAL_HUB_URL` |

## Rolling back

Every image is also tagged with its commit sha. On the droplet, set the `front` service's `image:` to
`jhoncee2018/clientportal-front:<sha>` and `docker compose up -d`; put `:latest` back once a fixed commit is deployed.

## Shutting down the old API droplet

`clientportal-api` no longer runs anywhere in this repo. On its droplet, `cd /opt/clientportal-api && docker compose down`, then
remove the droplet and its DNS record. In RabbitMQ, delete its queues: they stay bound to events that are still published
(member changes, company purges) and would otherwise fill up with no reader.
