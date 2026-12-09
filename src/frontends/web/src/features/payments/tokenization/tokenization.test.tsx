import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { CardTokenForm } from './CardTokenForm';
import { PAGARME_TOKENIZE_SCRIPT } from './pagarme';

type Success = (data: Record<string, string>) => unknown;
type Fail = (error: unknown) => void;

/**
 * Substituto do tokenizecard.js com o comportamento observado no script do provedor: escuta o envio
 * na fase de bolha, impede o envio nativo, desabilita os campos marcados e entrega o token em
 * `pagarmetoken-0` (também num campo oculto). O retorno false do sucesso cancela o envio.
 */
function fakeProvider(outcome: 'token' | 'error' | 'silent') {
  const requests: Record<string, string>[] = [];
  const init = vi.fn((success: Success, fail: Fail) => {
    document.querySelectorAll<HTMLFormElement>('form[data-pagarmecheckout-form]').forEach((form) => {
      form.addEventListener('submit', (event) => {
        event.preventDefault();
        const fields = form.querySelectorAll<HTMLInputElement>('input[data-pagarmecheckout-element]');
        requests.push(Object.fromEntries([...fields].map((input) => [input.dataset.pagarmecheckoutElement!, input.value])));
        fields.forEach((input) => input.setAttribute('disabled', 'disabled'));
        queueMicrotask(() => {
          if (outcome === 'silent') return;
          if (outcome === 'error') {
            fail({ statusCode: 422 });
            return;
          }
          const hidden = Object.assign(document.createElement('input'), { type: 'hidden', name: 'pagarmetoken-0', value: 'token_abc' });
          form.appendChild(hidden);
          if (success({ 'pagarmetoken-0': 'token_abc' }) === false) fields.forEach((input) => input.removeAttribute('disabled'));
        });
      });
    });
  });
  return { init, requests };
}

async function loadScript(publicKey: string, provider: ReturnType<typeof fakeProvider>) {
  const script = await waitFor(() => {
    const found = document.head.querySelector<HTMLScriptElement>(`script[data-pagarmecheckout-app-id="${publicKey}"]`);
    expect(found).not.toBeNull();
    return found!;
  });
  expect(script.src).toBe(PAGARME_TOKENIZE_SCRIPT);
  window.PagarmeCheckout = { init: provider.init };
  script.dispatchEvent(new Event('load'));
  await waitFor(() => expect(provider.init).toHaveBeenCalledTimes(1));
}

async function fill(user: ReturnType<typeof userEvent.setup>) {
  await user.type(screen.getByLabelText('Nome impresso no cartão'), 'JULIA VIEIRA');
  await user.type(screen.getByLabelText('Número do cartão'), '4111111111111111');
  await user.type(screen.getByLabelText('Mês'), '12');
  await user.type(screen.getByLabelText('Ano'), '2030');
  await user.type(screen.getByLabelText('Código de segurança'), '123');
}

afterEach(() => {
  delete window.PagarmeCheckout;
  vi.useRealTimers();
});

describe('tokenização pelo componente do provedor', () => {
  it('carrega o script com a chave pública, entrega só o token e apaga número e código', async () => {
    const provider = fakeProvider('token');
    const onToken = vi.fn();
    const user = userEvent.setup();
    render(<CardTokenForm tokenization={{ kind: 'pagarme', publicKey: 'pk_test_a' }} submitLabel="Pagar com cartão" busy={false} onToken={onToken} />);
    expect(screen.getByText('Carregando o formulário seguro do cartão…')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Pagar com cartão' })).toBeDisabled();
    await loadScript('pk_test_a', provider);
    const form = screen.getByRole('form', { name: 'Dados do cartão' });
    expect(form).toHaveAttribute('data-pagarmecheckout-form');
    // Nenhum campo do cartão tem name: nada dele entra num envio de formulário.
    form.querySelectorAll('input').forEach((input) => expect(input).not.toHaveAttribute('name'));

    // Dados inválidos não chegam ao provedor.
    await user.click(screen.getByRole('button', { name: 'Pagar com cartão' }));
    expect(provider.requests).toHaveLength(0);
    expect(screen.getByLabelText('Nome impresso no cartão')).toHaveFocus();

    await fill(user);
    await user.click(screen.getByRole('button', { name: 'Pagar com cartão' }));
    await waitFor(() => expect(onToken).toHaveBeenCalledWith('token_abc'));
    expect(provider.requests).toEqual([{ holder_name: 'JULIA VIEIRA', number: '4111111111111111', exp_month: '12', exp_year: '2030', cvv: '123' }]);
    expect(screen.getByLabelText('Número do cartão')).toHaveValue('');
    expect(screen.getByLabelText('Código de segurança')).toHaveValue('');
    expect(screen.getByLabelText('Número do cartão')).toBeEnabled();
    expect(form.querySelector('input[name^="pagarmetoken"]')).toBeNull();
  });

  it('recusa do provedor mostra a mensagem e reabilita os campos', async () => {
    const provider = fakeProvider('error');
    const onToken = vi.fn();
    const user = userEvent.setup();
    render(<CardTokenForm tokenization={{ kind: 'pagarme', publicKey: 'pk_test_b' }} submitLabel="Pagar com cartão" busy={false} onToken={onToken} />);
    await loadScript('pk_test_b', provider);
    await fill(user);
    await user.click(screen.getByRole('button', { name: 'Pagar com cartão' }));
    expect(await screen.findByText(/O provedor de pagamento não aceitou os dados do cartão/)).toBeInTheDocument();
    expect(screen.getByLabelText('Número do cartão')).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Pagar com cartão' })).toBeEnabled();
    expect(onToken).not.toHaveBeenCalled();
  });

  it('sem resposta do provedor, o formulário volta a ficar disponível', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const provider = fakeProvider('silent');
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    render(<CardTokenForm tokenization={{ kind: 'pagarme', publicKey: 'pk_test_c' }} submitLabel="Pagar com cartão" busy={false} onToken={vi.fn()} />);
    await loadScript('pk_test_c', provider);
    await fill(user);
    await user.click(screen.getByRole('button', { name: 'Pagar com cartão' }));
    expect(screen.getByRole('button', { name: 'Validando o cartão…' })).toBeDisabled();
    await vi.advanceTimersByTimeAsync(30_100);
    expect(await screen.findByText(/O provedor de pagamento não respondeu/)).toBeInTheDocument();
    expect(screen.getByLabelText('Número do cartão')).toBeEnabled();
  });

  it('falha ao carregar o script ou chave ausente oferece o Pix', async () => {
    const { unmount } = render(<CardTokenForm tokenization={{ kind: 'pagarme', publicKey: null }} submitLabel="Pagar com cartão" busy={false} onToken={vi.fn()} />);
    expect(screen.getByRole('alert')).toHaveTextContent('O pagamento com cartão não está configurado neste ambiente. Pague com Pix.');
    unmount();
    render(<CardTokenForm tokenization={{ kind: 'pagarme', publicKey: 'pk_test_d' }} submitLabel="Pagar com cartão" busy={false} onToken={vi.fn()} />);
    const script = await waitFor(() => document.head.querySelector<HTMLScriptElement>('script[data-pagarmecheckout-app-id="pk_test_d"]')!);
    script.dispatchEvent(new Event('error'));
    expect(await screen.findByText(/Não foi possível carregar o componente seguro do cartão/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Pagar com cartão' })).toBeDisabled();
  });
});
