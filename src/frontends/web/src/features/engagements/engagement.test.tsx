import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { Engagement, LifecycleStatus } from '@/shared/api/contracts';
import { charge, conversation, engagement, proposal } from '@/test/fixtures';
import { artist, client, page, problem, recipient, renderApp, signedIn } from '@/test/render';
import { server } from '@/test/server';

function backend(current: () => Engagement, lifecycle: () => LifecycleStatus = () => ({ requiresReservation: false, state: current().state, operations: [] })) {
  server.use(
    http.get('/api/v3/engagements/e1', () => HttpResponse.json(current())),
    http.get('/api/v2/engagements/e1/proposals', () => HttpResponse.json(page(current().currentProposal ? [current().currentProposal] : []))),
    http.get('/api/v2/engagements/e1/lifecycle', () => HttpResponse.json(lifecycle())),
    http.get('/api/v1/conversations', () => HttpResponse.json(page([conversation()]))),
    http.get('/api/v1/scheduling/calendar', () => HttpResponse.json(page([]))),
  );
}

describe('negociação', () => {
  it('cliente aceita e paga a proposta vigente somente após confirmação explícita, sem usar o aceite direto', async () => {
    signedIn(client);
    let state = engagement();
    const sent: { body: unknown; key: string | null; csrf: string | null }[] = [];
    let directAcceptance = 0;
    backend(() => state);
    server.use(
      http.put('/api/v2/engagements/e1/proposals/p1/acceptance', () => {
        directAcceptance++;
        return problem(410, 'engagements.direct_acceptance_retired');
      }),
      http.post('/api/v1/payments/charges', async ({ request }) => {
        sent.push({ body: await request.json(), key: request.headers.get('Idempotency-Key'), csrf: request.headers.get('X-CSRF-TOKEN') });
        state = engagement({ currentProposal: { ...proposal, state: 'PaymentPending' } });
        return HttpResponse.json(charge(), { status: 201 });
      }),
    );
    renderApp('/atendimentos/e1');
    await userEvent.click(await screen.findByRole('button', { name: 'Aceitar e pagar' }, { timeout: 5_000 }));
    const dialog = screen.getByRole('dialog', { name: 'Aceitar e pagar' });
    expect(within(dialog).getByText('R$ 450,00')).toBeInTheDocument();
    expect(within(dialog).getByText(/não reserva horário/)).toBeInTheDocument();
    expect(within(dialog).getByRole('radio', { name: /Pix/ })).toBeChecked();
    expect(sent).toHaveLength(0);
    await userEvent.click(within(dialog).getByRole('button', { name: /Confirmar e gerar Pix/ }));
    expect(await screen.findByRole('heading', { name: 'Pague com Pix para concluir o aceite' })).toBeInTheDocument();
    expect(sent).toHaveLength(1);
    expect(sent[0]!.body).toEqual({ engagementId: 'e1', proposalId: 'p1', method: 'pix', cardToken: null });
    expect(sent[0]!.key).toMatch(/^[0-9a-f-]{36}$/);
    expect(sent[0]!.csrf).toBe('csrf-token');
    expect(directAcceptance).toBe(0);
    expect(await screen.findAllByText('Aguardando pagamento')).not.toHaveLength(0);
    expect(screen.queryByRole('button', { name: 'Aceitar e pagar' })).not.toBeInTheDocument();
  });

  it('pagamento de proposta substituída ou já reservada informa o conflito e atualiza a página', async () => {
    signedIn(client);
    let state = engagement();
    backend(() => state);
    server.use(
      http.post('/api/v1/payments/charges', () => {
        state = engagement({ currentProposal: { ...proposal, id: 'p2', description: 'Nova versão', amount: 520 }, currentProposalId: 'p2' });
        return problem(409, 'payments.proposal_not_payable');
      }),
    );
    renderApp('/atendimentos/e1');
    await userEvent.click(await screen.findByRole('button', { name: 'Aceitar e pagar' }, { timeout: 5_000 }));
    await userEvent.click(screen.getByRole('button', { name: /Confirmar e gerar Pix/ }));
    expect(await screen.findByText(/Esta proposta não pode mais ser paga/)).toBeInTheDocument();
    // A nova versão aparece sem que o diálogo continue oferecendo o valor antigo.
    expect(await screen.findByText('R$ 520,00', { selector: '.price' })).toBeInTheDocument();
    expect(screen.queryByRole('dialog', { name: 'Aceitar e pagar' })).not.toBeInTheDocument();
  });

  it('atendimento identifica o interlocutor com a foto entregue pela conversa', async () => {
    signedIn(artist, true);
    backend(() => engagement());
    const photo = 'https://localhost:5173/media/inklink-identity-private/profiles/c/1/128.webp?X-Amz-Signature=t';
    server.use(
      http.get('/api/v1/conversations', () =>
        HttpResponse.json(page([conversation({ counterpart: { id: client.id, displayName: 'Júlia Vieira', photoThumbnailUrl: photo } })])),
      ),
    );
    const { container } = renderApp('/estudio/atendimentos/e1');
    expect(await screen.findByText('Júlia Vieira', { selector: '.counterpart strong' })).toBeInTheDocument();
    await waitFor(() => expect(container.querySelector('.counterpart .avatar img')).toHaveAttribute('src', photo));
  });

  it('artista apresenta proposta com validação de valor', async () => {
    signedIn(artist, true);
    let sent: unknown = null;
    backend(() => engagement({ currentProposal: null, currentProposalId: null }));
    server.use(
      http.post('/api/v2/engagements/e1/proposals', async ({ request }) => {
        sent = await request.json();
        return HttpResponse.json(proposal, { status: 201 });
      }),
    );
    renderApp('/estudio/atendimentos/e1');
    await userEvent.type(await screen.findByLabelText('Descrição'), 'Desenho exclusivo');
    await userEvent.type(screen.getByLabelText('Valor (R$)'), '0');
    await userEvent.click(screen.getByRole('button', { name: 'Enviar proposta' }));
    expect(screen.getByText('Informe um valor de R$ 100,00 a R$ 9.999.999,99, com até duas casas decimais.')).toBeInTheDocument();
    await userEvent.clear(screen.getByLabelText('Valor (R$)'));
    // Mínimo da cobrança (R$ 100,00) vindo da configuração do Payments.
    await userEvent.type(screen.getByLabelText('Valor (R$)'), '99,99');
    await userEvent.click(screen.getByRole('button', { name: 'Enviar proposta' }));
    expect(screen.getByText('Informe um valor de R$ 100,00 a R$ 9.999.999,99, com até duas casas decimais.')).toBeInTheDocument();
    expect(sent).toBeNull();
    await userEvent.clear(screen.getByLabelText('Valor (R$)'));
    await userEvent.type(screen.getByLabelText('Valor (R$)'), '1.250,50');
    await userEvent.click(screen.getByRole('button', { name: 'Enviar proposta' }));
    expect(await screen.findByText('Proposta enviada ao cliente.')).toBeInTheDocument();
    expect(sent).toEqual({ description: 'Desenho exclusivo', amount: 1250.5 });
  });
});

