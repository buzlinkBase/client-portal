// Stand-ins for Tenant Service and the portal's API, just enough for the first screens. The rules are tested in those services.
import { createServer } from "node:http";

const CLIENT = "11111111-1111-4111-8111-000000000001";
const OTHER = "11111111-1111-4111-8111-000000000002";
const client = (clientEntityId, clientName, apps) => ({
  clientEntityId, clientName, apps, tenantId: "11111111-1111-4111-8111-000000000009", tenantName: "Agency", status: "Active", isActive: true,
  roles: ["Viewer"], permissions: [],
});
const ANSWERS = {
  "/health": { ok: true },
  "/api/v1/client-shell/me": { clients: [client(CLIENT, "North Mall", ["clientportal", "patrol"]), client(OTHER, "South Mall", ["patrol"])] },
  "/api/v1/portal/me": {
    id: "portal-user", clientId: CLIENT, email: "ana@client.test", fullName: "Ana Cruz", isClientAdmin: false,
    permissions: ["notices:view", "invoices:view"],
  },
  "/api/v1/portal/notices": [],
  "/api/v1/portal/notifications": { items: [], unread: 0 },
};

createServer((req, res) => {
  const data = ANSWERS[new URL(req.url, "http://x").pathname];
  res.writeHead(data ? 200 : 404, { "content-type": "application/json" });
  res.end(JSON.stringify({ message: data ? "OK" : "Not found.", status: data ? 200 : 404, data: data ?? null }));
}).listen(3497);
