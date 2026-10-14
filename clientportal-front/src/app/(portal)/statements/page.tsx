import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { P, can } from "@/lib/permissions";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { StatementView } from "./statement-view";

export default async function StatementPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !can(session.user, P.invoicesView)) redirect("/");
  return <StatementView canDownload={can(session.user, P.invoicesDownload)} />;
}
