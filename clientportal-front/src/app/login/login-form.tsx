"use client";

import { LoginOutlined } from "@ant-design/icons";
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
        <Input size="large" autoComplete="username" placeholder="Enter email" />
      </Form.Item>
      <Form.Item
        label={
          <span className="flex items-baseline">
            Password
            <Link href={agency ? `/forgot-password?agency=${agency}` : "/forgot-password"} className="ml-1.5 text-[13px] font-normal">
              Forgot password?
            </Link>
          </span>
        }
        name="password" rules={[{ required: true, message: "Enter your password." }]}>
        <Input.Password size="large" autoComplete="current-password" placeholder="Enter password" />
      </Form.Item>
      <Button size="large" type="primary" htmlType="submit" icon={<LoginOutlined />} block loading={busy}>
        Sign In
      </Button>
    </Form>
  );
}
