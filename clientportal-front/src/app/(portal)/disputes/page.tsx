import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { P, can } from "@/lib/permissions";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { DisputesView } from "./disputes-view";

export default async function DisputesPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !can(session.user, P.disputesView)) redirect("/");
  return <DisputesView canReply={can(session.user, P.disputesCreate)} />;
}
