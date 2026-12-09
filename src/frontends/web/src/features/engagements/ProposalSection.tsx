import { Check } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';
import { usePaymentsConfiguration, useRecipient } from '@/features/payments/api';
import { ArtistChargeSummary } from '@/features/payments/ArtistChargeSummary';
import { ClientPayment } from '@/features/payments/ClientPayment';
import { RECIPIENT_SECTION_PATH } from '@/features/payments/RecipientSection';
import type { Engagement } from '@/shared/api/contracts';
import { ApiError, newIdempotencyKey } from '@/shared/api/http';
import { dateTime, money, proposalStateLabel } from '@/shared/lib/format';
import { Field } from '@/shared/ui/Field';
import { describeError, ErrorState, fieldError, Loading } from '@/shared/ui/States';
import { usePresentProposal, useProposals, type Perspective } from './api';

export function parseAmount(text: string): number | null {
  const normalized = text.trim().replace(/\./g, '').replace(',', '.');
  if (!/^\d+(\.\d{1,2})?$/.test(normalized)) return null;
  const value = Number(normalized);
  return value > 0 && value <= 9_999_999.99 ? value : null;
}

function proposalTone(state: string): string {
  return state === 'Accepted' ? 'status green' : state === 'PaymentPending' ? 'status amber' : 'status';
}

/** Recusas da apresentação ligadas ao pagamento (P15), além da validação por campo. */
function presentErrorMessage(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.code === 'engagements.proposal_payment_in_progress')
      return 'O cliente está pagando a proposta vigente. Enquanto o pagamento estiver pendente, ela não pode ser substituída. A página foi atualizada.';
    if (error.code === 'engagements.payments_unavailable') return 'O serviço de pagamentos está indisponível e a proposta não foi criada. Tente novamente em instantes.';
  }
  const { title, detail } = describeError(error);
  return `${title} ${detail}`;
}

function PresentForm({ engagement }: { engagement: Engagement }) {
  const mutation = usePresentProposal(engagement.id);
  const configuration = usePaymentsConfiguration();
  const recipient = useRecipient();
  const [description, setDescription] = useState('');
  const [amount, setAmount] = useState('');
  const [errors, setErrors] = useState<{ description?: string; amount?: string }>({});
  const [key, setKey] = useState(newIdempotencyKey);
  const replacing = engagement.currentProposal?.state === 'Pending';
  const descriptionError = errors.description ?? fieldError(mutation.error, 'description');
  const amountError = errors.amount ?? fieldError(mutation.error, 'amount');
  // Limites da cobrança (ponto 22 da decisão 0022); o backend continua sendo a autoridade.
  const minimum = configuration.data?.minimumAmount;
  const maximum = Math.min(configuration.data?.maximumAmount ?? 9_999_999.99, 9_999_999.99);
  const cannotReceive = mutation.error instanceof ApiError && mutation.error.code === 'engagements.artist_cannot_receive';

  return (
    <form
      className="form-card"
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        const found: typeof errors = {};
        const text = description.trim();
        if (!text) found.description = 'Descreva a proposta.';
        else if (text.length > 4000) found.description = 'Use no máximo 4.000 caracteres.';
        const value = parseAmount(amount);
        if (value === null || (minimum !== undefined && value < minimum) || value > maximum)
          found.amount =
            minimum !== undefined
              ? `Informe um valor de ${money(minimum)} a ${money(maximum)}, com até duas casas decimais.`
              : 'Informe um valor maior que zero, até R$ 9.999.999,99, com até duas casas decimais.';
        setErrors(found);
        if (Object.keys(found).length || value === null) return;
        mutation.mutate(
          { description: text, amount: value, key },
          {
            onSuccess: () => {
              setDescription('');
              setAmount('');
              setKey(newIdempotencyKey());
            },
            onError: (error) => {
              if (error instanceof ApiError && !error.isTransient && !error.isSessionExpired) setKey(newIdempotencyKey());
            },
          },
        );
      }}
    >
      <h3>{replacing ? 'Substituir a proposta vigente' : 'Apresentar proposta'}</h3>
      {replacing && <p className="muted">A nova versão substitui a atual enquanto ela não for aceita. As versões anteriores continuam consultáveis.</p>}
      {recipient.data && !recipient.data.canReceive && !cannotReceive && (
        <p className="notice warning">
          Sua conta de recebimento não está ativa. Para apresentar propostas, <Link to={RECIPIENT_SECTION_PATH}>conclua a conta de recebimento no Estúdio</Link>.
        </p>
      )}
      <Field label="Descrição" error={descriptionError}>
        {(props) => <textarea {...props} value={description} maxLength={4000} onChange={(e) => setDescription(e.target.value)} />}
      </Field>
      <Field label="Valor (R$)" error={amountError} hint={minimum !== undefined ? `Valor mínimo de ${money(minimum)}, que o cliente paga ao aceitar.` : undefined}>
        {(props) => <input {...props} value={amount} inputMode="decimal" placeholder="450,00" onChange={(e) => setAmount(e.target.value)} />}
      </Field>
      {cannotReceive && (
        <p className="notice error" role="alert">
          A proposta não foi enviada porque sua conta de recebimento ainda não está ativa. <Link to={RECIPIENT_SECTION_PATH}>Conclua a conta de recebimento no Estúdio</Link> e
          tente novamente.
        </p>
      )}
      {mutation.isError && !cannotReceive && !descriptionError && !amountError && (
        <p className="notice error" role="alert">
          {presentErrorMessage(mutation.error)}
        </p>
      )}
      {mutation.isSuccess && (
        <p className="notice success" role="status">
          Proposta enviada ao cliente.
        </p>
      )}
      <div className="form-actions">
        <button type="submit" className="button red" disabled={mutation.isPending}>
          {mutation.isPending ? 'Enviando…' : 'Enviar proposta'}
        </button>
      </div>
    </form>
  );
}

