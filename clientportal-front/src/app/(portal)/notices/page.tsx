import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { NoticesView } from "./notices-view";

export default async function NoticesPage() {
  await requireUser(P.noticesView);
  return <NoticesView />;
}
