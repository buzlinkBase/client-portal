import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { P, can } from "@/lib/permissions";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { RolesView } from "./roles-view";

export default async function RolesPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !(can(session.user, P.rolesManage) || can(session.user, P.usersAssignRoles))) redirect("/");
  return <RolesView canEdit={can(session.user, P.rolesManage)} />;
}
