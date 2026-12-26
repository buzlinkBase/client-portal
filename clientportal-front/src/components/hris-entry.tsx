"use client";

import { CloseOutlined, ExportOutlined, RocketOutlined } from "@ant-design/icons";
import { Button, Tooltip } from "antd";
import { useEffect, useState } from "react";
import { auth } from "@/lib/http";

/** How long after the page opens the trial card stays out of the way, so it doesn't greet people the moment they arrive. */
const TRIAL_CARD_DELAY_MS = 20_000;

/** localStorage flag (suffixed with the person's id): this person already uses the HRIS with a company of their own, so the button says "Go to HRIS". */
const HRIS_COMPANY_KEY = "cp_hris_has_company";

/** The HRIS at the bottom of the sidebar: a plain link for someone who has a company there, a small, closable invitation for someone who doesn't. */
export function HrisEntry({ userId, hrisUrl }: { userId: string; hrisUrl: string }) {
  const [openingHris, setOpeningHris] = useState(false);
  // The HRIS entry starts hidden (so the server and first client render agree) until we know who it is for: someone with no HRIS company of
  // their own yet gets the "Try HRIS" trial card; someone who already has one gets a plain "Go to HRIS" link. That answer is remembered
  // in this browser (per person, so a shared browser doesn't mix people up) so the right one shows at once. Closing the trial card by
  // hand hides it for this visit only.
  const [hrisMode, setHrisMode] = useState<"pending" | "try" | "go">("pending");
  const [trialClosed, setTrialClosed] = useState(false);
  const [trialDue, setTrialDue] = useState(false);
  const hrisCompanyKey = `${HRIS_COMPANY_KEY}:${userId}`;

  // The trial card shows only after a pause.
  useEffect(() => {
    const timer = setTimeout(() => setTrialDue(true), TRIAL_CARD_DELAY_MS);
    return () => clearTimeout(timer);
  }, []);

  useEffect(() => {
    let remembered = false;
    try {
      remembered = localStorage.getItem(hrisCompanyKey) === "1";
    } catch {
      // Storage blocked: just ask.
    }
    let cancelled = false;
    // Set from a callback either way: setting state straight from an effect renders twice.
    (remembered ? Promise.resolve({ hasCompany: true }) : auth<{ hasCompany: boolean }>("hris-status"))
      .then(({ hasCompany }) => {
        if (cancelled) return;
        setHrisMode(hasCompany ? "go" : "try");
        if (!hasCompany) return;
        try {
          localStorage.setItem(hrisCompanyKey, "1");
        } catch {
          // Not remembered: it is asked again next visit.
        }
      })
      // Can't tell: offer the trial rather than nothing.
      .catch(() => !cancelled && setHrisMode("try"));
    return () => {
      cancelled = true;
    };
  }, [hrisCompanyKey]);

  // Opens the HRIS already signed in: the server hands back an address carrying a one-time code. The tab is opened straight away (a popup
  // blocker only allows it inside the click) and pointed at the address once it arrives; if that fails the sign-in page opens instead.
  async function openHris() {
    const tab = window.open("about:blank", "_blank");
    if (tab) tab.opener = null;
    setOpeningHris(true);
    try {
      const { url } = await auth<{ url: string }>("hris-handoff", { method: "POST" });
      if (tab) tab.location.href = url;
      else window.location.assign(url);
    } catch {
      if (tab) tab.location.href = hrisUrl;
      else window.open(hrisUrl, "_blank", "noopener,noreferrer");
    } finally {
      setOpeningHris(false);
    }
  }

  if (hrisMode === "pending") return null;
  return hrisMode === "go" ? (
      <div className="border-t border-gray-100 p-3">
        <Tooltip title="Opens One Punch HRIS, signed in automatically with this account." placement="right">
          <button
            type="button"
            onClick={() => void openHris()}
            disabled={openingHris}
            className="flex w-full cursor-pointer items-center gap-3 rounded-lg border-0 bg-transparent px-3 py-2 text-left text-sm text-gray-600 transition-colors hover:bg-gray-100 hover:text-gray-900 disabled:cursor-wait disabled:opacity-60"
          >
            <RocketOutlined className="text-base" />
            <span className="flex-1">Go to HRIS</span>
            <ExportOutlined className="text-xs text-gray-400" />
          </button>
        </Tooltip>
      </div>
    ) : trialClosed || !trialDue ? null : (
      <div className="m-3 rounded-xl border border-primary/25 bg-primary/10 p-3">
        <div className="mb-1 flex items-start justify-between gap-2">
          <div className="text-sm font-semibold text-gray-900">Try One Punch HRIS</div>
          <button type="button" aria-label="Close" onClick={() => setTrialClosed(true)} className="cursor-pointer border-0 bg-transparent p-0 text-xs text-gray-500 hover:text-gray-700">
            <CloseOutlined />
          </button>
        </div>
        <p className="m-0 mb-3 text-xs text-gray-600">
          Free HR &amp; payroll trial. You&apos;re signed in automatically, or{" "}
          {/* The plain address, with no one-time code: the HRIS asks for their own sign-in. */}
          <a href={hrisUrl} target="_blank" rel="noopener noreferrer" className="font-medium text-primary underline">
            sign in using your credentials
          </a>
          .
        </p>
        <Button block type="primary" icon={<RocketOutlined />} loading={openingHris} onClick={() => void openHris()}>
          Try HRIS
        </Button>
      </div>
    );

}
