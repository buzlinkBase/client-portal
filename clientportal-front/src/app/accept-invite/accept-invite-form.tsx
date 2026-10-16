"use client";

import { Alert, Button, Form, Input } from "antd";
import Link from "next/link";
import { useState } from "react";
import { HttpError, auth } from "@/lib/http";
import type { InvitePreview } from "@/lib/types";

const MIN_LENGTH = 10;

export function AcceptInviteForm({ token, preview }: { token: string; preview: InvitePreview | null }) {
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  if (!token) return <Alert type="error" showIcon title="This link is incomplete. Open it again from your email." />;

  // Someone who already has an account keeps their password: accepting only adds this client, then they sign in as usual.
  async function joinWithExistingAccount() {
    setBusy(true);
    setError(null);
    try {
      await auth("accept-invite", { method: "POST", json: { token } });
      window.location.assign("/login");
    } catch (e) {
      // The API says "access added, sign in" with a 409 once the client is theirs; that is the success path here.
      if (e instanceof HttpError && e.status === 409) {
        window.location.assign("/login");
        return;
      }
      setError(e instanceof Error ? e.message : "Could not add you to this client.");
      setBusy(false);
    }
  }

  async function submit(values: { password: string }) {
    setBusy(true);
    setError(null);
    try {
      await auth("accept-invite", { method: "POST", json: { token, password: values.password } });
      window.location.assign("/");
    } catch (e) {
      // The preview couldn't be loaded, and this turned out to be an existing account: same outcome as above.
      if (e instanceof HttpError && e.status === 409) {
        window.location.assign("/login");
        return;
      }
      setError(e instanceof Error ? e.message : "Could not set your password.");
      setBusy(false);
    }
  }

  if (preview?.accountExists) {
    return (
      <div>
        {error ? <Alert type="error" title={error} showIcon className="mb-4" /> : null}
        <p className="mt-0 mb-2 text-sm text-gray-600">Continue to add {preview.clientName} to your account, then sign in with your usual password.</p>
        <p className="mt-0 mb-4 text-xs text-gray-500">
          If you normally sign in with Google and have no password, choose &quot;Forgot your password?&quot; on the sign-in page to create one for the portal.
        </p>
        <Button type="primary" block loading={busy} onClick={joinWithExistingAccount}>
          Continue to sign in
        </Button>
        <AccountLinks />
      </div>
    );
  }

  return (
    <Form layout="vertical" onFinish={submit} requiredMark={false}>
      {error ? <Alert type="error" title={error} showIcon className="mb-4" /> : null}
      <Form.Item
        label="New password"
        name="password"
        extra={`At least ${MIN_LENGTH} characters with a letter and a number.`}
        rules={[
          { required: true, message: "Choose a password." },
          { min: MIN_LENGTH, message: `Use at least ${MIN_LENGTH} characters.` },
          { pattern: /^(?=.*[A-Za-z])(?=.*\d).+$/, message: "Include a letter and a number." },
        ]}
      >
        <Input.Password autoComplete="new-password" />
      </Form.Item>
      <Form.Item
        label="Confirm password"
        name="confirm"
        dependencies={["password"]}
        rules={[
          { required: true, message: "Confirm your password." },
          ({ getFieldValue }) => ({
            validator: (_, value) => (!value || getFieldValue("password") === value ? Promise.resolve() : Promise.reject(new Error("Passwords do not match."))),
          }),
        ]}
      >
        <Input.Password autoComplete="new-password" />
      </Form.Item>
      <Button type="primary" htmlType="submit" block loading={busy}>
        Set password and sign in
      </Button>
      <AccountLinks />
    </Form>
  );
}

/** For someone who already has a login (so no new password is needed) or who can't remember it: the way on from this page. */
function AccountLinks() {
  return (
    <div className="mt-4 flex flex-col items-center gap-1 text-center text-sm">
      <span>
        Already have an account? <Link href="/login">Sign in</Link>
      </span>
      <Link href="/forgot-password">Forgot your password?</Link>
    </div>
  );
}
