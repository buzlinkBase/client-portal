"use client";

import { FlagOutlined } from "@ant-design/icons";
import { App, Button, Input, Radio } from "antd";
import { useState } from "react";
import { useRaiseConcern } from "@/lib/queries";
import type { ConcernKind } from "@/lib/types";

const KINDS: { value: ConcernKind; label: string; hint: string }[] = [
  { value: "Dispute", label: "Dispute", hint: "The hours or attendance are wrong. The period can't be signed off or billed until this is closed." },
  { value: "Comment", label: "Comment", hint: "A question or a note. It doesn't hold the sign-off." },
];

/** Raises a concern with the agency about a guard's day or, without a guard, the whole day. Starts as a button so the logs come first. */
export function ConcernForm({ day, guardId, periodId, about }: { day: string; guardId?: string; periodId?: string; about: string }) {
  const { message } = App.useApp();
  const raise = useRaiseConcern();
  const [open, setOpen] = useState(false);
  const [kind, setKind] = useState<ConcernKind>("Dispute");
  const [text, setText] = useState("");

  async function submit() {
    try {
      await raise.mutateAsync({ date: day, guardId, periodId, kind, text });
      message.success("Sent to your agency. Its reply shows here.");
      setText("");
      setOpen(false);
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }

  if (!open)
    return (
      <Button icon={<FlagOutlined />} onClick={() => setOpen(true)}>
        Raise a concern
      </Button>
    );

  return (
    <div className="flex flex-col gap-3 rounded-xl border border-gray-200 p-3">
      <div className="text-sm font-semibold">Raise a concern about {about}</div>
      <Radio.Group value={kind} onChange={(e) => setKind(e.target.value as ConcernKind)} className="flex! flex-col gap-2">
        {KINDS.map((k) => (
          <Radio key={k.value} value={k.value}>
            <span className="font-medium">{k.label}</span>
            <span className="block text-xs text-gray-500">{k.hint}</span>
          </Radio>
        ))}
      </Radio.Group>
      <Input.TextArea
        autoFocus
        rows={3}
        maxLength={1000}
        showCount
        value={text}
        aria-label="What is the concern?"
        placeholder={kind === "Dispute" ? "What is wrong, and what should it be?" : "What would you like to ask or note?"}
        onChange={(e) => setText(e.target.value)}
      />
      <div className="mt-4 flex justify-end gap-2">
        <Button onClick={() => setOpen(false)}>Cancel</Button>
        <Button type="primary" loading={raise.isPending} disabled={!text.trim()} onClick={() => void submit()}>
          Send to agency
        </Button>
      </div>
    </div>
  );
}
