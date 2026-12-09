import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Charge, Engagement } from '@/shared/api/contracts';
import { charge, conversation, engagement, proposal } from '@/test/fixtures';
import { artist, client, page, paymentsConfiguration, problem, recipient, renderApp, signedIn } from '@/test/render';
import { server } from '@/test/server';
import { detectBrand, simulatedCardToken } from './tokenization/simulated';

// Primeira renderização: sessão, atendimento, configuração e cobrança em sequência; folga sob carga da suíte.
const firstRender = { timeout: 5_000 };
const pendingEngagement = () => engagement({ currentProposal: { ...proposal, state: 'PaymentPending' } });
const acceptedEngagement = () => engagement({ state: 'Agreed', currentProposal: { ...proposal, state: 'Accepted', acceptedAt: '2026-12-09T15:05:00Z' } });

/** Atendimento, propostas, ciclo, conversa e agenda; cobranças conforme o teste. */
function backend(current: () => Engagement, charges: () => Charge[] = () => []) {
  server.use(
    http.get('/api/v3/engagements/e1', () => HttpResponse.json(current())),
    http.get('/api/v2/engagements/e1/proposals', () => HttpResponse.json(page(current().currentProposal ? [current().currentProposal] : []))),
    http.get('/api/v2/engagements/e1/lifecycle', () => HttpResponse.json({ requiresReservation: false, state: current().state, operations: [] })),
    http.get('/api/v1/conversations', () => HttpResponse.json(page([conversation()]))),
    http.get('/api/v1/scheduling/calendar', () => HttpResponse.json(page([]))),
    http.get('/api/v1/payments/charges', ({ request }) => {
      expect(new URL(request.url).searchParams.get('engagementId')).toBe('e1');
      return HttpResponse.json(page(charges()));
    }),
    http.get('/api/v1/payments/charges/:id', ({ params }) => {
      const found = charges().find((item) => item.id === params.id);
      return found ? HttpResponse.json(found) : problem(404, 'payments.charge_not_found');
    }),
  );
}

async function openCheckout(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: 'Aceitar e pagar' }, firstRender));
  return screen.getByRole('dialog', { name: 'Aceitar e pagar' });
}

async function fillCard(user: ReturnType<typeof userEvent.setup>, dialog: HTMLElement, number: string) {
  await user.type(within(dialog).getByLabelText('Nome impresso no cartão'), 'JULIA VIEIRA');
  await user.type(within(dialog).getByLabelText('Número do cartão'), number);
  await user.type(within(dialog).getByLabelText('Mês'), '12');
  await user.type(within(dialog).getByLabelText('Ano'), '2030');
  await user.type(within(dialog).getByLabelText('Código de segurança'), '123');
}

afterEach(() => {
  vi.useRealTimers();
});

describe('tokenização simulada', () => {
  it('gera sim_<bandeira>_<final> sem outros dados do cartão', () => {
    expect(simulatedCardToken('4000 0000 0000 0002')).toBe('sim_visa_0002');
    expect(simulatedCardToken('5555-5555-5555-4444')).toBe('sim_mastercard_4444');
    expect(simulatedCardToken('2221000000003220')).toBe('sim_mastercard_3220');
    expect(simulatedCardToken('378282246310005')).toBe('sim_amex_0005');
    expect(detectBrand('6362970000457013')).toBe('elo');
    expect(detectBrand('4011780000000051')).toBe('elo');
    expect(detectBrand('9999000000000000')).toBe('visa');
  });
});

