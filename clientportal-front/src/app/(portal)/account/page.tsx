import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { AccountView } from "./account-view";

export default async function AccountPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session) redirect("/login");
  const clientName = session.clients.find((c) => c.id === session.user.clientId)?.name ?? "";
  return <AccountView me={session.user} clientName={clientName} />;
}
