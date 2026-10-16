"use client";

import { PrinterOutlined } from "@ant-design/icons";
import { Button, Table } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { useState } from "react";
import { peso } from "@/lib/format";
import { useStatement } from "@/lib/queries";
import type { StatementLine } from "@/lib/types";
import { MobileRangePicker } from "@/components/mobile-range-picker";

const DATE = "YYYY-MM-DD";

export function StatementView({ canDownload }: { canDownload: boolean }) {
  const [range, setRange] = useState<[Dayjs, Dayjs]>([dayjs().startOf("month"), dayjs()]);
  const from = range[0].format(DATE);
  const to = range[1].format(DATE);
  const statement = useStatement(from, to);
  const s = statement.data;

  return (
    <div className="rounded-xl bg-white p-4 sm:p-6">
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <h1 className="m-0 mr-auto text-xl font-semibold">Statement of account</h1>
        <MobileRangePicker
          value={range}
          allowClear={false}
          onChange={(value) => {
            if (value?.[0] && value[1]) setRange([value[0], value[1]]);
          }}
        />
        {canDownload ? (
          <Button icon={<PrinterOutlined />} href={`/api/download/statements/print?from=${from}&to=${to}`} target="_blank">
            View / print
          </Button>
        ) : null}
      </div>

      <Table<StatementLine>
        rowKey={(l) => `${l.date}-${l.type}-${l.reference}`}
        size="small"
        loading={statement.isFetching}
        dataSource={s?.lines ?? []}
        pagination={false}
        scroll={{ x: "max-content" }}
        title={() => (s ? <span>Balance brought forward: <b>{peso(s.openingBalance)}</b></span> : null)}
        footer={() => (s ? <div className="text-right">Balance due: <b>{peso(s.closingBalance)}</b></div> : null)}
        columns={[
          { title: "Date", dataIndex: "date" },
          { title: "Type", dataIndex: "type" },
          { title: "Reference", dataIndex: "reference" },
          { title: "Billed", align: "right", render: (_, l) => (l.debit ? peso(l.debit) : "") },
          { title: "Paid / credited", align: "right", render: (_, l) => (l.credit ? peso(l.credit) : "") },
          { title: "Balance", align: "right", render: (_, l) => peso(l.balance) },
        ]}
      />
    </div>
  );
}
