import { LockKeyhole } from 'lucide-react';
import { useEffect, useId, useRef, useState, type RefObject } from 'react';
import type { CardTokenizationKind } from '@/shared/api/contracts';
import { Field } from '@/shared/ui/Field';
import { bindPagarmeForm } from './pagarme';
import { cardDigits, simulatedCardToken } from './simulated';

export interface CardTokenization {
  kind: CardTokenizationKind;
  publicKey: string | null;
}

type CardField = 'holder' | 'number' | 'month' | 'year' | 'cvv';
export type CardErrors = Partial<Record<CardField, string>>;

const fieldOrder: CardField[] = ['holder', 'number', 'month', 'year', 'cvv'];
/** Sem resposta do componente do provedor neste prazo, o formulário volta a ficar disponível. */
const PROVIDER_TIMEOUT_MS = 30_000;

/** Conferência local antes da tokenização; o provedor continua sendo a autoridade sobre o cartão. */
export function validateCard(values: Record<CardField, string>, now: Date): CardErrors {
  const errors: CardErrors = {};
  if (!values.holder.trim()) errors.holder = 'Informe o nome impresso no cartão.';
  const number = cardDigits(values.number);
  if (/[^\d\s.-]/.test(values.number) || number.length < 13 || number.length > 19) errors.number = 'Informe o número do cartão, com 13 a 19 dígitos.';
  const month = Number(values.month.trim());
  if (!/^\d{1,2}$/.test(values.month.trim()) || month < 1 || month > 12) errors.month = 'Informe o mês com 2 dígitos (01 a 12).';
  const yearText = values.year.trim();
  const year = /^\d{2}$/.test(yearText) ? 2000 + Number(yearText) : /^\d{4}$/.test(yearText) ? Number(yearText) : Number.NaN;
  if (Number.isNaN(year)) errors.year = 'Informe o ano com 2 ou 4 dígitos.';
  else if (!errors.month && (year < now.getFullYear() || (year === now.getFullYear() && month < now.getMonth() + 1))) errors.year = 'O cartão está vencido. Confira mês e ano.';
  if (!/^\d{3,4}$/.test(values.cvv.trim())) errors.cvv = 'Informe o código de segurança com 3 ou 4 dígitos.';
  return errors;
}

interface CardTokenFormProps {
  tokenization: CardTokenization;
  submitLabel: string;
  /** Cobrança sendo criada: impede nova tokenização até a resposta. */
  busy: boolean;
  /** Recebe o token de uso único (válido por 60 s no Pagar.me); o chamador cria a cobrança na hora. */
  onToken: (token: string) => void;
}

/**
 * Formulário do cartão, isolado no módulo de tokenização do canal (decisão 0022). Os campos não têm
 * `name` e não são guardados em estado React: os valores são lidos do DOM apenas para validar e
 * tokenizar, e somente o token sai deste componente. Número e código de segurança são apagados
 * depois da tokenização.
 */
