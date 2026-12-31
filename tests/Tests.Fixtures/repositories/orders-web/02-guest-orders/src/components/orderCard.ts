import type { Order } from '../api/orders.ts';

export function orderCard(order: Order): string {
  const customer = order.customerName?.toUpperCase() ?? 'GUEST';
  return `#${order.id} ${customer}: ${order.total.toFixed(2)}`;
}
