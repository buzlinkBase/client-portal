import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { PersonnelView } from "./personnel-view";

export default async function PersonnelPage() {
  await requireUser(P.timeLogsView);
  return <PersonnelView />;
}
