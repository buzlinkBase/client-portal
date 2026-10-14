import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { P, can } from "@/lib/permissions";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { ManpowerView } from "./manpower-view";

export default async function ManpowerPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !can(session.user, P.manpowerRequest)) redirect("/");
  return <ManpowerView />;
}
