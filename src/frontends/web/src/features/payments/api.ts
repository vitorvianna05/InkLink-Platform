import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { engagementKeys } from '@/features/engagements/api';
import type {
  Charge,
  ChargeInput,
  ChargeStatus,
  Page,
  PaymentsConfiguration,
  Recipient,
  RecipientInput,
  VerificationLink,
} from '@/shared/api/contracts';
import { getJson, request } from '@/shared/api/http';

// Pagamentos (P15): o website usa somente a API do Payments pelo BFF. A confirmação vem do
// provedor por notificação; o navegador apenas consulta a situação e nunca presume sucesso.

/** Intervalo de consulta enquanto a cobrança ou o aceite aguardam o provedor e os eventos. */
export const PAYMENT_POLL_MS = 3000;

export const paymentKeys = {
  configuration: ['payments', 'configuration'] as const,
  recipient: ['payments', 'recipient'] as const,
  charge: (id: string) => ['payments', 'charge', id] as const,
  latest: (engagementId: string) => ['payments', 'latest', engagementId] as const,
};

/** Cobrança ativa: o provedor ainda não deu o resultado ou aguarda o pagamento/autenticação. */
export const waitingStatuses: ReadonlySet<ChargeStatus> = new Set(['processing', 'pending']);
/** Resultados que liberam a proposta para uma nova tentativa. */
export const releasedStatuses: ReadonlySet<ChargeStatus> = new Set(['refused', 'expired', 'canceled', 'failed']);

export function usePaymentsConfiguration(enabled = true) {
  return useQuery({
    queryKey: paymentKeys.configuration,
    enabled,
    staleTime: 5 * 60_000,
    queryFn: ({ signal }) => getJson<PaymentsConfiguration>('/api/v1/payments/configuration', { signal }),
  });
}

/**
 * Cobrança mais recente do atendimento (ordem decrescente de criação) ou null. `poll` decide, a partir
 * do resultado atual, se a lista deve ser consultada de novo em 3 s.
 */
export function useLatestCharge(engagementId: string, options: { poll?: (latest: Charge | null) => boolean; enabled?: boolean } = {}) {
  const client = useQueryClient();
  return useQuery({
    queryKey: paymentKeys.latest(engagementId),
    enabled: options.enabled ?? true,
    queryFn: async ({ signal }) => {
      const page = await getJson<Page<Charge>>('/api/v1/payments/charges', { query: { engagementId, limit: 1 }, signal });
      const latest = page.items[0] ?? null;
      if (latest) client.setQueryData(paymentKeys.charge(latest.id), latest);
      return latest;
    },
    refetchInterval: (query) => (query.state.data !== undefined && options.poll?.(query.state.data) ? PAYMENT_POLL_MS : false),
  });
}

/** Situação de uma cobrança, consultada a cada 3 s enquanto estiver em processamento ou pendente. */
export function useCharge(id: string | null) {
  return useQuery({
    queryKey: paymentKeys.charge(id ?? ''),
    enabled: Boolean(id),
    queryFn: ({ signal }) => getJson<Charge>(`/api/v1/payments/charges/${id}`, { signal }),
    refetchInterval: (query) => (query.state.data && waitingStatuses.has(query.state.data.status) ? PAYMENT_POLL_MS : false),
  });
}

function useChargeCache(engagementId: string) {
  const client = useQueryClient();
  return {
    store(charge: Charge) {
      client.setQueryData(paymentKeys.charge(charge.id), charge);
      client.setQueryData(paymentKeys.latest(engagementId), charge);
    },
    refreshEngagement() {
      // A reserva e a liberação da proposta mudam o atendimento (PaymentPending/Pending).
      void client.invalidateQueries({ queryKey: engagementKeys.detail(engagementId) });
    },
    refreshCharges(id?: string) {
      void client.invalidateQueries({ queryKey: paymentKeys.latest(engagementId) });
      if (id) void client.invalidateQueries({ queryKey: paymentKeys.charge(id) });
    },
  };
}

/** "Aceitar e pagar": cria a cobrança da proposta vigente; o valor vem da proposta no backend. */
export function useCreateCharge(engagementId: string) {
  const cache = useChargeCache(engagementId);
  return useMutation({
    mutationFn: ({ input, key }: { input: ChargeInput; key: string }) =>
      request<Charge>('/api/v1/payments/charges', { method: 'POST', body: input, idempotencyKey: key }).then((r) => r.data),
    onSuccess: (charge) => cache.store(charge),
    onSettled: () => cache.refreshEngagement(),
  });
}

/** Cancela a cobrança pendente para trocar o meio de pagamento. */
export function useCancelCharge(engagementId: string) {
  const cache = useChargeCache(engagementId);
  return useMutation({
    mutationFn: ({ id, key }: { id: string; key: string }) =>
      request<Charge | undefined>(`/api/v1/payments/charges/${id}/cancellation`, { method: 'POST', idempotencyKey: key }).then((r) => r.data),
    onSuccess: (charge) => {
      if (charge?.id) cache.store(charge);
    },
    onSettled: (_data, _error, { id }) => {
      cache.refreshCharges(id);
      cache.refreshEngagement();
    },
  });
}

/** Simulador (somente Development e Testing): gera a notificação simulada do provedor. */
export function useSimulateOutcome(engagementId: string) {
  const cache = useChargeCache(engagementId);
  return useMutation({
    mutationFn: ({ id, outcome, key }: { id: string; outcome: 'paid' | 'expired'; key: string }) =>
      request(`/api/v1/payments/simulator/charges/${id}/outcome`, { method: 'POST', body: { outcome }, idempotencyKey: key }),
    onSettled: (_data, _error, { id }) => cache.refreshCharges(id),
  });
}

/** Conta de recebimento do artista (RF26). */
export function useRecipient(enabled = true) {
  return useQuery({
    queryKey: paymentKeys.recipient,
    enabled,
    queryFn: ({ signal }) => getJson<Recipient>('/api/v1/payments/recipients/me', { signal }),
  });
}

export function useRegisterRecipient() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ input, key }: { input: RecipientInput; key: string }) =>
      request<Recipient>('/api/v1/payments/recipients/me', { method: 'POST', body: input, idempotencyKey: key }).then((r) => r.data),
    onSuccess: (recipient) => client.setQueryData(paymentKeys.recipient, recipient),
  });
}

export function useVerificationLink() {
  return useMutation({
    mutationFn: ({ key }: { key: string }) =>
      request<VerificationLink>('/api/v1/payments/recipients/me/verification-link', { method: 'POST', idempotencyKey: key }).then((r) => r.data),
  });
}
