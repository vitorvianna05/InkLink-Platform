// Tokenização do Pagar.me (decisão 0022, ponto 20): `tokenizecard.js` carregado somente por este
// módulo, com a chave pública recebida da configuração do canal. O script lê os campos marcados com
// `data-pagarmecheckout-element` no formulário `data-pagarmecheckout-form`, envia o cartão
// diretamente à API de tokens do provedor e devolve um token de uso único (válido por 60 s). O número
// do cartão nunca passa pelo BFF, pelo Gateway ou pelos serviços. A CSP da publicação libera
// https://checkout.pagar.me (script), https://api.mundipagg.com e https://api.pagar.me (conexão) e
// https://checkout.mundipagg.com (imagem da bandeira, inserida pelo script no elemento `brand`).
// Comportamento observado no script em 09/12/2026: o envio é interceptado na fase de bolha, o sucesso
// recebe `pagarmetoken-<índice>` e o retorno false cancela o envio nativo e reabilita os campos.

export const PAGARME_TOKENIZE_SCRIPT = 'https://checkout.pagar.me/v1/tokenizecard.js';

type SuccessCallback = (data: unknown) => boolean;
type FailCallback = (error: unknown) => void;

interface PagarmeCheckout {
  init(success: SuccessCallback, fail: FailCallback): void;
}

declare global {
  interface Window {
    PagarmeCheckout?: PagarmeCheckout;
  }
}

export interface PagarmeHandlers {
  onToken(token: string): void;
  onError(): void;
}

let loading: { publicKey: string; promise: Promise<PagarmeCheckout> } | null = null;

/** Carrega o script uma vez por chave pública; a troca de chave substitui o script anterior. */
export function loadPagarmeCheckout(publicKey: string): Promise<PagarmeCheckout> {
  if (loading?.publicKey === publicKey) return loading.promise;
  document.querySelectorAll('script[data-inklink-tokenization="pagarme"]').forEach((node) => node.remove());
  const promise = new Promise<PagarmeCheckout>((resolve, reject) => {
    const script = document.createElement('script');
    script.src = PAGARME_TOKENIZE_SCRIPT;
    script.async = true;
    script.setAttribute('data-pagarmecheckout-app-id', publicKey);
    script.setAttribute('data-inklink-tokenization', 'pagarme');
    script.addEventListener('load', () => (window.PagarmeCheckout ? resolve(window.PagarmeCheckout) : reject(new Error('PagarmeCheckout indisponível'))));
    script.addEventListener('error', () => reject(new Error('Falha ao carregar tokenizecard.js')));
    document.head.appendChild(script);
  });
  loading = { publicKey, promise };
  // Falha (rede, bloqueador, CSP): permite uma nova tentativa ao reabrir o formulário.
  promise.catch(() => {
    if (loading?.promise === promise) loading = null;
  });
  return promise;
}

/** Token entregue pelo script: no retorno do sucesso (`pagarmetoken`/`pagarmetoken-0`) ou no campo oculto que ele insere. */
export function readPagarmeToken(data: unknown, form: HTMLFormElement): string | null {
  if (data && typeof data === 'object') {
    for (const name of ['pagarmetoken', 'pagarmetoken-0']) {
      const value = (data as Record<string, unknown>)[name];
      if (typeof value === 'string' && value) return value;
    }
  }
  const hidden = form.querySelector<HTMLInputElement>('input[name="pagarmetoken-0"], input[name="pagarmetoken"]');
  return hidden?.value || null;
}

let active: { form: HTMLFormElement; handlers: PagarmeHandlers } | null = null;

/**
 * Liga o formulário montado ao script. `init` é chamado a cada montagem, porque o script procura os
 * formulários presentes no documento; os retornos consultam o formulário ativo, sem closures antigas.
 * O sucesso devolve false para impedir o envio nativo do formulário.
 */
export async function bindPagarmeForm(form: HTMLFormElement, publicKey: string, handlers: PagarmeHandlers): Promise<() => void> {
  const checkout = await loadPagarmeCheckout(publicKey);
  active = { form, handlers };
  checkout.init(
    (data) => {
      const current = active;
      if (!current) return false;
      const token = readPagarmeToken(data, current.form);
      current.form.querySelectorAll('input[name^="pagarmetoken"]').forEach((node) => node.remove());
      if (token) current.handlers.onToken(token);
      else current.handlers.onError();
      return false;
    },
    () => active?.handlers.onError(),
  );
  return () => {
    if (active?.form === form) active = null;
  };
}
