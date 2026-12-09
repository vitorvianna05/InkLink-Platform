import { useQueryClient } from '@tanstack/react-query';
import { Copy, CreditCard, FlaskConical, QrCode } from 'lucide-react';
import { useEffect, useId, useRef, useState } from 'react';
import { engagementKeys, useEngagement } from '@/features/engagements/api';
import type { Charge, Engagement, PaymentMethod, PaymentsConfiguration, Proposal } from '@/shared/api/contracts';
import { ApiError, newIdempotencyKey } from '@/shared/api/http';
import { dateTime, money } from '@/shared/lib/format';
import { Dialog } from '@/shared/ui/Dialog';
import { Field } from '@/shared/ui/Field';
import { describeError, ErrorState, Loading } from '@/shared/ui/States';
import {
  PAYMENT_POLL_MS,
  releasedStatuses,
  useCancelCharge,
  useCharge,
  useCreateCharge,
  useLatestCharge,
  usePaymentsConfiguration,
  useSimulateOutcome,
  waitingStatuses,
} from './api';
import { chargeErrorMessage, chargeFailureMessage, chargeHeadline, chargeStatusLabels, chargeStatusTone, methodLabels } from './labels';
import { PixQrCode } from './PixQrCode';
import { CardTokenForm } from './tokenization';

const brandLabels: Record<string, string> = { visa: 'Visa', mastercard: 'Mastercard', elo: 'Elo', amex: 'American Express', hipercard: 'Hipercard' };

export function cardBrandLabel(brand: string): string {
  return brandLabels[brand.toLowerCase()] ?? brand;
}

function PixDetails({ pix }: { pix: NonNullable<Charge['pix']> }) {
  const code = useRef<HTMLTextAreaElement>(null);
  const [copy, setCopy] = useState<'idle' | 'copied' | 'manual'>('idle');
  const copyCode = async () => {
    try {
      if (!navigator.clipboard) throw new Error('clipboard indisponível');
      await navigator.clipboard.writeText(pix.copyPaste);
      setCopy('copied');
    } catch {
      code.current?.focus();
      code.current?.select();
      setCopy('manual');
    }
  };
  return (
    <div className="pix-details">
      <PixQrCode value={pix.copyPaste} />
      <p className="muted">
        No app do seu banco, escolha pagar com Pix e leia o QR Code ou use o código copia e cola. Válido até <strong>{dateTime(pix.expiresAt)}</strong>.
      </p>
      <Field label="Código Pix copia e cola">
        {(props) => <textarea {...props} ref={code} className="pix-code" readOnly rows={3} value={pix.copyPaste} />}
      </Field>
      <button type="button" className="button outline" onClick={() => void copyCode()}>
        <Copy size={16} aria-hidden="true" /> Copiar código
      </button>
      <p className="pix-copy-status" role="status">
        {copy === 'copied' && 'Código copiado.'}
        {copy === 'manual' && 'Não foi possível copiar automaticamente. O código está selecionado: copie pelo teclado ou pelo menu do aparelho.'}
      </p>
    </div>
  );
}

/** Controle de desenvolvimento: só existe com o módulo de tokenização simulado (Development e Testing). */
function SimulatorControls({ charge, engagementId }: { charge: Charge; engagementId: string }) {
  const simulate = useSimulateOutcome(engagementId);
  const titleId = useId();
  return (
    <div className="dev-simulator" role="group" aria-labelledby={titleId}>
      <strong id={titleId}>
        <FlaskConical size={16} aria-hidden="true" /> Somente desenvolvimento: simular o resultado do banco
      </strong>
      <p className="muted">Gera uma notificação simulada do provedor. Este controle não aparece fora dos ambientes de desenvolvimento e teste.</p>
      <div className="row">
        <button type="button" className="button outline" disabled={simulate.isPending} onClick={() => simulate.mutate({ id: charge.id, outcome: 'paid', key: newIdempotencyKey() })}>
          Simular pagamento confirmado
        </button>
        <button type="button" className="button outline" disabled={simulate.isPending} onClick={() => simulate.mutate({ id: charge.id, outcome: 'expired', key: newIdempotencyKey() })}>
          Simular expiração
        </button>
      </div>
      {simulate.isSuccess && (
        <p className="muted" role="status">
          Resultado simulado enviado. A situação muda quando o backend processar a notificação.
        </p>
      )}
      {simulate.isError && (
        <p className="notice error" role="alert">
          {describeError(simulate.error).title} {describeError(simulate.error).detail}
        </p>
      )}
    </div>
  );
}

