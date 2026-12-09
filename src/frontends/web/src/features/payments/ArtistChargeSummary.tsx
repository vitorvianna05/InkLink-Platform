import { useId } from 'react';
import type { Engagement } from '@/shared/api/contracts';
import { dateTime, money } from '@/shared/lib/format';
import { ErrorState, Loading } from '@/shared/ui/States';
import { releasedStatuses, useCharge, useLatestCharge, waitingStatuses } from './api';
import { chargeStatusLabels, chargeStatusTone, feePercent } from './labels';

/**
 * Visão do artista sobre o pagamento da proposta vigente: situação, valor total, taxa da plataforma e
 * a parte do artista. O Payments não entrega dados de Pix ou cartão ao artista, e esta tela não os exibe.
 */
export function ArtistChargeSummary({ engagement }: { engagement: Engagement }) {
  const titleId = useId();
  const current = engagement.currentProposal;
  const latest = useLatestCharge(engagement.id, { enabled: Boolean(current) });
  const chargeQuery = useCharge(latest.data?.id ?? null);
  const charge = chargeQuery.data && chargeQuery.data.proposalId === current?.id ? chargeQuery.data : null;

  if (!current) return null;
  if (latest.isPending) return <Loading label="Consultando o pagamento…" />;
  if (latest.isLoadingError) return <ErrorState error={latest.error} onRetry={() => void latest.refetch()} />;
  if (!charge) {
    return current.state === 'Pending' && engagement.state === 'Negotiating' ? (
      <p className="muted">O cliente ainda não iniciou o pagamento. A proposta é aceita automaticamente quando o pagamento for confirmado.</p>
    ) : null;
  }
  return (
    <section className="payment-charge" aria-labelledby={titleId}>
      <h3 id={titleId}>Pagamento do cliente</h3>
      <p className="row payment-status" role="status">
        <span className={chargeStatusTone(charge.status)}>{chargeStatusLabels[charge.status]}</span>
        {charge.paidAt && <span className="muted">em {dateTime(charge.paidAt)}</span>}
      </p>
      <dl className="payment-amounts">
        <div>
          <dt>Valor total</dt>
          <dd>{money(charge.amount.total)}</dd>
        </div>
        <div>
          <dt>Taxa da plataforma ({feePercent(charge.feeBasisPoints)})</dt>
          <dd>{money(charge.amount.platformFee)}</dd>
        </div>
        <div className="payment-share">
          <dt>Parte do artista</dt>
          <dd>{money(charge.amount.artistShare)}</dd>
        </div>
      </dl>
      {waitingStatuses.has(charge.status) && <p className="muted">Aguardando a confirmação do pagamento do cliente. A situação é atualizada automaticamente.</p>}
      {releasedStatuses.has(charge.status) && <p className="muted">O pagamento não foi concluído e nada foi cobrado. A proposta volta a aguardar o aceite do cliente.</p>}
    </section>
  );
}
