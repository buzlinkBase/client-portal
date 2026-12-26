import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { DtrVerificationView } from "./dtr-verification-view";

export default async function DtrVerificationPage() {
  const me = await requireUser(P.timeLogsView);
  return <DtrVerificationView me={me} />;
}