interface ChargeDetailsProps {
  charge: Charge;
  engagementId: string;
  headingId: string;
  accepted: boolean;
  simulated: boolean;
  /** Cobrança recém-criada ou recuperada pelo conflito: o foco vai ao título da situação. */
  autoFocus: boolean;
}

function ChargeDetails({ charge, engagementId, headingId, accepted, simulated, autoFocus }: ChargeDetailsProps) {
  const cancel = useCancelCharge(engagementId);
  const [cancelKey, setCancelKey] = useState(newIdempotencyKey);
  const heading = useRef<HTMLHeadingElement>(null);
  const failure = chargeFailureMessage(charge);
  const focusOnMount = useRef(autoFocus);
  useEffect(() => {
    if (focusOnMount.current) heading.current?.focus();
  }, []);
  return (
    <section className="payment-charge" aria-labelledby={headingId}>
      <h3 id={headingId} ref={heading} tabIndex={-1}>
        {chargeHeadline(charge)}
      </h3>
      <p className="row payment-status" role="status">
        <span className={chargeStatusTone(charge.status)}>{chargeStatusLabels[charge.status]}</span>
        <span className="muted">
          {methodLabels[charge.method]} · {money(charge.amount.total)}
        </span>
      </p>
      {charge.status === 'processing' && (
        <p className="muted">A resposta do provedor de pagamento ainda não chegou. Esta página consulta a situação automaticamente; nada é considerado pago antes da confirmação.</p>
      )}
      {charge.status === 'pending' && charge.method === 'pix' && charge.pix && <PixDetails pix={charge.pix} />}
      {charge.status === 'pending' && charge.method === 'card' && (
        <p>O banco emissor pediu a autenticação deste pagamento. Conclua-a no app do banco, se solicitado. Sem autenticação em 15 minutos, a cobrança expira e nada é cobrado.</p>
      )}
      {charge.card && (
        <p className="muted">
          Cartão {cardBrandLabel(charge.card.brand)} final {charge.card.lastFourDigits}
        </p>
      )}
      {failure && <p className="notice warning">{failure}</p>}
      {charge.status === 'paid' &&
        (accepted ? (
          <p className="notice success">
            Pagamento confirmado{charge.paidAt ? ` em ${dateTime(charge.paidAt)}` : ''}. A proposta está aceita: combine a data da sessão pela conversa.
          </p>
        ) : (
          <Loading label="Pagamento confirmado. Confirmando o aceite da proposta…" />
        ))}
      {waitingStatuses.has(charge.status) && <small className="muted">A situação é atualizada automaticamente.</small>}
      {charge.status === 'pending' && (
        <button
          type="button"
          className="button outline"
          disabled={cancel.isPending}
          onClick={() =>
            cancel.mutate(
              { id: charge.id, key: cancelKey },
              {
                onError: (error) => {
                  if (error instanceof ApiError && !error.isTransient && !error.isSessionExpired) setCancelKey(newIdempotencyKey());
                },
              },
            )
          }
        >
          {cancel.isPending ? 'Cancelando…' : 'Cancelar e trocar meio de pagamento'}
        </button>
      )}
      {cancel.isError && (
        <p className="notice error" role="alert">
          {cancel.error instanceof ApiError && cancel.error.code === 'payments.charge_not_cancelable'
            ? 'Este pagamento já foi confirmado ou encerrado e não pode mais ser cancelado. A situação foi atualizada.'
            : `${describeError(cancel.error).title} ${describeError(cancel.error).detail}`}
        </p>
      )}
      {simulated && charge.status === 'pending' && <SimulatorControls charge={charge} engagementId={engagementId} />}
    </section>
  );
}

interface CheckoutProps {
  engagement: Engagement;
  proposal: Proposal;
  configuration: { data?: PaymentsConfiguration; isPending: boolean; isError: boolean };
  busy: boolean;
  error: string | null;
  onPix: () => void;
  onToken: (token: string) => void;
}

