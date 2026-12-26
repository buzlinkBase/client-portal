import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { DocumentsView } from "./documents-view";

export default async function DocumentsPage() {
  await requireUser(P.vaultView);
  return <DocumentsView />;
}
