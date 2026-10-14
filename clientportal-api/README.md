# Client Portal API

ASP.NET (net9.0) API behind the Client Portal: client users sign in to review time logs, receive invoices, pay and dispute; agency
staff (signed in through the HRIS) run billing; other systems push data through an ingestion API.

```
ClientPortal.Domain          entities
ClientPortal.Core            services and rules (no web, no database provider)
ClientPortal.Infrastructure  EF Core (MySQL), file store, AuthApi client, Notification Service sender
ClientPortal.Api             controllers, authentication, rate limits
ClientPortal.Tests           unit tests and in-memory end-to-end tests
```

## Who calls it

| Caller | How it signs in | Reaches |
|---|---|---|
| Client user | Signs in through the platform's AuthApi (portal audience token, validated through its JWKS) | Own company's data, limited by the permissions its admin granted |
| Agency staff | HRIS token (validated through the HRIS AuthApi JWKS) | Administration, billing, operations, by permission (`clientportal:*`) |
| Other system | `X-Api-Key` header | `/api/v1/ingest/*` only |

The three never mix: a client token cannot reach agency endpoints, an API key cannot reach anything but ingestion.

Passwords, lockout, sessions and password-reset links are AuthApi's (`api/v1/portal/auth`); the portal's server is its only caller. A client
token carries only the person's AuthApi account id and a portal audience (`Onepunch.ClientPortal`), which no HRIS service accepts. On every
request the portal looks that account up in its own `ClientUsers` table and takes the client, admin flag and permissions from there, so
a deactivation or a role change applies immediately. Someone who has an HRIS login but no portal user is turned away.

## First run

1. Create the database and set the values in `.env.example` (as environment variables or user secrets).
2. Create the schema with your EF migrations:
   `dotnet ef database update --project ClientPortal.Infrastructure` (set `PORTAL_CONNECTION` to point it at the database).
3. Start the API. In production it refuses to start if the connection string, `AgencyAuth:AuthServiceUrl`, `ClientAuth:ServiceKey` or an
   https `Portal:PortalBaseUrl` is missing. `ClientAuth:ServiceKey` must equal AuthApi's `PortalAuth:ServiceKey`, and AuthApi's
   `PortalAuth:PortalUrl` must be this portal's public address (reset links point there).
4. In the HRIS (user holding `clientportal:Client:Manage`):
   - **Client Portal > Integrations**: create an integration; copy its key (shown once).
   - **Client Portal > Portal Connection**: enter this API's address and the key, and switch it on.
   - **Client Portal > Portal Clients**: clients arrive from the first approved DTR batch. Turn a client on, choose its sections, and
     invite its first administrator. That person invites and grants permissions to the rest of the client's users.
   - **Billing Setup**: enter each client's billing details and contract rates before generating invoices.
5. Check `GET /health` (process is up) and `GET /health/ready` (database answers) from the load balancer.

## Things to know when running it

- **Daily worker.** Payment reminders and guard-document expiry digests run once a day at `Portal:ReminderHour` (Philippine time).
  Every send is logged per invoice/document and step, so a restart or a second server never sends one twice; still, set
  `Portal:RunBackgroundJobs=false` on all but one server.
- **Files.** Uploads are stored under `Storage:Root` (default `App_Data/files`). Back it up with the database, or replace
  `LocalFileStore` with a cloud store behind `IFileStore`.
- **Email.** Every message is published to Notification Service over RabbitMQ (`RabbitMqSettings:Uri`), which sends it; the portal holds no mail
  credentials. A success means the message was handed over, not delivered: bounces are not reported back, and an invoice shows as sent once handed over. With `Email:LogOnly=true` (or no broker in development) messages are only logged.
- **Rate limits.** Sign-in, invite and password-reset: `Portal:AuthRateLimitPerMinute` per client address (default 10). Ingestion:
  `Portal:IngestRateLimitPerMinute` per API key (default 300). Set `Portal:TrustedProxies` to the proxy's address or every request
  appears to come from the proxy.
- **Invoice numbers** come from a strict yearly sequence taken at approval; a voided invoice keeps its number.
- **Pricing** is by recorded hours. Contract rates are never edited; add a new one with a later start date.

## Tests

`dotnet test` runs everything, including end-to-end tests that start the real application in memory (authentication, rate limiting,
security headers, CORS, ingestion). They do not need MySQL or a mail server. What they cannot show is behaviour specific to MySQL
or to your mail server, so run the first-run steps against a real database and a test mailbox before going live.
