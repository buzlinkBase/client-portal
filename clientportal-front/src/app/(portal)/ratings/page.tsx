import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { P, can } from "@/lib/permissions";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { RatingsView } from "./ratings-view";

export default async function RatingsPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !can(session.user, P.ratingsSubmit)) redirect("/");
  return <RatingsView />;
}
