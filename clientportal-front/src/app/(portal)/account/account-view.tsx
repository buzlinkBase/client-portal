"use client";

import { CheckCircleFilled, LockOutlined, MinusCircleOutlined } from "@ant-design/icons";
import { App, Avatar, Button, Form, Input, Tag } from "antd";
import { useState } from "react";
import { MySignatureCard } from "@/components/my-signature-card";
import { PageHeader } from "@/components/page-header";
import { auth } from "@/lib/http";
import { P, can } from "@/lib/permissions";
import type { SessionUser } from "@/lib/types";

interface PasswordForm {
  currentPassword: string;
  newPassword: string;
  confirmPassword: string;
}

/**
 * What a new password must contain, as the sign-in service enforces it (AuthApi: upper and lower case, a digit and a symbol; the portal asks for
 * 10 characters), so the person sees every rule before sending and which ones are still missing.
 */
const MIN_LENGTH = 10;
const PASSWORD_RULES: { label: string; test: (value: string) => boolean }[] = [
  { label: `At least ${MIN_LENGTH} characters`, test: (v) => v.length >= MIN_LENGTH },
  { label: "An uppercase letter (A–Z)", test: (v) => /[A-Z]/.test(v) },
  { label: "A lowercase letter (a–z)", test: (v) => /[a-z]/.test(v) },
  { label: "A number (0–9)", test: (v) => /\d/.test(v) },
  { label: "A special character, like ! @ # $ %", test: (v) => /[^A-Za-z0-9]/.test(v) },
];
const strongEnough = (value: string) => PASSWORD_RULES.every((r) => r.test(value));

function initialsOf(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean);
  if (words.length === 0) return "?";
  return (words.length === 1 ? words[0].slice(0, 2) : words[0][0] + words[words.length - 1][0]).toUpperCase();
}

export function AccountView({ me, clientName }: { me: SessionUser; clientName: string }) {
  const { message } = App.useApp();
  const [form] = Form.useForm<PasswordForm>();
  const [saving, setSaving] = useState(false);
  const typed = Form.useWatch("newPassword", form) ?? "";

  async function changePassword(values: PasswordForm) {
    setSaving(true);
    try {
      await auth("change-password", { method: "POST", json: { currentPassword: values.currentPassword, newPassword: values.newPassword } });
      message.success("Password changed. Sign in again with your new password.");
      // Every session of the account has ended, this one included.
      window.setTimeout(() => window.location.assign("/login"), 1200);
    } catch (e) {
      message.error(e instanceof Error ? e.message : "Could not change the password.");
      setSaving(false);
    }
  }

  return (
    <div className="mx-auto flex max-w-3xl flex-col gap-4">
      <section className="cp-card p-4 sm:p-6">
        <PageHeader title="My account" description="Your details, signature and password." />
        <div className="flex items-center gap-4">
          <Avatar size={56} className="bg-primary/15! text-lg font-semibold text-primary!">
            {initialsOf(me.fullName)}
          </Avatar>
          <div className="min-w-0">
            <div className="truncate text-base font-semibold">{me.fullName}</div>
            <div className="truncate text-sm text-gray-500">{me.email}</div>
            <div className="mt-1 flex flex-wrap items-center gap-1">
              {clientName ? <Tag className="m-0">{clientName}</Tag> : null}
              {me.isClientAdmin ? <Tag color="gold" className="m-0">Client Admin</Tag> : null}
            </div>
          </div>
        </div>
      </section>

      {can(me, P.invoicesView) ? <MySignatureCard /> : null}

      <section className="cp-card p-4 sm:p-6">
        <h2 className="m-0 mb-1 text-base font-semibold">Change password</h2>
        <p className="m-0 mb-4 text-sm text-gray-500">You&apos;ll be signed out everywhere and sign in again with the new password.</p>
        <Form form={form} layout="vertical" requiredMark={false} onFinish={changePassword} className="max-w-md">
          <Form.Item label="Current password" name="currentPassword" rules={[{ required: true, message: "Enter your current password." }]}>
            <Input.Password autoComplete="current-password" prefix={<LockOutlined />} />
          </Form.Item>
          <Form.Item
            label="New password"
            name="newPassword"
            dependencies={["currentPassword"]}
            rules={[
              { required: true, message: "Enter a new password." },
              { validator: (_, value: string | undefined) => (!value || strongEnough(value) ? Promise.resolve() : Promise.reject(new Error("The password doesn't meet every requirement below."))) },
              ({ getFieldValue }) => ({
                validator: (_, value: string | undefined) =>
                  !value || value !== getFieldValue("currentPassword") ? Promise.resolve() : Promise.reject(new Error("Choose a password different from your current one.")),
              }),
            ]}
          >
            <Input.Password autoComplete="new-password" prefix={<LockOutlined />} />
          </Form.Item>
          {/* Live checklist: each rule turns green as it is met. */}
          <ul className="m-0 mb-4 flex list-none flex-col gap-1 p-0 text-xs" aria-label="Password requirements">
            {PASSWORD_RULES.map((r) => {
              const ok = r.test(typed);
              return (
                <li key={r.label} className={`flex items-center gap-2 ${ok ? "text-green-600" : "text-gray-500"}`}>
                  {ok ? <CheckCircleFilled /> : <MinusCircleOutlined />}
                  <span>{r.label}</span>
                </li>
              );
            })}
          </ul>
          <Form.Item
            label="Confirm new password"
            name="confirmPassword"
            dependencies={["newPassword"]}
            rules={[
              { required: true, message: "Confirm the new password." },
              ({ getFieldValue }) => ({
                validator: (_, value: string | undefined) =>
                  !value || value === getFieldValue("newPassword") ? Promise.resolve() : Promise.reject(new Error("The passwords don't match.")),
              }),
            ]}
          >
            <Input.Password autoComplete="new-password" prefix={<LockOutlined />} />
          </Form.Item>
          <Button type="primary" htmlType="submit" loading={saving}>
            Change password
          </Button>
        </Form>
      </section>
    </div>
  );
}
