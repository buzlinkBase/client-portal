import { cookies } from "next/headers";
import { SESSION_COOKIE, openSession } from "@/server/session";

export default async function OverviewPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  return (
    <div className="rounded-xl bg-white p-6">
      <h1 className="m-0 text-xl font-semibold">Welcome{session ? `, ${session.user.fullName}` : ""}</h1>
      <p className="mt-2 text-gray-500">Time records, invoices and payments will appear here as your company&apos;s sections are switched on.</p>
    </div>
  );
}