function Checkout({ engagement, proposal, configuration, busy, error, onPix, onToken }: CheckoutProps) {
  const [method, setMethod] = useState<PaymentMethod>('pix');
  const group = useId();
  return (
    <>
      <p>
        Você está aceitando a proposta de <strong>{engagement.catalog.name}</strong>. O valor cobrado é o da proposta registrada.
      </p>
      <p className="checkout-total">
        <span>Total a pagar</span>
        <strong className="price">{money(proposal.amount)}</strong>
      </p>
      <fieldset className="method-choice">
        <legend>Meio de pagamento</legend>
        {(['pix', 'card'] as const).map((value) => (
          <label key={value} className="method-option">
            <input type="radio" name={group} value={value} checked={method === value} onChange={() => setMethod(value)} />
            {value === 'pix' ? <QrCode size={20} aria-hidden="true" /> : <CreditCard size={20} aria-hidden="true" />}
            <span>
              <strong>{methodLabels[value]}</strong>
              <small>{value === 'pix' ? 'QR Code ou copia e cola, válido por 30 minutos.' : 'À vista; o banco pode pedir autenticação.'}</small>
            </span>
          </label>
        ))}
      </fieldset>
      <p className="muted">O aceite só é concluído com o pagamento confirmado e não reserva horário: a data é combinada na conversa e confirmada pelo artista na agenda.</p>
      {error && (
        <p className="notice error" role="alert">
          {error}
        </p>
      )}
      {method === 'pix' ? (
        <button type="button" className="button red full" disabled={busy} onClick={onPix}>
          {busy ? 'Gerando o Pix…' : `Confirmar e gerar Pix de ${money(proposal.amount)}`}
        </button>
      ) : configuration.isPending ? (
        <Loading label="Preparando o pagamento com cartão…" />
      ) : configuration.isError || !configuration.data ? (
        <p className="notice error" role="alert">
          Não foi possível preparar o pagamento com cartão agora. Tente novamente em instantes ou pague com Pix.
        </p>
      ) : (
        <CardTokenForm tokenization={configuration.data.cardTokenization} busy={busy} submitLabel={`Pagar ${money(proposal.amount)} com cartão`} onToken={onToken} />
      )}
    </>
  );
}

/**
 * "Aceitar e pagar" do cliente (RF25): a situação vem sempre do backend (cobrança mais recente do
 * atendimento e consulta periódica), e o aceite só aparece quando Engagements o conclui pelo evento
 * de pagamento confirmado.
 */
