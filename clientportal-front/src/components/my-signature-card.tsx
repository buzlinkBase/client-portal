"use client";

import { EditOutlined } from "@ant-design/icons";
import { Alert, Button, Spin } from "antd";
import { useState } from "react";
import { SignatureDialog } from "@/components/signature-dialog";
import { SignatureImage } from "@/components/signature-image";
import { HttpError } from "@/lib/http";
import { useMySignature } from "@/lib/queries";

/** The signature the person approves bills with. */
export function MySignatureCard() {
  const { data, isLoading, isError, error, refetch } = useMySignature();
  const [open, setOpen] = useState(false);
  // Bills are not this person's to approve: the agency switched them off, or the account is not a client user's.
  if (error instanceof HttpError && error.status === 403) return null;
  return (
    <section className="cp-card p-4 sm:p-6">
      <h2 className="m-0 mb-1 text-base font-semibold">My signature</h2>
      <p className="m-0 mb-4 text-sm text-gray-500">Put on a bill when you approve it. Changing it doesn&apos;t change the bills you already approved.</p>
      {isLoading ? (
        <Spin />
      ) : isError ? (
        <Alert type="error" showIcon title="Your signature could not be loaded." action={<Button onClick={() => void refetch()}>Try again</Button>} />
      ) : (
        <div className="flex max-w-md flex-col items-start gap-3">
          {data?.image ? (
            <div className="w-full">
              <SignatureImage image={data.image} name="you" />
            </div>
          ) : null}
          <Button icon={<EditOutlined />} onClick={() => setOpen(true)}>
            {data?.image ? "Change signature" : "Add signature"}
          </Button>
        </div>
      )}
      {open ? <SignatureDialog title="My signature" okText="Save" intro="Draw your signature, or upload a picture of it." onClose={() => setOpen(false)} /> : null}
    </section>
  );
}
