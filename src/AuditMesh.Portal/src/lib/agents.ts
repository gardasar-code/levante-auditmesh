import type { ProviderView } from './generated/model';

/** Only "ready" answers now. */
export const agentHealth = ({ enabled, available, pause }: ProviderView) => (!enabled ? 'off' : pause ? 'paused' : available ? 'ready' : 'unavailable');
