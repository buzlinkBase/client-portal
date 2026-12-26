import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { ManpowerView } from "./manpower-view";

export default async function ManpowerPage() {
  await requireUser(P.manpowerRequest);
  return <ManpowerView />;
}
