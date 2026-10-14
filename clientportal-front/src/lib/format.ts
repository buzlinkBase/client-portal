const PESO = new Intl.NumberFormat("en-PH", { style: "currency", currency: "PHP" });

export const peso = (amount: number) => PESO.format(amount);

/** Colour and wording of an invoice's status tag. */
export const INVOICE_STATUS: Record<string, { color: string; label: string }> = {
  Approved: { color: "blue", label: "Approved" },
  Issued: { color: "geekblue", label: "Issued" },
  PartiallyPaid: { color: "gold", label: "Partially paid" },
  Paid: { color: "green", label: "Paid" },
  Overdue: { color: "red", label: "Overdue" },
  Voided: { color: "default", label: "Void" },
  Draft: { color: "default", label: "Draft" },
  ForReview: { color: "default", label: "Under review" },
};
