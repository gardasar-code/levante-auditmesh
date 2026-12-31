import type { Role } from './generated/model';

const order: readonly Role[] = ['viewer', 'reviewer', 'operator', 'admin'];

/** Only decides what is shown. The API decides what is allowed. */
export const canTriage = (role: Role) => order.indexOf(role) >= order.indexOf('reviewer');
export const canManageRuns = (role: Role) => order.indexOf(role) >= order.indexOf('operator');
export const canAdminister = (role: Role) => role === 'admin';