export function ClientPayment({ engagement }: { engagement: Engagement }) {
  const queryClient = useQueryClient();
  const current = engagement.currentProposal;
  const currentId = current?.id;
  const paymentPending = current?.state === 'PaymentPending';
  const headingId = useId();
  const configuration = usePaymentsConfiguration();
  const create = useCreateCharge(engagement.id);
  const [chosenId, setChosenId] = useState<string | null>(null);
  const [checkoutFor, setCheckoutFor] = useState<string | null>(null);
  const [pixIntent, setPixIntent] = useState<{ proposalId: string; key: string } | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [focusChargeId, setFocusChargeId] = useState<string | null>(null);

  // Proposta reservada sem cobrança conhecida (por exemplo, criada em outra aba): consulta a lista até encontrá-la.
  const latest = useLatestCharge(engagement.id, { poll: (item) => paymentPending && !chosenId && item?.proposalId !== currentId });
  const activeId = chosenId ?? latest.data?.id ?? null;
  const chargeQuery = useCharge(activeId);
  const charge = chargeQuery.data && chargeQuery.data.proposalId === currentId ? chargeQuery.data : null;
  const accepted = current?.state === 'Accepted';
  const awaitingAcceptance = charge?.status === 'paid' && !accepted;
  const awaitingRelease = Boolean(charge && releasedStatuses.has(charge.status) && paymentPending);
  // O aceite (e a liberação após falha) chega por evento em Engagements: consulta o atendimento até refletir.
  useEngagement(engagement.id, { refetchInterval: awaitingAcceptance || awaitingRelease ? PAYMENT_POLL_MS : false });

  const proposalState = current?.state;
  const seenState = useRef(proposalState);
  useEffect(() => {
    if (seenState.current === proposalState) return;
    seenState.current = proposalState;
    void queryClient.invalidateQueries({ queryKey: engagementKeys.proposals(engagement.id) });
    if (proposalState === 'Accepted') {
      void queryClient.invalidateQueries({ queryKey: ['engagements', 'list'] });
      void queryClient.invalidateQueries({ queryKey: ['conversations'] });
    }
  }, [proposalState, engagement.id, queryClient]);

  const waitingCharge = Boolean(charge && waitingStatuses.has(charge.status));
  const canStart = engagement.state === 'Negotiating' && current?.state === 'Pending' && !waitingCharge;
  const checkoutOpen = Boolean(checkoutFor && checkoutFor === currentId && canStart);
  const inProgressError = create.error instanceof ApiError && create.error.code === 'payments.charge_in_progress';
  const createError = create.isError && !inProgressError ? chargeErrorMessage(create.error, configuration.data) : null;

  const created = (result: Charge) => {
    setChosenId(result.id);
    setFocusChargeId(result.id);
    setCheckoutFor(null);
    setNotice(null);
  };
  const failed = (error: Error) => {
    if (error instanceof ApiError && error.code === 'payments.charge_in_progress') {
      const active = error.extension('activeChargeId');
      setCheckoutFor(null);
      setNotice('Já existe um pagamento em andamento para esta proposta. Esta é a situação dele.');
      setChosenId(active ?? null);
      setFocusChargeId(active ?? null);
      if (!active) void latest.refetch();
      return;
    }
    if (error instanceof ApiError && error.isTransient) {
      // Resultado desconhecido: consulta a situação no backend antes de qualquer nova tentativa.
      setChosenId(null);
      void latest.refetch();
    }
  };
  const payWithPix = () => {
    if (!current) return;
    // Mesma chave nas repetições da mesma intenção (falha transitória ou sessão expirada).
    const key = pixIntent?.proposalId === current.id ? pixIntent.key : newIdempotencyKey();
    setPixIntent({ proposalId: current.id, key });
    create.mutate(
      { input: { engagementId: engagement.id, proposalId: current.id, method: 'pix', cardToken: null }, key },
      {
        onSuccess: (result) => {
          setPixIntent(null);
          created(result);
        },
        onError: (error) => {
          if (error instanceof ApiError && !error.isTransient && !error.isSessionExpired) setPixIntent(null);
          failed(error);
        },
      },
    );
  };
  const payWithCard = (token: string) => {
    if (!current) return;
    // O token é de uso único e muda a cada tentativa; por isso cada tentativa tem a própria chave.
    create.mutate({ input: { engagementId: engagement.id, proposalId: current.id, method: 'card', cardToken: token }, key: newIdempotencyKey() }, { onSuccess: created, onError: failed });
  };

  if (!current) return null;
  if (latest.isPending) return <Loading label="Consultando o pagamento…" />;
  if (latest.isLoadingError && !charge) return <ErrorState error={latest.error} onRetry={() => void latest.refetch()} />;
  if (!charge && !canStart && !paymentPending && !notice && !createError) return null;

  return (
    <div className="payment-panel">
      {notice && (
        <p className="notice" role="status">
          {notice}
        </p>
      )}
      {checkoutFor && !checkoutOpen && !notice && (
        <p className="notice warning" role="status">
          A situação da proposta mudou enquanto o pagamento era preparado. Confira abaixo a situação atual.
        </p>
      )}
      {charge ? (
        <ChargeDetails
          key={charge.id}
          charge={charge}
          engagementId={engagement.id}
          headingId={headingId}
          accepted={accepted}
          simulated={configuration.data?.cardTokenization.kind === 'simulated'}
          autoFocus={charge.id === focusChargeId}
        />
      ) : (
        paymentPending && <Loading label="Pagamento em andamento. Consultando a situação…" />
      )}
      {awaitingRelease && <Loading label="Liberando a proposta para uma nova tentativa…" />}
      {canStart && (
        <div className="payment-start">
          {!charge && <p className="muted">Para aceitar, pague o valor total da proposta com Pix ou cartão. O aceite é concluído quando o pagamento for confirmado.</p>}
          <button
            type="button"
            className="button red"
            onClick={() => {
              create.reset();
              setNotice(null);
              setCheckoutFor(current.id);
            }}
          >
            {charge ? 'Tentar pagar novamente' : 'Aceitar e pagar'}
          </button>
        </div>
      )}
      {!checkoutOpen && createError && (
        <p className="notice error" role="alert">
          {createError}
        </p>
      )}
      <Dialog
        open={checkoutOpen}
        onClose={() => {
          setCheckoutFor(null);
          create.reset();
        }}
        title="Aceitar e pagar"
        eyebrow="O PRÓXIMO CAPÍTULO É SEU"
        closeFocus={() => (focusChargeId ? document.getElementById(headingId) : null)}
      >
        <Checkout
          engagement={engagement}
          proposal={current}
          configuration={configuration}
          busy={create.isPending}
          error={createError}
          onPix={payWithPix}
          onToken={payWithCard}
        />
      </Dialog>
    </div>
  );
}
