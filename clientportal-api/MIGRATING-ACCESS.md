# Moving client access to Tenant Service

Until now the portal kept its own users, roles, role assignments and invitations. They now live in Tenant Service (who belongs to a client and
what their roles allow) and Auth Service (invitations and logins). This is the runbook for the one-time move.

**Until a client has been moved, none of its people can sign in.** The new portal asks Tenant Service, which knows nobody yet. Run the move
straight after the deploy, or on a client-by-client basis (see below).

## Before

1. Deploy Tenant Service and Auth Service first. Their changes are additive; nothing changes for HRIS users.
2. Apply the database changes in each service (migrations are yours to write; the descriptions are in the phase notes):
   Tenant Service `Memberships`/`Roles`/`ClientEntities`/`ClientMembershipRoles`, Auth Service `Invitations`, and the portal's
   `ClientUsers` indexes (`(ClientId, Email)` and `(ClientId, AuthUserId)` unique instead of a unique `Email`).
3. Configuration:
   * Portal: `TenantService:Url`, `TenantService:ApiKey` (the same value as Tenant Service's `ApiKeySettings:ApiKey`).
   * Auth Service: `PortalAuth:PortalUrl` (the portal's public address), `PortalAuth:ServiceKey` as before.
4. Deploy the portal.

## The move (agency staff, holding `clientportal:Client:Manage`)

```
POST /api/v1/migration/access                 # dry run: what would move, nothing is sent
POST /api/v1/migration/access?dryRun=false    # move every client of your agency
POST /api/v1/migration/access?clientId={id}&dryRun=false   # or one client at a time
GET  /api/v1/migration/access/verify          # compare old and new, change nothing
```

1. Run the **dry run** and read the warnings.
2. Run the move. For each client it
   * registers the client with Tenant Service,
   * brings over its custom roles and its people with the roles they held (a Client Admin gets the Client Admin role),
   * sends **again, from Auth Service,** every invitation that was still waiting (the old links stop working), and
   * compares what each person could do before with what Tenant Service now says.
3. Read `mismatches` in the report. An empty list means nobody gained or lost a permission. `verify` repeats that comparison at any time.

## What to expect in the warnings

* **A person who held no role** (they could sign in and see nothing) is not brought over, because Tenant Service needs at least one role.
  Give them a role from the users page after the move if they should have access.
* **A permission the portal no longer knows** on a custom role is left out.
* **An inactive last Client Admin** stays active (a client must keep one).
* A person whose waiting invitation had **no role** is not invited again.

The move only adds. It never removes a person or a role, and running it again changes nothing the first run did (nobody is invited twice).

## Afterwards

Once `verify` is clean for every client, the old tables (`ClientRoles`, `ClientRolePermissions`, `ClientUserRoles`, `ClientUserInvites`, and the
`IsClientAdmin` / `IsActive` columns of `ClientUsers`) are no longer read by anything except this move. They can be dropped, together with the
migration endpoints and `AccessMigrationService`, in a later release.
