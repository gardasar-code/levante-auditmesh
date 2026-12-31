import type { Order } from '../api/orders.ts';

export function orderBadge(order: Order): string {
  return order.customerName ? order.customerName.slice(0, 1) : '?';
}
