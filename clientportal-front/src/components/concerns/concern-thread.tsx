"use client";

import { App, Button, Input, Tag } from "antd";
import dayjs from "dayjs";
import { useState } from "react";
import { useConcernAction } from "@/lib/queries";
import type { Concern, ConcernEvent } from "@/lib/types";

const when = (iso: string) => dayjs(iso).format("MMM D, YYYY h:mm A");

const EVENT_TEXT: Record<Exclude<ConcernEvent, "Reply">, string> = { Closed: "closed this", Reopened: "reopened this" };

function Bubble({ fromClient, author, at, text }: { fromClient: boolean; author: string; at: string; text: string }) {
  return (
    <div className={`max-w-[92%] rounded-xl px-3 py-2 text-sm ${fromClient ? "self-end bg-primary/10" : "self-start border border-gray-200"}`}>
      <div className="text-xs text-gray-500">
        {fromClient ? "Your company" : "Agency"} · {author} · {when(at)}
      </div>
      <div className="wrap-break-word whitespace-pre-wrap">{text}</div>
    </div>
  );
}

/** One concern: what was raised, what each side answered, and the box to answer, close or reopen it. */
export function ConcernThread({ concern, canReview, onOpenDay }: { concern: Concern; canReview: boolean; onOpenDay?: () => void }) {
  const { message } = App.useApp();
  const action = useConcernAction();
  const [text, setText] = useState("");
  const editable = canReview && !concern.locked;

  async function run(what: "reply" | "close" | "reopen", done?: string) {
    try {
      await action.mutateAsync({ id: concern.id, action: what, text: text.trim() });
      setText("");
      if (done) message.success(done);
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }
  const busy = (what: string) => action.isPending && action.variables?.action === what;

  return (
    <div className="flex flex-col gap-3 rounded-xl border border-gray-200 p-3">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <Tag className="m-0" color={concern.kind === "Dispute" ? "red" : "gold"}>
          {concern.kind}
        </Tag>
        <Tag className="m-0" color={concern.resolved ? "green" : "default"}>
          {concern.resolved ? "Closed" : concern.lastFromClient ? "Waiting for the agency" : "Agency replied"}
        </Tag>
        <span className="font-medium">
          {concern.guardId ? concern.guardName : "Whole day"}
          {onOpenDay ? ` · ${dayjs(concern.workDate).format("ddd, MMM D")}` : ""}
        </span>
        {onOpenDay ? (
          <Button type="link" size="small" className="ml-auto h-auto! p-0!" onClick={onOpenDay}>
            See the day
          </Button>
        ) : null}
      </div>

      <div className="flex flex-col gap-2">
        <Bubble fromClient={concern.fromClient} author={concern.raisedBy} at={concern.at} text={concern.text} />
        {concern.messages.map((m) =>
          m.event === "Reply" ? (
            <Bubble key={m.id} {...m} />
          ) : (
            <div key={m.id} className="flex flex-col gap-2">
              <div className="text-center text-xs text-gray-500">
                {m.author} {EVENT_TEXT[m.event]} · {when(m.at)}
              </div>
              {m.text ? <Bubble {...m} /> : null}
            </div>
          ),
        )}
      </div>

      {concern.locked ? <div className="text-xs text-gray-500">This day is signed off, so the concern can only be read.</div> : null}
      {editable ? (
        <div className="flex flex-col gap-2">
          <Input.TextArea
            autoSize={{ minRows: 1, maxRows: 6 }}
            maxLength={2000}
            value={text}
            aria-label={concern.resolved ? "Why reopen it (optional)" : "Your reply"}
            placeholder={concern.resolved ? "Why reopen it? (optional)" : "Write a reply to the agency"}
            onChange={(e) => setText(e.target.value)}
          />
          <div className="flex flex-wrap justify-end gap-2">
            {concern.resolved ? (
              <Button size="small" loading={busy("reopen")} onClick={() => void run("reopen", "Reopened. Your agency was told.")}>
                Reopen
              </Button>
            ) : (
              <>
                <Button size="small" loading={busy("close")} disabled={action.isPending} onClick={() => void run("close", "Closed.")}>
                  {text.trim() ? "Reply and close" : "Close as settled"}
                </Button>
                <Button size="small" type="primary" loading={busy("reply")} disabled={!text.trim() || action.isPending} onClick={() => void run("reply")}>
                  Reply
                </Button>
              </>
            )}
          </div>
        </div>
      ) : null}
    </div>
  );
}
