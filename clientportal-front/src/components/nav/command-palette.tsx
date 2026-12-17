"use client";

import { SearchOutlined } from "@ant-design/icons";
import { Empty, Input, Modal } from "antd";
import { useRouter } from "next/navigation";
import { useState } from "react";
import type { NavSection } from "@/lib/navigation";

/** Jump to a page by name (Ctrl+K). Lists only the pages this person may open. */
export function CommandPalette({ sections, open, onClose }: { sections: NavSection[]; open: boolean; onClose: () => void }) {
  const router = useRouter();
  const [text, setText] = useState("");
  const [index, setIndex] = useState(0);

  const term = text.trim().toLowerCase();
  const found = sections
    .flatMap((s) => s.pages.map((page) => ({ page, group: s.title })))
    .filter(({ page, group }) => `${group ?? ""} ${page.label}`.toLowerCase().includes(term));
  const current = Math.min(index, Math.max(0, found.length - 1));

  const close = () => {
    setText("");
    setIndex(0);
    onClose();
  };
  const go = (path: string) => {
    close();
    router.push(path);
  };

  return (
    <Modal open={open} onCancel={close} footer={null} closable={false} destroyOnHidden title={null} width={520}>
      <Input
        autoFocus
        size="large"
        prefix={<SearchOutlined />}
        placeholder="Search pages"
        aria-label="Search pages"
        value={text}
        onChange={(e) => {
          setText(e.target.value);
          setIndex(0);
        }}
        onPressEnter={() => found[current] && go(found[current].page.path)}
        onKeyDown={(e) => {
          if (e.key !== "ArrowDown" && e.key !== "ArrowUp") return;
          e.preventDefault();
          setIndex(found.length === 0 ? 0 : (current + (e.key === "ArrowDown" ? 1 : found.length - 1)) % found.length);
        }}
      />
      {found.length === 0 ? (
        <Empty className="mt-4" description="No page matches." />
      ) : (
        <ul className="cp-scroll m-0 mt-3 flex max-h-80 list-none flex-col gap-1 overflow-y-auto p-0">
          {found.map(({ page, group }, i) => (
            <li key={page.path}>
              <button
                type="button"
                onClick={() => go(page.path)}
                onMouseEnter={() => setIndex(i)}
                className={`flex w-full cursor-pointer items-center gap-3 rounded-lg border-0 px-3 py-2 text-left font-[inherit] text-sm ${
                  i === current ? "bg-primary/10 text-primary" : "bg-transparent text-gray-700"
                }`}
              >
                <span className="text-base leading-none">{page.icon}</span>
                <span className="flex-1">{page.label}</span>
                {group ? <span className="text-xs text-gray-400">{group}</span> : null}
              </button>
            </li>
          ))}
        </ul>
      )}
    </Modal>
  );
}
