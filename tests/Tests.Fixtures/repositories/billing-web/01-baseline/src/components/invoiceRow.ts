import type { Invoice } from '../api/invoices.ts';

export function invoiceTerm(invoice: Invoice): string {
  return `Pay until ${invoice.dueDate}`;
}

export function invoiceDiscount(invoice: Invoice): string {
  return invoice.discount === undefined ? '' : `Discount ${invoice.discount}`;
}