export function CardTokenForm({ tokenization, submitLabel, busy, onToken }: CardTokenFormProps) {
  const titleId = useId();
  const formRef = useRef<HTMLFormElement>(null);
  const holder = useRef<HTMLInputElement>(null);
  const number = useRef<HTMLInputElement>(null);
  const month = useRef<HTMLInputElement>(null);
  const year = useRef<HTMLInputElement>(null);
  const cvv = useRef<HTMLInputElement>(null);
  const [errors, setErrors] = useState<CardErrors>({});
  const [script, setScript] = useState<'loading' | 'ready' | 'failed'>('loading');
  const [tokenizing, setTokenizing] = useState(false);
  const [providerError, setProviderError] = useState<string | null>(null);
  const latest = useRef({ onToken, busy });
  const timer = useRef<number | undefined>(undefined);
  // O script do provedor desabilita os campos durante a tokenização e só os reabilita no retorno de
  // sucesso; em erro ou tempo esgotado, o formulário os reabilita (o React não controla `disabled` aqui).
  const enableFields = () => {
    for (const input of [holder, number, month, year, cvv]) input.current?.removeAttribute('disabled');
  };
  useEffect(() => {
    latest.current = { onToken, busy };
  });

  const simulated = tokenization.kind === 'simulated';
  const missingKey = !simulated && !tokenization.publicKey;
  const ready = simulated || (!missingKey && script === 'ready');
  const unavailable = missingKey || (!simulated && script === 'failed');

  // Pagar.me: carrega tokenizecard.js com a chave pública da configuração e liga este formulário.
  useEffect(() => {
    const form = formRef.current;
    if (simulated || !form || !tokenization.publicKey) return;
    let cancelled = false;
    let dispose: (() => void) | undefined;
    const settle = () => {
      window.clearTimeout(timer.current);
      setTokenizing(false);
      enableFields();
    };
    bindPagarmeForm(form, tokenization.publicKey, {
      onToken: (token) => {
        settle();
        if (number.current) number.current.value = '';
        if (cvv.current) cvv.current.value = '';
        latest.current.onToken(token);
      },
      onError: () => {
        settle();
        setProviderError('O provedor de pagamento não aceitou os dados do cartão. Confira número, validade e código de segurança.');
      },
    }).then(
      (cleanup) => {
        if (cancelled) cleanup();
        else {
          dispose = cleanup;
          setScript('ready');
        }
      },
      () => {
        if (!cancelled) setScript('failed');
      },
    );
    return () => {
      cancelled = true;
      window.clearTimeout(timer.current);
      dispose?.();
    };
  }, [simulated, tokenization.publicKey]);

  // Validação em captura: roda antes do listener do provedor e o interrompe quando há erro.
  useEffect(() => {
    const form = formRef.current;
    if (!form) return;
    const inputs: Record<CardField, RefObject<HTMLInputElement | null>> = { holder, number, month, year, cvv };
    const handle = (event: Event) => {
      const values = Object.fromEntries(fieldOrder.map((field) => [field, inputs[field].current?.value ?? ''])) as Record<CardField, string>;
      const found = validateCard(values, new Date());
      const first = fieldOrder.find((field) => found[field]);
      setErrors(found);
      setProviderError(null);
      if (first || latest.current.busy) {
        event.preventDefault();
        event.stopImmediatePropagation();
        if (first) inputs[first].current?.focus();
        return;
      }
      if (simulated) {
        // Nenhum dado sai do navegador: apenas bandeira e quatro últimos dígitos compõem o token simulado.
        event.preventDefault();
        const token = simulatedCardToken(values.number);
        if (number.current) number.current.value = '';
        if (cvv.current) cvv.current.value = '';
        latest.current.onToken(token);
        return;
      }
      setTokenizing(true);
      window.clearTimeout(timer.current);
      timer.current = window.setTimeout(() => {
        setTokenizing(false);
        enableFields();
        setProviderError('O provedor de pagamento não respondeu. Tente novamente ou pague com Pix.');
      }, PROVIDER_TIMEOUT_MS);
    };
    form.addEventListener('submit', handle, { capture: true });
    return () => form.removeEventListener('submit', handle, { capture: true });
  }, [simulated]);

  const element = (name: string) => ({ 'data-pagarmecheckout-element': name });

  return (
    <form
      ref={formRef}
      className="card-form"
      noValidate
      aria-labelledby={titleId}
      // O envio nativo nunca acontece: o token segue pela API do Payments.
      onSubmit={(event) => event.preventDefault()}
      {...(simulated ? {} : { 'data-pagarmecheckout-form': '' })}
    >
      <h3 id={titleId}>Dados do cartão</h3>
      <p className="muted card-form-note">
        <LockKeyhole size={16} aria-hidden="true" />
        {simulated
          ? 'Ambiente de desenvolvimento: o cartão é simulado neste navegador e nenhum dado dele é enviado.'
          : 'Os dados do cartão vão diretamente ao provedor de pagamento e não passam pelos servidores do InkLink.'}
      </p>
      <Field label="Nome impresso no cartão" error={errors.holder}>
        {(props) => <input {...props} ref={holder} autoComplete="cc-name" {...element('holder_name')} />}
      </Field>
      <Field label="Número do cartão" error={errors.number}>
        {(props) => <input {...props} ref={number} inputMode="numeric" autoComplete="cc-number" maxLength={23} {...element('number')} />}
      </Field>
      {!simulated && <span className="field-hint" aria-live="polite" {...element('brand')} />}
      <div className="card-form-row">
        <Field label="Mês" error={errors.month}>
          {(props) => <input {...props} ref={month} inputMode="numeric" autoComplete="cc-exp-month" placeholder="MM" maxLength={2} {...element('exp_month')} />}
        </Field>
        <Field label="Ano" error={errors.year}>
          {(props) => <input {...props} ref={year} inputMode="numeric" autoComplete="cc-exp-year" placeholder="AA" maxLength={4} {...element('exp_year')} />}
        </Field>
        <Field label="Código de segurança" error={errors.cvv}>
          {(props) => <input {...props} ref={cvv} inputMode="numeric" autoComplete="cc-csc" maxLength={4} {...element('cvv')} />}
        </Field>
      </div>
      {simulated && <p className="field-hint">Simulador: finais 0002 e 0051 são recusados, 3220 fica aguardando autenticação e os demais são aprovados.</p>}
      {missingKey && (
        <p className="notice error" role="alert">
          O pagamento com cartão não está configurado neste ambiente. Pague com Pix.
        </p>
      )}
      {!simulated && !missingKey && script === 'loading' && (
        <p className="muted" role="status">
          Carregando o formulário seguro do cartão…
        </p>
      )}
      {!simulated && script === 'failed' && (
        <p className="notice error" role="alert">
          Não foi possível carregar o componente seguro do cartão. Verifique bloqueadores de conteúdo e tente novamente, ou pague com Pix.
        </p>
      )}
      {providerError && (
        <p className="notice error" role="alert">
          {providerError}
        </p>
      )}
      <button type="submit" className="button red full" disabled={busy || tokenizing || !ready || unavailable}>
        {tokenizing ? 'Validando o cartão…' : busy ? 'Enviando…' : submitLabel}
      </button>
    </form>
  );
}
