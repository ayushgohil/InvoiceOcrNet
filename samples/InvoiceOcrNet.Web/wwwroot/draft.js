export const headers = {
  invoiceNumber: "Invoice number", invoiceDate: "Invoice date",
  supplierName: "Supplier name", supplierGstin: "Supplier GSTIN",
  subtotal: "Subtotal (₹)", taxTotal: "Total GST (₹)",
  roundOff: "Round-off (₹)", grandTotal: "Grand total (₹)"
};

export const columns = {
  description: "Description", batch: "Batch", expiry: "Expiry", quantity: "Quantity",
  unitRate: "Unit rate (₹)", taxPercent: "GST (%)", amount: "Amount (₹)",
  hsnCode: "HSN code", manufacturer: "Manufacturer", packSize: "Pack size",
  mrp: "MRP (₹)", freeQuantity: "Free quantity", discountPercent: "Discount (%)",
  discountAmount: "Discount (₹)", taxableAmount: "Taxable amount (₹)",
  cgstAmount: "CGST (₹)", sgstAmount: "SGST (₹)", igstAmount: "IGST (₹)",
  cgstPercent: "CGST (%)", sgstPercent: "SGST (%)", igstPercent: "IGST (%)"
};

const textFields = new Set(["supplierName", "invoiceNumber", "supplierGstin", "description",
  "batch", "expiry", "hsnCode", "manufacturer", "packSize"]);

export function fieldType(name) {
  if (name === "invoiceDate") return "date";
  return textFields.has(name) ? "text" : "number";
}

export function newDraft(original) {
  const invoice = Object.fromEntries(Object.keys(headers).map(key => [key, original[key]]));
  invoice.lineItems = structuredClone(original.lineItems);
  return invoice;
}

export function csv(items) {
  function cell(value) {
    if (value == null) return "";
    if (typeof value === "number") return String(value);
    // Keep OCR text literal when a spreadsheet opens the file.
    const prefix = /^[\s]*[=+@-]/.test(value) ? "'" : "";
    return '"' + prefix + value.replaceAll('"', '""') + '"';
  }
  const keys = Object.keys(columns);
  return "\uFEFF" + [keys.join(","), ...items.map(line =>
    keys.map(key => cell(line[key])).join(","))].join("\r\n");
}
