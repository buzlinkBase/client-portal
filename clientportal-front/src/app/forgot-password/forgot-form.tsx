"use client";

import { Alert, Button, Form, Input } from "antd";
import Link from "next/link";
import { useState } from "react";
import { auth } from "@/lib/http";

export function ForgotForm({ agency }: { agency?: string | null }) {
  const signInHref = agency ? `/login?agency=${agency}` : "/login";
  const [sent, setSent] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(values: { email: string }) {
    setBusy(true);
    setError(null);
    try {
      await auth("forgot-password", { method: "POST", json: values });
      setSent(true);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Something went wrong.");
    } finally {
      setBusy(false);
    }
  }

  if (sent) {
    return (
      <div>
        <Alert type="success" showIcon title="If that email belongs to an account, a reset link is on its way." />
        <div className="mt-4 text-center text-sm">
          <Link href={signInHref}>Back to sign in</Link>
        </div>
      </div>
    );
  }

  return (
    <Form layout="vertical" onFinish={submit} requiredMark={false}>
      {error ? <Alert type="error" title={error} showIcon className="mb-4" /> : null}
      <Form.Item label="Email" name="email" rules={[{ required: true, type: "email", message: "Enter your email." }]}>
        <Input autoComplete="username" />
      </Form.Item>
      <Button type="primary" htmlType="submit" block loading={busy}>
        Send reset link
      </Button>
      <div className="mt-4 text-center text-sm">
        <Link href={signInHref}>Back to sign in</Link>
      </div>
    </Form>
  );
}
