"use client";

import { Alert, App, Button, Modal, Spin } from "antd";
import { useState, type ReactNode } from "react";
import { SignatureImage } from "@/components/signature-image";
import { SignaturePad } from "@/components/signature-pad";
import { useMySignature, useSaveMySignature } from "@/lib/queries";

interface Props {
  title: string;
  okText: string;
  intro: ReactNode;
  /** Runs once the signature is saved: signs the bill. Without it, the dialog only sets the signature. */
  onConfirm?: () => Promise<unknown>;
  /** Offers to go on without a signature while the person has none saved. The text of that button. */
  withoutText?: string;
  onClose: () => void;
}

/** Shows the person's own signature, or asks for one, before it is used. Mount it only while it is open. */
export function SignatureDialog({ title, okText, intro, onConfirm, withoutText, onClose }: Props) {
  const { message } = App.useApp();
  const { data, isLoading, isError, refetch } = useMySignature();
  const save = useSaveMySignature();
  const [replacing, setReplacing] = useState(false);
  const [drawn, setDrawn] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const saved = data?.image ?? null;
  const usesSaved = !!saved && !replacing;

  function replace(on: boolean) {
    setDrawn(null);
    setReplacing(on);
  }

  async function confirm(withSignature: boolean) {
    setBusy(true);
    try {
      if (withSignature && !usesSaved && drawn) {
        await save.mutateAsync(drawn);
        // If signing fails now, the new signature is already the saved one.
        setReplacing(false);
      }
      await onConfirm?.();
      onClose();
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    } finally {
      setBusy(false);
    }
  }

  function body() {
    if (isLoading)
      return (
        <div className="flex h-40 items-center justify-center">
          <Spin />
        </div>
      );
    // Asking for a new one here would replace a signature that only failed to load.
    if (isError) return <Alert type="error" showIcon title="Your signature could not be loaded." action={<Button onClick={() => void refetch()}>Try again</Button>} />;
    if (usesSaved)
      return (
        <>
          <SignatureImage image={saved} name="you" />
          <Button type="link" className="mt-1 px-0" onClick={() => replace(true)}>
            Use a new signature
          </Button>
        </>
      );
    return (
      <>
        <SignaturePad onChange={setDrawn} />
        {saved ? (
          <Button type="link" className="mt-1 px-0" onClick={() => replace(false)}>
            Keep the signature I have
          </Button>
        ) : null}
      </>
    );
  }

  return (
    <Modal
      open
      title={title}
      width={640}
      maskClosable={false}
      onCancel={onClose}
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <Button disabled={busy} onClick={onClose}>
            Cancel
          </Button>
          {withoutText && data && !saved ? (
            <Button disabled={busy} onClick={() => void confirm(false)}>
              {withoutText}
            </Button>
          ) : null}
          <Button type="primary" loading={busy} disabled={isError || (usesSaved ? !onConfirm : !drawn)} onClick={() => void confirm(true)}>
            {okText}
          </Button>
        </div>
      }
    >
      <div className="mb-3">{intro}</div>
      {body()}
    </Modal>
  );
}
