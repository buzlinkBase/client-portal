# Client Portal (web)

Next.js app for a client's own staff: time logs and sign-off, invoices and payments, disputes, statements, guard documents, notices,
ratings and manpower requests. It talks only to the Client Portal API, through its own server.

## How it is kept safe

- People sign in at Client Admin (the `client-shell` repo), which also has users, roles, the activity log and passwords. This app reads the
  same session through `@onepunch/client-core`; its old addresses for those pages redirect there.
- The browser never sees an API token. The tokens are in an encrypted, `httpOnly`, `SameSite=Strict` cookie; the app's
  server (`/api/bff`, `/api/download`, `/api/upload`) adds the token and refreshes it.
- A page works for the client it was made for. After a switch to another client in another tab its requests are refused and it reloads.
- The proxy forwards only a short list of API areas, rejects odd paths, and refuses state-changing requests that lack the app's own
  request header (CSRF).
- Downloads are served with `nosniff` and a locked-down content policy, so an uploaded file is never run as a page.
- Pages only show what a user's permissions allow, but the API makes the real decision.

## Run

```
cp .env.example .env     # the shared values must equal Client Admin's
pnpm install             # needs ../../client-shell beside this repo (its packages are used from there)
pnpm dev                  # http://localhost:3300
pnpm build && pnpm start
```

Behind a reverse proxy, forward the real client address in `X-Forwarded-For` (the API's rate limits use it) and serve the app over
https. Keep `COOKIE_SECURE=true` in production. Changing `SESSION_SECRET` signs everyone out, and it must change in every client app at once.

## Docker

`docker build --build-context client-shell=../../client-shell -t client-portal .` then run with the environment variables above. The image runs as a non-root user on port 3300.