export function ProposalSection({ engagement, perspective }: { engagement: Engagement; perspective: Perspective }) {
  const proposals = useProposals(engagement.id);
  const current = engagement.currentProposal;
  const paymentPending = current?.state === 'PaymentPending';

  return (
    <section className="side-panel" aria-labelledby="proposal-title">
      <span className="eyebrow">FEITO PARA VOCÊ</span>
      <h2 id="proposal-title">{current ? 'Proposta vigente' : 'Proposta'}</h2>
      {current ? (
        <>
          <p>{current.description}</p>
          <span className="price">{money(current.amount)}</span>
          <span className={proposalTone(current.state)}>{proposalStateLabel(current.state)}</span>
          <small className="muted">
            O aceite é concluído com o pagamento confirmado e não reserva horário. A data é combinada na conversa e confirmada pelo artista na agenda.
          </small>
        </>
      ) : (
        <p className="muted">{perspective === 'client' ? 'O artista ainda não apresentou uma proposta.' : 'Apresente uma proposta para este pedido.'}</p>
      )}
      {current?.state === 'Accepted' && (
        <span className="row">
          <Check size={16} aria-hidden="true" /> Aceita em {dateTime(current.acceptedAt ?? current.createdAt)}
        </span>
      )}

      {perspective === 'client' && current && <ClientPayment engagement={engagement} />}
      {perspective === 'artist' && current && <ArtistChargeSummary engagement={engagement} />}

      {perspective === 'artist' &&
        engagement.state === 'Negotiating' &&
        (paymentPending ? (
          <p className="notice" role="status">
            O cliente está pagando a proposta vigente. Enquanto o pagamento estiver pendente, ela não pode ser substituída; se ele não for concluído, você poderá apresentar
            uma nova versão.
          </p>
        ) : (
          <PresentForm engagement={engagement} />
        ))}

      <details>
        <summary>Histórico de propostas</summary>
        {proposals.isPending ? (
          <Loading />
        ) : proposals.isLoadingError ? (
          <ErrorState error={proposals.error} onRetry={() => void proposals.refetch()} />
        ) : proposals.data.items.length === 0 ? (
          <p className="muted">Nenhuma proposta registrada.</p>
        ) : (
          <ul className="list">
            {proposals.data.items.map((proposal) => (
              <li key={proposal.id} className="list-item">
                <div className="grow">
                  <strong>{money(proposal.amount)}</strong>
                  <p>{proposal.description}</p>
                  <small className="muted">{dateTime(proposal.createdAt)}</small>
                </div>
                <span className="status">{proposalStateLabel(proposal.state)}</span>
              </li>
            ))}
          </ul>
        )}
      </details>
    </section>
  );
}