// Formulários longos e consultas periódicas: limite maior quando a suíte roda em paralelo.
describe('aceitar e pagar (cliente)', { timeout: 15_000 }, () => {
  it('Pix: QR Code, copia e cola, validade e consulta até o pagamento e o aceite confirmados', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    signedIn(client);
    let state = engagement();
    let current: Charge | null = null;
    backend(
      () => state,
      () => (current ? [current] : []),
    );
    server.use(
      http.post('/api/v1/payments/charges', () => {
        current = charge();
        state = pendingEngagement();
        return HttpResponse.json(current, { status: 201, headers: { Location: '/api/v1/payments/charges/ch1' } });
      }),
    );
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/atendimentos/e1');
    const dialog = await openCheckout(user);
    expect(dialog).toContainElement(document.activeElement as HTMLElement);
    await user.click(within(dialog).getByRole('button', { name: /Confirmar e gerar Pix/ }));

    const heading = await screen.findByRole('heading', { name: 'Pague com Pix para concluir o aceite' });
    await waitFor(() => expect(heading).toHaveFocus());
    expect(screen.getByRole('img', { name: /QR Code do Pix/ })).toBeInTheDocument();
    expect(screen.getByLabelText('Código Pix copia e cola')).toHaveValue(charge().pix!.copyPaste);
    expect(screen.getByText(/Válido até/)).toBeInTheDocument();
    // Proposta vigente (PaymentPending) e cobrança pendente.
    expect((await screen.findAllByText('Aguardando pagamento', { selector: '.status' })).length).toBeGreaterThanOrEqual(2);
    await user.click(screen.getByRole('button', { name: 'Copiar código' }));
    expect(await screen.findByText('Código copiado.')).toBeInTheDocument();
    expect(await navigator.clipboard.readText()).toBe(charge().pix!.copyPaste);

    // O provedor confirma: a consulta periódica mostra o pagamento e aguarda o aceite por evento.
    current = charge({ status: 'paid', paidAt: '2026-12-09T15:05:00Z' });
    await vi.advanceTimersByTimeAsync(3_100);
    expect(await screen.findByText('Pagamento confirmado. Confirmando o aceite da proposta…')).toBeInTheDocument();
    expect(screen.queryByText('Aceita em', { exact: false })).not.toBeInTheDocument();

    state = acceptedEngagement();
    await vi.advanceTimersByTimeAsync(3_100);
    expect(await screen.findByText(/A proposta está aceita: combine a data da sessão pela conversa/)).toBeInTheDocument();
    expect(screen.getByText(/Aceita em/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Aceitar e pagar' })).not.toBeInTheDocument();
  });

  it('cartão: recusado com mensagem e nova tentativa; nenhum dado do cartão sai do navegador', async () => {
    signedIn(client);
    let state = engagement();
    let current: Charge | null = null;
    const bodies: Promise<string>[] = [];
    const record = ({ request }: { request: Request }) => {
      bodies.push(request.clone().text());
    };
    server.events.on('request:start', record);
    const posted: { body: Record<string, unknown>; key: string | null }[] = [];
    backend(
      () => state,
      () => (current ? [current] : []),
    );
    server.use(
      http.post('/api/v1/payments/charges', async ({ request }) => {
        const body = (await request.json()) as Record<string, unknown>;
        posted.push({ body, key: request.headers.get('Idempotency-Key') });
        if (body.cardToken === 'sim_visa_0002') {
          current = charge({ method: 'card', status: 'refused', failureReason: 'cardDeclined', pix: null, card: { brand: 'visa', lastFourDigits: '0002' } });
        } else {
          current = charge({ id: 'ch2', method: 'card', status: 'paid', paidAt: '2026-12-09T15:01:00Z', pix: null, card: { brand: 'mastercard', lastFourDigits: '4444' } });
          state = pendingEngagement();
        }
        return HttpResponse.json(current, { status: 201 });
      }),
    );
    try {
      const user = userEvent.setup();
      renderApp('/atendimentos/e1');
      let dialog = await openCheckout(user);
      await user.click(within(dialog).getByRole('radio', { name: /Cartão de crédito/ }));
      expect(within(dialog).getByText(/o cartão é simulado neste navegador/)).toBeInTheDocument();
      // Validação local antes da tokenização.
      await user.click(within(dialog).getByRole('button', { name: /Pagar .* com cartão/ }));
      expect(within(dialog).getByText('Informe o número do cartão, com 13 a 19 dígitos.')).toBeInTheDocument();
      expect(within(dialog).getByLabelText('Nome impresso no cartão')).toHaveFocus();
      expect(posted).toHaveLength(0);

      await fillCard(user, dialog, '4000 0000 0000 0002');
      await user.click(within(dialog).getByRole('button', { name: /Pagar .* com cartão/ }));
      expect(await screen.findByRole('heading', { name: 'Pagamento recusado' })).toBeInTheDocument();
      expect(screen.getByText(/O cartão foi recusado pelo banco emissor/)).toBeInTheDocument();
      expect(screen.getByText('Cartão Visa final 0002')).toBeInTheDocument();
      expect(posted[0]!.body).toEqual({ engagementId: 'e1', proposalId: 'p1', method: 'card', cardToken: 'sim_visa_0002' });

      dialog = await (async () => {
        await user.click(screen.getByRole('button', { name: 'Tentar pagar novamente' }));
        return screen.getByRole('dialog', { name: 'Aceitar e pagar' });
      })();
      await user.click(within(dialog).getByRole('radio', { name: /Cartão de crédito/ }));
      await fillCard(user, dialog, '5555555555554444');
      await user.click(within(dialog).getByRole('button', { name: /Pagar .* com cartão/ }));
      expect(await screen.findByText('Pagamento confirmado. Confirmando o aceite da proposta…')).toBeInTheDocument();
      expect(posted[1]!.body).toEqual({ engagementId: 'e1', proposalId: 'p1', method: 'card', cardToken: 'sim_mastercard_4444' });
      // Token novo e de uso único: cada tentativa tem a própria chave de idempotência.
      expect(posted[1]!.key).not.toBe(posted[0]!.key);

      const sent = (await Promise.all(bodies)).join('\n');
      for (const secret of ['4000000000000002', '4000 0000 0000 0002', '5555555555554444', 'JULIA VIEIRA', '"123"', '2030']) expect(sent).not.toContain(secret);
    } finally {
      server.events.removeListener('request:start', record);
    }
  });

  it('cartão aguardando autenticação pode ser cancelado para trocar o meio de pagamento', async () => {
    signedIn(client);
    let state = pendingEngagement();
    let current = charge({ method: 'card', pix: null, card: { brand: 'mastercard', lastFourDigits: '3220' } });
    let cancelKey: string | null = null;
    backend(
      () => state,
      () => [current],
    );
    server.use(
      http.post('/api/v1/payments/charges/ch1/cancellation', ({ request }) => {
        cancelKey = request.headers.get('Idempotency-Key');
        current = { ...current, status: 'canceled', failureReason: 'canceled' };
        state = engagement();
        return HttpResponse.json(current);
      }),
    );
    const user = userEvent.setup();
    renderApp('/atendimentos/e1');
    expect(await screen.findByRole('heading', { name: 'Aguardando a autenticação do cartão' }, firstRender)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cancelar e trocar meio de pagamento' }));
    expect(await screen.findByRole('heading', { name: 'Pagamento cancelado' })).toBeInTheDocument();
    expect(screen.getByText(/cancelado antes da confirmação. Nada foi cobrado/)).toBeInTheDocument();
    expect(cancelKey).toMatch(/^[0-9a-f-]{36}$/);
    expect(await screen.findByRole('button', { name: 'Tentar pagar novamente' })).toBeInTheDocument();
  });

  it('recarregar restaura a cobrança pendente do backend e o simulador de desenvolvimento envia o resultado', async () => {
    signedIn(client);
    let outcome: unknown = null;
    backend(pendingEngagement, () => [charge()]);
    server.use(
      http.post('/api/v1/payments/simulator/charges/ch1/outcome', async ({ request }) => {
        outcome = { body: await request.json(), key: request.headers.get('Idempotency-Key') };
        return new HttpResponse(null, { status: 202 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/atendimentos/e1');
    expect(await screen.findByRole('heading', { name: 'Pague com Pix para concluir o aceite' }, firstRender)).toBeInTheDocument();
    expect(screen.getByRole('img', { name: /QR Code do Pix/ })).toBeInTheDocument();
    expect(screen.getAllByText('Aguardando pagamento', { selector: '.status' }).length).toBeGreaterThanOrEqual(2);
    expect(screen.queryByRole('button', { name: 'Aceitar e pagar' })).not.toBeInTheDocument();
    const simulator = screen.getByRole('group', { name: /Somente desenvolvimento/ });
    await user.click(within(simulator).getByRole('button', { name: 'Simular pagamento confirmado' }));
    await waitFor(() => expect(outcome).toEqual({ body: { outcome: 'paid' }, key: expect.stringMatching(/^[0-9a-f-]{36}$/) as unknown }));
  });

  it('fora do ambiente simulado o controle de simulação não aparece', async () => {
    signedIn(client);
    backend(pendingEngagement, () => [charge()]);
    server.use(http.get('/api/v1/payments/configuration', () => HttpResponse.json(paymentsConfiguration({ cardTokenization: { kind: 'pagarme', publicKey: 'pk_test_x' } }))));
    renderApp('/atendimentos/e1');
    expect(await screen.findByRole('heading', { name: 'Pague com Pix para concluir o aceite' }, firstRender)).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByText(/Somente desenvolvimento/)).not.toBeInTheDocument());
    expect(screen.queryByRole('button', { name: 'Simular pagamento confirmado' })).not.toBeInTheDocument();
  });

  it('cobrança já em andamento (409) carrega e mostra a cobrança ativa', async () => {
    signedIn(client);
    let state = engagement();
    const active = charge({ id: 'ch9' });
    backend(
      () => state,
      () => [active],
    );
    // A lista ainda não refletia a cobrança criada em outra aba.
    server.use(
      http.get('/api/v1/payments/charges', () => HttpResponse.json(page([]))),
      http.post('/api/v1/payments/charges', () => {
        state = pendingEngagement();
        return problem(409, 'payments.charge_in_progress', { activeChargeId: 'ch9' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/atendimentos/e1');
    const dialog = await openCheckout(user);
    await user.click(within(dialog).getByRole('button', { name: /Confirmar e gerar Pix/ }));
    expect(await screen.findByText('Já existe um pagamento em andamento para esta proposta. Esta é a situação dele.')).toBeInTheDocument();
    expect(await screen.findByRole('heading', { name: 'Pague com Pix para concluir o aceite' })).toBeInTheDocument();
    expect(screen.queryByRole('dialog', { name: 'Aceitar e pagar' })).not.toBeInTheDocument();
  });

  it('provedor indisponível mantém a chave na nova tentativa; artista sem recebedor ativo é explicado', async () => {
    signedIn(client);
    backend(() => engagement());
    const keys: (string | null)[] = [];
    server.use(
      http.post('/api/v1/payments/charges', ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key'));
        return keys.length === 1 ? problem(503, 'payments.provider_unavailable') : problem(409, 'payments.recipient_inactive');
      }),
    );
    const user = userEvent.setup();
    renderApp('/atendimentos/e1');
    const dialog = await openCheckout(user);
    await user.click(within(dialog).getByRole('button', { name: /Confirmar e gerar Pix/ }));
    expect(await within(dialog).findByText(/O provedor de pagamento está indisponível. Nada foi cobrado/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: /Confirmar e gerar Pix/ }));
    expect(await within(dialog).findByText(/A conta de recebimento do artista não está ativa no momento/)).toBeInTheDocument();
    expect(keys).toHaveLength(2);
    expect(keys[1]).toBe(keys[0]);
  });

  it('Pix expirado informa que nada foi cobrado e permite pagar de novo; liberação pendente aguarda Engagements', async () => {
    signedIn(client);
    const expired = charge({ status: 'expired', failureReason: 'expired' });
    backend(pendingEngagement, () => [expired]);
    renderApp('/atendimentos/e1');
    expect(await screen.findByRole('heading', { name: 'Pagamento expirado' }, firstRender)).toBeInTheDocument();
    expect(screen.getByText('O prazo para pagar terminou sem confirmação. Nada foi cobrado.')).toBeInTheDocument();
    expect(screen.getByText('Liberando a proposta para uma nova tentativa…')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Tentar pagar novamente' })).not.toBeInTheDocument();
    expect(screen.queryByRole('img', { name: /QR Code do Pix/ })).not.toBeInTheDocument();
  });

  it('Pix expirado com a proposta já liberada oferece nova tentativa', async () => {
    signedIn(client);
    backend(
      () => engagement(),
      () => [charge({ status: 'expired', failureReason: 'expired' })],
    );
    renderApp('/atendimentos/e1');
    expect(await screen.findByRole('heading', { name: 'Pagamento expirado' }, firstRender)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Tentar pagar novamente' })).toBeInTheDocument();
    expect(screen.getAllByText('Aguardando aceite').length).toBeGreaterThan(0);
  });
});

describe('pagamento na visão do artista', () => {
  it('mostra situação, valor total, taxa da plataforma e parte do artista, sem dados de Pix ou cartão', async () => {
    signedIn(artist, true);
    backend(acceptedEngagement, () => [charge({ status: 'paid', paidAt: '2026-12-09T15:05:00Z', pix: null, card: null })]);
    renderApp('/estudio/atendimentos/e1');
    const section = (await screen.findByRole('heading', { name: 'Pagamento do cliente' }, firstRender)).closest('section')!;
    expect(within(section).getByText('Pago')).toBeInTheDocument();
    expect(within(section).getByText('Valor total').nextElementSibling).toHaveTextContent('R$ 450,00');
    expect(within(section).getByText('Taxa da plataforma (10%)').nextElementSibling).toHaveTextContent('R$ 45,00');
    expect(within(section).getByText('Parte do artista').nextElementSibling).toHaveTextContent('R$ 405,00');
    expect(screen.queryByText(/copia e cola/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/final \d{4}/)).not.toBeInTheDocument();
  });

  it('proposta reservada aparece como aguardando pagamento e não oferece substituição', async () => {
    signedIn(artist, true);
    backend(pendingEngagement, () => [charge({ pix: null })]);
    renderApp('/estudio/atendimentos/e1');
    expect(await screen.findByRole('heading', { name: 'Pagamento do cliente' }, firstRender)).toBeInTheDocument();
    expect(screen.getAllByText('Aguardando pagamento').length).toBeGreaterThanOrEqual(2);
    expect(screen.getByText(/Aguardando a confirmação do pagamento do cliente/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Enviar proposta' })).not.toBeInTheDocument();
  });
});

describe('conta de recebimento do artista', { timeout: 15_000 }, () => {
  function studio() {
    server.use(
      http.get('/api/v1/finance/dashboard', () => problem(503, 'finance.source_unavailable')),
      http.get('/api/v3/engagements', () => HttpResponse.json(page([]))),
      http.get('/api/v1/conversations', () => HttpResponse.json(page([]))),
    );
  }

  function fill(label: string, value: string) {
    fireEvent.change(screen.getByLabelText(label), { target: { value } });
  }

  it('cadastro com CPF envia os dados do contrato e mostra a conta ativa mascarada', async () => {
    signedIn(artist, true);
    studio();
    let current = recipient({ status: 'notStarted', canReceive: false, documentType: null, bankAccount: null, updatedAt: null });
    let sent: { body: unknown; key: string | null } | null = null;
    server.use(
      http.get('/api/v1/payments/recipients/me', () => HttpResponse.json(current)),
      http.post('/api/v1/payments/recipients/me', async ({ request }) => {
        sent = { body: await request.json(), key: request.headers.get('Idempotency-Key') };
        current = recipient({ bankAccount: { bank: '341', lastFourDigits: '3456' } });
        return HttpResponse.json(current, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/estudio');
    expect(await screen.findByText('Não cadastrada', undefined, firstRender)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cadastrar conta de recebimento' }));
    expect(screen.getByRole('heading', { name: 'Cadastrar conta de recebimento' })).toHaveFocus();

    fill('CPF', '123.456.789-09');
    fill('Nome completo', 'Rafael Moura');
    fill('E-mail', 'rafael@example.test');
    fill('Telefone com DDD', '(11) 98765-4321');
    fill('Data de nascimento', '1990-05-10');
    fill('Renda mensal (R$)', '5.000,00');
    fill('Profissão', 'Tatuador');
    fill('CEP', '01001-000');
    fill('Rua', 'Rua A');
    fill('Número', '100');
    fill('Bairro', 'Centro');
    fill('Cidade', 'São Paulo');
    await user.selectOptions(screen.getByLabelText('UF'), 'SP');
    fill('Nome do titular da conta', 'Rafael Moura');
    fill('Código do banco', '341');
    fill('Agência', '1234');
    fill('Conta', '123456');
    fill('Dígito da conta', '7');
    await user.click(screen.getByRole('button', { name: 'Enviar cadastro' }));

    expect(await screen.findByText('Cadastro enviado ao provedor de pagamento.')).toBeInTheDocument();
    expect(screen.getByText('Ativa')).toBeInTheDocument();
    expect(screen.getByText('Banco 341 · conta final 3456')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Conta de recebimento' })).toHaveFocus();
    expect(sent!.key).toMatch(/^[0-9a-f-]{36}$/);
    expect(sent!.body).toEqual({
      documentType: 'cpf',
      document: '123.456.789-09',
      name: 'Rafael Moura',
      tradingName: null,
      email: 'rafael@example.test',
      phone: '(11) 98765-4321',
      birthdate: '1990-05-10',
      monthlyIncome: 5000,
      annualRevenue: null,
      occupation: 'Tatuador',
      address: { street: 'Rua A', number: '100', complement: null, neighborhood: 'Centro', city: 'São Paulo', state: 'SP', zipCode: '01001-000' },
      representative: null,
      bankAccount: { holderName: 'Rafael Moura', bank: '341', branch: '1234', branchDigit: null, account: '123456', accountDigit: '7', type: 'checking' },
    });
  });

  it('valida localmente, exige o representante para CNPJ e mostra os erros por campo do backend', async () => {
    signedIn(artist, true);
    studio();
    let posts = 0;
    server.use(
      http.get('/api/v1/payments/recipients/me', () => HttpResponse.json(recipient({ status: 'notStarted', canReceive: false, documentType: null, bankAccount: null, updatedAt: null }))),
      http.post('/api/v1/payments/recipients/me', () => {
        posts++;
        return problem(400, 'validation', {
          errors: { document: ['O CNPJ não confere com a Receita.'], 'bankAccount.account': ['Conta não encontrada no banco informado.'], extra: ['Revise o cadastro.'] },
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/estudio');
    await user.click(await screen.findByRole('button', { name: 'Cadastrar conta de recebimento' }, firstRender));
    await user.click(screen.getByRole('button', { name: 'Enviar cadastro' }));
    expect(screen.getByText('Informe um CPF válido.')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByLabelText('CPF')).toHaveFocus());
    expect(posts).toBe(0);

    await user.selectOptions(screen.getByLabelText('Tipo de pessoa'), 'cnpj');
    expect(screen.getByRole('group', { name: 'Representante legal' })).toBeInTheDocument();
    expect(screen.getByLabelText('Razão social')).toBeInTheDocument();
    expect(screen.queryByLabelText('Data de nascimento')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Enviar cadastro' }));
    expect(screen.getByText('Informe o CPF válido do representante.')).toBeInTheDocument();
    expect(screen.getByText('Informe o faturamento anual em reais.')).toBeInTheDocument();

    fill('CNPJ', '11.222.333/0001-81');
    fill('Razão social', 'Moura Tattoo Ltda');
    fill('E-mail', 'contato@moura.test');
    fill('Telefone com DDD', '1133334444');
    fill('Faturamento anual (R$)', '240000');
    fill('Nome completo do representante', 'Rafael Moura');
    fill('CPF do representante', '12345678909');
    fill('E-mail do representante', 'rafael@moura.test');
    fill('Telefone do representante', '11987654321');
    fill('Nascimento do representante', '1990-05-10');
    fill('Renda mensal do representante (R$)', '8000');
    fill('Profissão do representante', 'Tatuador');
    fill('CEP', '01001000');
    fill('Rua', 'Rua A');
    fill('Número', '100');
    fill('Bairro', 'Centro');
    fill('Cidade', 'São Paulo');
    await user.selectOptions(screen.getByLabelText('UF'), 'SP');
    fill('Nome do titular da conta', 'Moura Tattoo Ltda');
    fill('Código do banco', '341');
    fill('Agência', '1234');
    fill('Conta', '123456');
    fill('Dígito da conta', '7');
    await user.click(screen.getByRole('button', { name: 'Enviar cadastro' }));

    expect(await screen.findByText('O CNPJ não confere com a Receita.')).toBeInTheDocument();
    expect(screen.getByLabelText('CNPJ')).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByText('Conta não encontrada no banco informado.')).toBeInTheDocument();
    expect(screen.getByLabelText('Conta')).toHaveAttribute('aria-invalid', 'true');
    expect(within(screen.getByRole('form', { name: 'Cadastrar conta de recebimento' })).getByRole('alert')).toHaveTextContent('Revise os dados: Revise o cadastro.');
    await waitFor(() => expect(screen.getByLabelText('CNPJ')).toHaveFocus());
    expect(posts).toBe(1);
  });

  it('verificação pendente gera o link e o abre em nova aba sem acesso à janela de origem', async () => {
    signedIn(artist, true);
    studio();
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    server.use(
      http.get('/api/v1/payments/recipients/me', () => HttpResponse.json(recipient({ status: 'pending', canReceive: false }))),
      http.post('/api/v1/payments/recipients/me/verification-link', () =>
        HttpResponse.json({ verificationUrl: 'https://verificacao.example.test/kyc/abc', expiresAt: '2026-12-09T16:00:00Z' }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/estudio');
    expect(await screen.findByText('Verificação pendente', undefined, firstRender)).toBeInTheDocument();
    expect(screen.getByText('Banco 341 · conta final 4567')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Verificar identidade' }));
    await waitFor(() => expect(open).toHaveBeenCalledWith('https://verificacao.example.test/kyc/abc', '_blank', 'noopener,noreferrer'));
    const link = screen.getByRole('link', { name: /abra a verificação de identidade/ });
    expect(link).toHaveAttribute('href', 'https://verificacao.example.test/kyc/abc');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer');
  });

  it('link de proposta recusada leva o foco à conta de recebimento', async () => {
    signedIn(artist, true);
    studio();
    renderApp('/estudio#conta-de-recebimento');
    expect(await screen.findByText('Ativa', undefined, firstRender)).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('heading', { name: 'Conta de recebimento' })).toHaveFocus());
  });
});
