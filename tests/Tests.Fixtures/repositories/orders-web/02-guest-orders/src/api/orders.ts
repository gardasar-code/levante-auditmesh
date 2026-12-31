export interface Order {
  id: number;
  customerName: string | null;
  total: number;
}

export async function getOrder(id: number, signal?: AbortSignal): Promise<Order> {
  const response = await fetch(`/api/orders/${id}`, { signal });
  if (!response.ok) {
    throw new Error(`The API answered ${response.status}`);
  }

  return (await response.json()) as Order;
}
