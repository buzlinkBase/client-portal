import { MySignatureCard } from "@/components/my-signature-card";
import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";

/** The signature bills are approved with. The person's profile and password are in Client Admin. */
export default async function SignaturePage() {
  await requireUser(P.invoicesView);
  return (
    <div className="mx-auto max-w-3xl">
      <MySignatureCard />
    </div>
  );
}
