const PESO = new Intl.NumberFormat("en-PH", { style: "currency", currency: "PHP" });

export const peso = (amount: number) => PESO.format(amount);
