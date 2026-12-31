export interface Invoice {
  id: number;
  customer: string;
  dueDate: string;
  total: number;
  note: string;
  discount?: number;
}

export async function getInvoice(id: number): Promise<Invoice> {
  const response = await fetch(`/api/invoices/${id}`);
  if (!response.ok) {
    throw new Error(`The API answered ${response.status}`);
  }

  return (await response.json()) as Invoice;
}
