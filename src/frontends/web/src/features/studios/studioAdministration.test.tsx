import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { artist, client, page, problem, renderApp, signedIn } from '@/test/render';
import { server } from '@/test/server';

afterEach(() => vi.restoreAllMocks());

describe('administração de estúdios', () => {
  it('restringe a página a contas com role Admin', async () => {
    signedIn(client);
    renderApp('/admin/estudios');
    expect(await screen.findByText('Acesso restrito à administração.')).toBeInTheDocument();
  });

  it('permite ao Admin cadastrar estúdio e navegar no painel', async () => {
    signedIn({ ...client, roles: ['Client', 'Admin'] });
    server.use(
      http.get('/api/v2/admin/studios', () => HttpResponse.json([])),
      http.post('/api/v2/admin/studios', async ({ request }) => {
        const body = await request.json() as { name: string };
        expect(body.name).toBe('Estúdio Central');
        return HttpResponse.json({ id: 's1', name: body.name, artistIds: [], artists: [] }, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/admin/estudios');
    await user.type(await screen.findByLabelText('Nome público'), 'Estúdio Central');
    await user.click(screen.getByRole('button', { name: 'Criar estúdio' }));
    await waitFor(() => expect(screen.getByText('Estúdios cadastrados')).toBeInTheDocument());
  });

  it('não libera o painel a um artista sem Admin nem mostra o atalho administrativo', async () => {
    signedIn({ ...artist, roles: ['Client', 'Artist'] }, true);
    renderApp('/admin/estudios');
    expect(await screen.findByText('Acesso restrito à administração.')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Admin: estúdios' })).not.toBeInTheDocument();
  });

  it('mostra o atalho administrativo a quem acumula Artist e Admin', async () => {
    signedIn({ ...artist, roles: ['Client', 'Artist', 'Admin'] }, true);
    server.use(http.get('/api/v2/artists', () => HttpResponse.json(page([]))));
    renderApp('/');
    expect(await screen.findByRole('link', { name: 'Admin: estúdios' })).toHaveAttribute('href', '/admin/estudios');
  });

  it('renomeia, associa e remove vínculos com token antiforgery', async () => {
    signedIn({ ...client, roles: ['Client', 'Admin'] });
    const calls: string[] = [];
    const record = (request: Request) => {
      calls.push(`${request.method} ${new URL(request.url).pathname} ${request.headers.get('X-CSRF-TOKEN')}`);
      return new HttpResponse(null, { status: 204 });
    };
    server.use(
      http.get('/api/v2/admin/studios', () => HttpResponse.json([{ id: 's1', name: 'Moura Tattoo', artistIds: ['a2'], artists: [{ id: 'a2', name: 'Camila Azevedo' }] }])),
      http.get('/api/v2/artists/search', () => HttpResponse.json(page([
        { id: 'a1', name: 'Rafael Moura', studios: [], city: 'São Paulo', styles: [], startingPrice: 450 },
        { id: 'a2', name: 'Camila Azevedo', studios: [], city: 'São Paulo', styles: [], startingPrice: 350 },
      ]))),
      http.put('/api/v2/admin/studios/s1', async ({ request }) => {
        expect(await request.clone().json()).toEqual({ name: 'Moura Tattoo Studio' });
        return record(request);
      }),
      http.put('/api/v2/admin/studios/s1/artists/a1', ({ request }) => record(request)),
      http.delete('/api/v2/admin/studios/s1/artists/a2', ({ request }) => record(request)),
    );
    const user = userEvent.setup();
    renderApp('/admin/estudios');
    const nameInput = await screen.findByLabelText('Nome do estúdio');
    await user.clear(nameInput);
    await user.type(nameInput, 'Moura Tattoo Studio');
    await user.click(screen.getByRole('button', { name: 'Renomear Moura Tattoo' }));
    // O vínculo mostra o nome público com link ao perfil, não o identificador.
    expect(screen.getByRole('link', { name: 'Camila Azevedo' })).toHaveAttribute('href', '/artistas/a2');
    expect(screen.queryByText('a2')).not.toBeInTheDocument();
    await user.type(screen.getByLabelText('Buscar artista para associar'), 'ra');
    expect(await screen.findByText('Rafael Moura')).toBeInTheDocument();
    // Artista já vinculado não é oferecido de novo.
    expect(screen.queryByRole('button', { name: /^Associar Camila Azevedo/ })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Associar Rafael Moura a Moura Tattoo' }));
    await user.click(screen.getByRole('button', { name: 'Remover vínculo de Camila Azevedo com Moura Tattoo' }));
    await waitFor(() => expect(calls).toEqual([
      'PUT /api/v2/admin/studios/s1 csrf-token',
      'PUT /api/v2/admin/studios/s1/artists/a1 csrf-token',
      'DELETE /api/v2/admin/studios/s1/artists/a2 csrf-token',
    ]));
  });

  it('mantém a busca de artista separada em cada estúdio', async () => {
    signedIn({ ...client, roles: ['Client', 'Admin'] });
    server.use(
      http.get('/api/v2/admin/studios', () => HttpResponse.json([
        { id: 's1', name: 'Moura Tattoo', artistIds: [], artists: [] },
        { id: 's2', name: 'Ateliê Linha Fina', artistIds: [], artists: [] },
      ])),
      http.get('/api/v2/artists/search', () => HttpResponse.json(page([
        { id: 'a1', name: 'Rafael Moura', studios: [], city: 'São Paulo', styles: [], startingPrice: 450 },
      ]))),
    );
    const user = userEvent.setup();
    renderApp('/admin/estudios');
    const first = await screen.findByRole('article', { name: 'Moura Tattoo' });
    const second = screen.getByRole('article', { name: 'Ateliê Linha Fina' });
    await user.type(within(first).getByLabelText('Buscar artista para associar'), 'rafa');
    expect(await within(first).findByRole('button', { name: 'Associar Rafael Moura a Moura Tattoo' })).toBeInTheDocument();
    expect(within(second).getByLabelText('Buscar artista para associar')).toHaveValue('');
    expect(within(second).queryByRole('button', { name: /^Associar/ })).not.toBeInTheDocument();
  });

  it('informa a recusa do serviço sem perder o painel', async () => {
    signedIn({ ...client, roles: ['Client', 'Admin'] });
    server.use(
      http.get('/api/v2/admin/studios', () => HttpResponse.json([])),
      http.post('/api/v2/admin/studios', () => problem(403, 'catalog.admin_required')),
    );
    const user = userEvent.setup();
    renderApp('/admin/estudios');
    await user.type(await screen.findByLabelText('Nome público'), 'Estúdio Central');
    await user.click(screen.getByRole('button', { name: 'Criar estúdio' }));
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    expect(screen.getByText('Nenhum estúdio cadastrado.')).toBeInTheDocument();
  });
});
