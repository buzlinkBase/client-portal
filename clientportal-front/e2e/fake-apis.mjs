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
    permissions: ["notices:view", "invoices:view", "schedule:manage", "manpower:request"],
  },
  "/api/v1/portal/notices": [],
  "/api/v1/portal/notifications": { items: [], unread: 0 },
};

/** One request still waiting and one declined with the company's comment. */
const scheduleRequests = () =>
  [
    { id: "r1", status: "ForApproval", decisionNote: null },
    { id: "r2", status: "Declined", decisionNote: "No relief that week" },
  ].map((r) => ({ ...r, note: null, createdAt: new Date().toISOString(), decidedAtUtc: null, days: 2, people: 1, fromDate: null, toDate: null }));

/** The waiting request: the same guard today and tomorrow. */
const scheduleRequest = () => ({
  id: "r1",
  note: "Cover the gate",
  cells: [0, 1].map((offset) => ({
    employeeId: scheduleGrid().people[0].employeeId,
    name: "Barulo, Romnick",
    payrollDate: scheduleGrid().people[0].days[offset].date,
    timeShiftId: null,
    shiftName: null,
  })),
});

/** A week of one guard from today, as the schedule page asks for it. */
const day = (offset) => new Date(Date.now() + offset * 86_400_000).toLocaleDateString("en-CA");
const scheduleGrid = () => ({
  today: day(0),
  noProperties: false,
  properties: [{ id: "north", name: "North Wing" }],
  shifts: [{ id: "22222222-2222-4222-8222-000000000001", name: "Day shift", startTime: "07:00:00", endTime: "19:00:00" }],
  people: [
    {
      employeeId: "33333333-3333-4333-8333-000000000001", employeeNo: "E-1", name: "Barulo, Romnick", propertyId: "north",
      days: [0, 1, 2, 3, 4, 5, 6].map((offset) => ({ date: day(offset), open: true, shiftName: null, fromDeployment: false, pending: null })),
    },
  ],
});

/** One waiting request for extra guards, and one approved with a guard already deployed. */
const manpowerRequests = () =>
  [
    { id: "m1", status: "Pending", guards: [], reason: "Town fiesta" },
    { id: "m2", status: "Approved", reason: "Year-end sale", guards: [{ employeeId: "g1", name: "Barulo, Romnick", startDate: day(1), endDate: day(2) }] },
  ].map((r) => ({
    ...r, siteId: "north", siteName: "North Wing", kind: "ExtraGuards", fromDate: day(1), toDate: day(2), startTime: null, endTime: null, guardsNeeded: 2,
    permanent: false, details: null, decisionNote: null, createdAt: new Date().toISOString(), position: null, armed: false,
  }));

createServer((req, res) => {
  const { pathname } = new URL(req.url, "http://x");
  let data = ANSWERS[pathname];
  if (pathname === "/api/v1/portal/schedule/grid") data = scheduleGrid();
  if (pathname === "/api/v1/portal/schedule/requests") data = req.method === "POST" ? { requestId: "r1", days: 1, replaced: 0 } : scheduleRequests();
  if (pathname === "/api/v1/portal/schedule/requests/r1") data = req.method === "PUT" ? { requestId: "r1", days: 1, replaced: 0 } : scheduleRequest();
  if (pathname === "/api/v1/portal/manpower") data = manpowerRequests();
  if (pathname === "/api/v1/portal/manpower/m1") data = manpowerRequests()[0];
  if (pathname === "/api/v1/portal/manpower/options") data = { positions: ["Lady guard"] };
  if (pathname === "/api/v1/portal/sites") data = [{ id: "north", name: "North Wing" }];
  res.writeHead(data ? 200 : 404, { "content-type": "application/json" });
  res.end(JSON.stringify({ message: data ? "OK" : "Not found.", status: data ? 200 : 404, data: data ?? null }));
}).listen(3497);
