import { useQueryClient } from '@tanstack/react-query';
import { ExternalLink, Landmark, ShieldCheck } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { useLocation } from 'react-router';
import type { Recipient } from '@/shared/api/contracts';
import { ApiError, newIdempotencyKey } from '@/shared/api/http';
import { dateTime } from '@/shared/lib/format';
import { describeError, ErrorState, Loading } from '@/shared/ui/States';
import { paymentKeys, useRecipient, useVerificationLink } from './api';
import { recipientStatusDescriptions, recipientStatusLabels, recipientStatusTone } from './labels';
import { RecipientForm } from './RecipientForm';

/** Âncora usada pelos avisos de proposta recusada por conta de recebimento inativa. */
export const RECIPIENT_SECTION_ID = 'conta-de-recebimento';
export const RECIPIENT_SECTION_PATH = `/estudio#${RECIPIENT_SECTION_ID}`;

/** Somente endereços HTTPS (ou o localhost de desenvolvimento) são abertos como verificação. */
function safeVerificationUrl(url: string | null | undefined): string | null {
  if (!url) return null;
  try {
    const parsed = new URL(url);
    const local = parsed.hostname === 'localhost' || parsed.hostname === '127.0.0.1';
    return parsed.protocol === 'https:' || (local && parsed.protocol === 'http:') ? parsed.href : null;
  } catch {
    return null;
  }
}

function Verification({ recipient }: { recipient: Recipient }) {
  const queryClient = useQueryClient();
  const link = useVerificationLink();
  const [key, setKey] = useState(newIdempotencyKey);
  const url = safeVerificationUrl(link.data?.verificationUrl ?? recipient.verificationUrl);
  const expiresAt = link.data?.expiresAt ?? recipient.verificationExpiresAt;
  return (
    <div className="stack recipient-verification">
      <button
        type="button"
        className="button red"
        disabled={link.isPending}
        onClick={() =>
          link.mutate(
            { key },
            {
              onSuccess: (result) => {
                // Cada link é de curta duração: a próxima solicitação usa outra chave.
                setKey(newIdempotencyKey());
                const target = safeVerificationUrl(result.verificationUrl);
                if (target) window.open(target, '_blank', 'noopener,noreferrer');
              },
              onError: (error) => {
                if (error instanceof ApiError && !error.isTransient && !error.isSessionExpired) setKey(newIdempotencyKey());
                if (error instanceof ApiError && error.code === 'payments.recipient_verification_unavailable') void queryClient.invalidateQueries({ queryKey: paymentKeys.recipient });
              },
            },
          )
        }
      >
        <ShieldCheck size={16} aria-hidden="true" /> {link.isPending ? 'Gerando o link…' : 'Verificar identidade'}
      </button>
      {url && (
        <p className="muted" role="status">
          A verificação abre em uma nova aba, no ambiente do provedor de pagamento{expiresAt ? `; o link vale até ${dateTime(expiresAt)}` : ''}. Se ela não abriu,{' '}
          <a href={url} target="_blank" rel="noopener noreferrer">
            abra a verificação de identidade <ExternalLink size={14} aria-hidden="true" />
            <span className="visually-hidden"> (nova aba)</span>
          </a>
          .
        </p>
      )}
      {link.isError && (
        <p className="notice error" role="alert">
          {link.error instanceof ApiError && link.error.code === 'payments.recipient_verification_unavailable'
            ? 'A verificação não está disponível na situação atual da conta. A situação foi atualizada.'
            : `${describeError(link.error).title} ${describeError(link.error).detail}`}
        </p>
      )}
    </div>
  );
}

/** Conta de recebimento no Estúdio (RF26): situação, conta mascarada e o caminho para concluir o cadastro. */
export function RecipientSection() {
  const recipient = useRecipient();
  const location = useLocation();
  const heading = useRef<HTMLHeadingElement>(null);
  const [formOpen, setFormOpen] = useState(false);
  const [registered, setRegistered] = useState(false);
  const loaded = recipient.isSuccess;

  // Link vindo da recusa de proposta (/estudio#conta-de-recebimento): leva o foco a esta seção.
  useEffect(() => {
    if (!loaded || location.hash !== `#${RECIPIENT_SECTION_ID}`) return;
    heading.current?.scrollIntoView?.({ block: 'start' });
    heading.current?.focus();
  }, [loaded, location.hash]);

  const data = recipient.data;
  return (
    <section className="form-card recipient-section" id={RECIPIENT_SECTION_ID} aria-labelledby="recipient-title">
      <div className="recipient-head">
        <Landmark size={22} aria-hidden="true" />
        <div className="grow">
          <span className="eyebrow">RECEBIMENTOS</span>
          <h2 id="recipient-title" ref={heading} tabIndex={-1}>
            Conta de recebimento
          </h2>
        </div>
        {data && <span className={recipientStatusTone(data.status)}>{recipientStatusLabels[data.status]}</span>}
      </div>
      {recipient.isPending ? (
        <Loading label="Consultando a conta de recebimento…" />
      ) : recipient.isLoadingError ? (
        <ErrorState error={recipient.error} onRetry={() => void recipient.refetch()} />
      ) : (
        data && (
          <>
            {registered && (
              <p className="notice success" role="status">
                Cadastro enviado ao provedor de pagamento.
              </p>
            )}
            <p className="muted">{recipientStatusDescriptions[data.status]}</p>
            <dl className="recipient-facts">
              <div>
                <dt>Pode receber pagamentos</dt>
                <dd>{data.canReceive ? 'Sim' : 'Não'}</dd>
              </div>
              {data.documentType && (
                <div>
                  <dt>Titular</dt>
                  <dd>{data.documentType === 'cpf' ? 'Pessoa física (CPF)' : 'Pessoa jurídica (CNPJ)'}</dd>
                </div>
              )}
              {data.bankAccount && (
                <div>
                  <dt>Conta bancária</dt>
                  <dd>
                    Banco {data.bankAccount.bank} · conta final {data.bankAccount.lastFourDigits}
                  </dd>
                </div>
              )}
              {data.updatedAt && (
                <div>
                  <dt>Atualizada em</dt>
                  <dd>{dateTime(data.updatedAt)}</dd>
                </div>
              )}
            </dl>
            {data.status === 'notStarted' &&
              (formOpen ? (
                <RecipientForm
                  onCancel={() => {
                    setFormOpen(false);
                    heading.current?.focus();
                  }}
                  onRegistered={() => {
                    setFormOpen(false);
                    setRegistered(true);
                    heading.current?.focus();
                  }}
                />
              ) : (
                <div>
                  <button type="button" className="button red" onClick={() => setFormOpen(true)}>
                    Cadastrar conta de recebimento
                  </button>
                </div>
              ))}
            {(data.status === 'pending' || data.status === 'inReview') && <Verification recipient={data} />}
          </>
        )
      )}
    </section>
  );
}
