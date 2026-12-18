"use client";

import { Alert, Button, Form, Input } from "antd";
import Link from "next/link";
import { useState } from "react";
import { auth } from "@/lib/http";

/** Shown when the company's account was suspended while they were signed in (the same words the API gives when sign-in itself is refused). */
const AGENCY_SUSPENDED_MESSAGE = "This company's account is currently suspended. Please contact the company.";

export function LoginForm({ agency, agencySuspended = false }: { agency?: string | null; agencySuspended?: boolean }) {
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(values: { email: string; password: string }) {
    setBusy(true);
    setError(null);
    try {
      await auth("login", { method: "POST", json: values });
      // Full load so the server renders the signed-in shell with the new cookie.
      window.location.assign("/");
    } catch (e) {
      setError(e instanceof Error ? e.message : "Sign-in failed.");
      setBusy(false);
    }
  }

  return (
    <Form layout="vertical" onFinish={submit} requiredMark={false}>
      {error ? <Alert type="error" title={error} showIcon className="mb-4" /> : null}
      {!error && agencySuspended ? <Alert type="warning" title={AGENCY_SUSPENDED_MESSAGE} showIcon className="mb-4" /> : null}
      <Form.Item label="Email" name="email" rules={[{ required: true, type: "email", message: "Enter your email." }]}>
        <Input autoComplete="username" />
      </Form.Item>
      <Form.Item label="Password" name="password" rules={[{ required: true, message: "Enter your password." }]}>
        <Input.Password autoComplete="current-password" />
      </Form.Item>
      <Button type="primary" htmlType="submit" block loading={busy}>
        Sign in
      </Button>
      <div className="mt-4 text-center text-sm">
        <Link href={agency ? `/forgot-password?agency=${agency}` : "/forgot-password"}>Forgot your password?</Link>
      </div>
    </Form>
  );
}
