import type { Charge, ChargeFailureReason, ChargeStatus, PaymentMethod, PaymentsConfiguration, RecipientStatus } from '@/shared/api/contracts';
import { ApiError } from '@/shared/api/http';
import { money } from '@/shared/lib/format';
import { describeError } from '@/shared/ui/States';

export const methodLabels: Record<PaymentMethod, string> = { pix: 'Pix', card: 'Cartão de crédito' };

export const chargeStatusLabels: Record<ChargeStatus, string> = {
  processing: 'Processando',
  pending: 'Aguardando pagamento',
  paid: 'Pago',
  refused: 'Recusado',
  expired: 'Expirado',
  canceled: 'Cancelado',
  failed: 'Falhou',
  refunded: 'Reembolsado',
  disputed: 'Em contestação',
};

export function chargeStatusTone(status: ChargeStatus): string {
  if (status === 'paid') return 'status green';
  if (status === 'processing' || status === 'pending' || status === 'disputed') return 'status amber';
  if (status === 'refunded') return 'status';
  return 'status red';
}

/** Título da situação para o cliente, distinguindo aguardando, pago, recusado, expirado, cancelado e falhou. */
export function chargeHeadline(charge: Charge): string {
  switch (charge.status) {
    case 'processing':
      return 'Processando o pagamento';
    case 'pending':
      return charge.method === 'pix' ? 'Pague com Pix para concluir o aceite' : 'Aguardando a autenticação do cartão';
    case 'paid':
      return 'Pagamento confirmado';
    case 'refused':
      return 'Pagamento recusado';
    case 'expired':
      return 'Pagamento expirado';
    case 'canceled':
      return 'Pagamento cancelado';
    case 'failed':
      return 'Pagamento não concluído';
    case 'refunded':
      return 'Pagamento reembolsado';
    case 'disputed':
      return 'Pagamento em contestação';
  }
}

const failureMessages: Record<ChargeFailureReason, string> = {
  cardDeclined: 'O cartão foi recusado pelo banco emissor. Nada foi cobrado. Tente outro cartão ou pague com Pix.',
  insufficientFunds: 'O cartão foi recusado por saldo ou limite insuficiente. Nada foi cobrado. Tente outro cartão ou pague com Pix.',
  authenticationFailed: 'A autenticação do cartão não foi concluída. Nada foi cobrado. Tente novamente ou escolha outro meio de pagamento.',
  expired: 'O prazo para pagar terminou sem confirmação. Nada foi cobrado.',
  canceled: 'O pagamento foi cancelado antes da confirmação. Nada foi cobrado.',
  providerError: 'O provedor de pagamento não conseguiu processar a cobrança. Nada foi cobrado; tente novamente.',
};

const fallbackByStatus: Partial<Record<ChargeStatus, string>> = {
  refused: 'O pagamento foi recusado. Nada foi cobrado.',
  expired: failureMessages.expired,
  canceled: failureMessages.canceled,
  failed: failureMessages.providerError,
};

/** Motivo da falha em português, sem expor códigos do provedor. */
export function chargeFailureMessage(charge: Charge): string | null {
  if (charge.failureReason && failureMessages[charge.failureReason]) return failureMessages[charge.failureReason];
  return fallbackByStatus[charge.status] ?? null;
}

export const recipientStatusLabels: Record<RecipientStatus, string> = {
  notStarted: 'Não cadastrada',
  pending: 'Verificação pendente',
  inReview: 'Em análise',
  active: 'Ativa',
  refused: 'Recusada',
  suspended: 'Suspensa',
};

export const recipientStatusDescriptions: Record<RecipientStatus, string> = {
  notStarted: 'Cadastre a conta de recebimento para apresentar propostas. Cada pagamento é dividido automaticamente: 90% para você e 10% de taxa da plataforma.',
  pending: 'Conclua a verificação de identidade no provedor de pagamento para começar a receber.',
  inReview: 'O provedor de pagamento está analisando seus dados. Se a verificação pedir algo a mais, abra-a novamente por aqui.',
  active: 'Sua conta está pronta para receber os pagamentos das propostas aceitas.',
  refused: 'O provedor de pagamento recusou o cadastro. Fale com o suporte do InkLink para revisar os dados.',
  suspended: 'Os recebimentos estão suspensos pelo provedor de pagamento. Fale com o suporte do InkLink.',
};

export function recipientStatusTone(status: RecipientStatus): string {
  if (status === 'active') return 'status green';
  if (status === 'pending' || status === 'inReview') return 'status amber';
  if (status === 'refused' || status === 'suspended') return 'status red';
  return 'status';
}

/** Taxa em pontos-base como percentual (1000 → "10%"). */
export function feePercent(basisPoints: number): string {
  return `${new Intl.NumberFormat('pt-BR', { maximumFractionDigits: 2 }).format(basisPoints / 100)}%`;
}

/** Erros do início do pagamento (POST /charges), conforme o contrato P15. */
export function chargeErrorMessage(error: unknown, configuration?: PaymentsConfiguration): string {
  if (error instanceof ApiError) {
    switch (error.code) {
      case 'payments.proposal_not_payable':
        return 'Esta proposta não pode mais ser paga: ela foi substituída, já foi aceita ou aguarda outro pagamento. A página foi atualizada com a situação atual.';
      case 'payments.recipient_inactive':
        return 'A conta de recebimento do artista não está ativa no momento. Nada foi cobrado. Tente mais tarde ou fale com o artista pela conversa.';
      case 'payments.amount_out_of_range': {
        const limits = configuration ? ` (de ${money(configuration.minimumAmount)} a ${money(configuration.maximumAmount)})` : '';
        return `O valor desta proposta está fora dos limites aceitos para pagamento${limits}. Nada foi cobrado; peça ao artista uma nova versão da proposta.`;
      }
      case 'payments.provider_unavailable':
        return 'O provedor de pagamento está indisponível. Nada foi cobrado e a proposta continua disponível; tente novamente em instantes.';
      case 'payments.dependency_unavailable':
        return 'O serviço de pagamentos não conseguiu confirmar o atendimento agora. Nada foi cobrado; tente novamente em instantes.';
    }
    if (error.status === 400) {
      const first = Object.values(error.fieldErrors)[0]?.[0];
      return `Não foi possível iniciar o pagamento com os dados informados.${first ? ` ${first}` : ''}`;
    }
    if (error.status === 0) return 'Sem conexão com o InkLink. Consultamos a situação do pagamento novamente antes de qualquer nova tentativa.';
  }
  const { title, detail } = describeError(error);
  return `${title} ${detail}`;
}