describe('apresentação de proposta com pagamentos (P15)', () => {
  async function present(amount = '450') {
    renderApp('/estudio/atendimentos/e1');
    await userEvent.type(await screen.findByLabelText('Descrição'), 'Desenho exclusivo');
    await userEvent.type(screen.getByLabelText('Valor (R$)'), amount);
    await userEvent.click(screen.getByRole('button', { name: 'Enviar proposta' }));
  }

  it('conta de recebimento inativa recusa a proposta com link para concluir o cadastro', async () => {
    signedIn(artist, true);
    backend(() => engagement({ currentProposal: null, currentProposalId: null }));
    server.use(
      http.get('/api/v1/payments/recipients/me', () => HttpResponse.json(recipient({ status: 'pending', canReceive: false }))),
      http.post('/api/v2/engagements/e1/proposals', () => problem(409, 'engagements.artist_cannot_receive')),
    );
    renderApp('/estudio/atendimentos/e1');
    // Aviso antecipado a partir da situação do recebedor.
    expect(await screen.findByText(/Sua conta de recebimento não está ativa/)).toBeInTheDocument();
    await userEvent.type(screen.getByLabelText('Descrição'), 'Desenho exclusivo');
    await userEvent.type(screen.getByLabelText('Valor (R$)'), '450');
    await userEvent.click(screen.getByRole('button', { name: 'Enviar proposta' }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('A proposta não foi enviada porque sua conta de recebimento ainda não está ativa.');
    expect(within(alert).getByRole('link', { name: 'Conclua a conta de recebimento no Estúdio' })).toHaveAttribute('href', '/estudio#conta-de-recebimento');
  });

  it('valor abaixo do mínimo recusado pelo backend aparece no campo', async () => {
    signedIn(artist, true);
    backend(() => engagement({ currentProposal: null, currentProposalId: null }));
    // Sem a configuração, a validação local não conhece o mínimo; o backend é a autoridade.
    server.use(
      http.get('/api/v1/payments/configuration', () => problem(503, 'payments.dependency_unavailable')),
      http.post('/api/v2/engagements/e1/proposals', () => problem(400, 'validation', { errors: { amount: ['O valor mínimo da proposta é R$ 100,00.'] } })),
    );
    await present('50');
    expect(await screen.findByText('O valor mínimo da proposta é R$ 100,00.')).toBeInTheDocument();
    expect(screen.getByLabelText('Valor (R$)')).toHaveAttribute('aria-invalid', 'true');
  });

  it('proposta em pagamento não pode ser substituída e pagamentos indisponíveis não criam proposta', async () => {
    signedIn(artist, true);
    let state = engagement();
    backend(() => state);
    let attempts = 0;
    server.use(
      http.post('/api/v2/engagements/e1/proposals', () => {
        attempts++;
        if (attempts === 1) return problem(503, 'engagements.payments_unavailable');
        state = engagement({ currentProposal: { ...proposal, state: 'PaymentPending' } });
        return problem(409, 'engagements.proposal_payment_in_progress');
      }),
    );
    await present();
    expect(await screen.findByText(/O serviço de pagamentos está indisponível e a proposta não foi criada/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Enviar proposta' }));
    expect(await screen.findByText(/O cliente está pagando a proposta vigente/)).toBeInTheDocument();
    expect(screen.getAllByText('Aguardando pagamento').length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: 'Enviar proposta' })).not.toBeInTheDocument();
  });
});

describe('encerramento e novo atendimento', () => {
  it('distingue encerramento pendente de definitivo', async () => {
    signedIn(client);
    let state: Engagement = engagement({ state: 'Agreed' });
    let lifecycle: LifecycleStatus = { requiresReservation: false, state: 'Agreed', operations: [] };
    backend(
      () => state,
      () => lifecycle,
    );
    server.use(
      http.post('/api/v2/engagements/e1/closure', async ({ request }) => {
        expect(await request.json()).toEqual({ confirmed: true });
        state = engagement({ state: 'Closing' });
        const op = { id: 'o1', engagementId: 'e1', kind: 'Close', status: 'Pending', attempts: 1, error: null, updatedAt: '2026-11-03T10:00:00Z' } as const;
        lifecycle = { requiresReservation: false, state: 'Closing', operations: [op] };
        return HttpResponse.json(op, { status: 202 });
      }),
    );
    renderApp('/atendimentos/e1');
    await userEvent.click(await screen.findByRole('button', { name: 'Encerrar serviço' }));
    await userEvent.click(screen.getByRole('button', { name: 'Confirmar encerramento' }));
    expect(await screen.findByRole('heading', { name: 'Encerramento em andamento' })).toBeInTheDocument();
    expect(screen.getByText(/ainda não é definitivo/)).toBeInTheDocument();
  });

  it('operação em quarentena pode ser retomada e reservas futuras explicam a recusa', async () => {
    signedIn(client);
    let retried = false;
    backend(
      () => engagement({ state: 'Agreed' }),
      () => ({
        requiresReservation: true,
        state: 'Agreed',
        operations: [
          { id: 'o1', engagementId: 'e1', kind: 'Close', status: 'Rejected', attempts: 1, error: 'engagements.future_reservations', updatedAt: '2026-11-03T10:00:00Z' },
          { id: 'o2', engagementId: 'e1', kind: 'Activate', status: 'Quarantined', attempts: 10, error: 'messaging.unavailable', updatedAt: '2026-11-03T11:00:00Z' },
        ],
      }),
    );
    server.use(
      http.post('/api/v2/engagements/e1/lifecycle/retry', () => {
        retried = true;
        return new HttpResponse(null, { status: 202 });
      }),
    );
    renderApp('/atendimentos/e1');
    expect(await screen.findByText(/Há sessões com término futuro/)).toBeInTheDocument();
    expect(screen.getByText(/a conversa só é liberada depois que o artista confirmar/i)).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Tentar novamente' }));
    expect(retried).toBe(true);
  });

  it('encerramento com pagamento pendente é recusado com mensagem clara', async () => {
    signedIn(client);
    backend(() => engagement({ currentProposal: { ...proposal, state: 'PaymentPending' } }));
    server.use(
      http.get('/api/v1/payments/charges', () => HttpResponse.json(page([charge()]))),
      http.post('/api/v2/engagements/e1/closure', () => problem(409, 'engagements.payment_pending')),
    );
    renderApp('/atendimentos/e1');
    await userEvent.click(await screen.findByRole('button', { name: 'Encerrar serviço' }));
    await userEvent.click(screen.getByRole('button', { name: 'Confirmar encerramento' }));
    expect(await screen.findByText(/Há um pagamento em andamento para a proposta vigente. O encerramento fica disponível/)).toBeInTheDocument();
  });
});
