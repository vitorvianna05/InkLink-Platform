import { expect, test, type Page } from '@playwright/test';
import { antiforgery, api, login, smoke } from './support';

// P14 (decisão 0021): Admin é concedido pela ferramenta operacional da Identity no Test-Integration.ps1.
// O artista sintético foi publicado como "Artista <run>", com o run do nome de usuário da P09.
const run = smoke.users.artist.split('-')[1];
const artistName = `Artista ${run}`;

async function publicStudios(page: Page, artistId: string) {
  const profile = await api(page, 'GET', `/api/v2/artists/${artistId}`);
  expect(profile.status).toBe(200);
  return (profile.json as { studios: { id: string; name: string }[] }).studios.map((studio) => studio.name);
}

test('Admin gerencia estúdios e vínculos pelo BFF real com CSRF', async ({ page }) => {
  await login(page, 'admin');
  await page.getByRole('link', { name: 'Admin: estúdios' }).first().click();
  await expect(page).toHaveURL(/\/admin\/estudios$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Estúdios' })).toBeVisible();

  const name = `Estúdio E2E ${crypto.randomUUID().slice(0, 8)}`;
  await page.getByLabel('Nome público', { exact: true }).fill(name);
  const created = page.waitForResponse((r) => r.url().endsWith('/api/v2/admin/studios') && r.request().method() === 'POST');
  await page.getByRole('button', { name: 'Criar estúdio' }).click();
  const creation = await created;
  expect(creation.status()).toBe(201);
  expect(creation.request().headers()['x-csrf-token']).toBeTruthy();
  const studioId = (await creation.json() as { id: string }).id;
  const card = page.getByRole('article', { name, exact: true });
  await expect(card.getByText('Vínculos públicos (0)')).toBeVisible();

  // Busca própria do cartão: o termo não aparece nos demais estúdios.
  await card.getByLabel('Buscar artista para associar').fill(run);
  const associated = page.waitForResponse((r) => r.url().includes(`/api/v2/admin/studios/${studioId}/artists/`) && r.request().method() === 'PUT');
  await card.getByRole('button', { name: `Associar ${artistName} a ${name}` }).click();
  expect((await associated).status()).toBe(204);
  const link = card.getByRole('link', { name: artistName });
  await expect(link).toBeVisible();
  const artistId = (await link.getAttribute('href'))!.split('/').pop()!;
  // O estúdio criado pelo Test-Integration.ps1 nesta mesma execução mantém a própria busca vazia.
  await expect(page.getByRole('article', { name: `Integração ${run}`, exact: true }).getByLabel('Buscar artista para associar')).toHaveValue('');
  expect(await publicStudios(page, artistId)).toContain(name);

  // Sem o token antiforgery, o BFF recusa a escrita antes do Gateway e nada muda.
  const forged = await api(page, 'DELETE', `/api/v2/admin/studios/${studioId}/artists/${artistId}`);
  expect(forged.status).toBe(400);
  expect((forged.json as { code: string }).code).toBe('csrf.invalid');
  expect(await publicStudios(page, artistId)).toContain(name);

  const renamedTo = `${name} Renomeado`;
  await card.getByLabel('Nome do estúdio').fill(renamedTo);
  const renamed = page.waitForResponse((r) => r.url().endsWith(`/api/v2/admin/studios/${studioId}`) && r.request().method() === 'PUT');
  await card.getByRole('button', { name: `Renomear ${name}` }).click();
  expect((await renamed).status()).toBe(200);
  const renamedCard = page.getByRole('article', { name: renamedTo, exact: true });
  await expect(renamedCard.getByRole('link', { name: artistName })).toBeVisible();
  expect(await publicStudios(page, artistId)).toContain(renamedTo);
  const found = await api(page, 'GET', `/api/v2/artists/search?term=${encodeURIComponent(renamedTo)}`);
  expect((found.json as { items: { id: string }[] }).items.map((item) => item.id)).toContain(artistId);

  // O perfil público mostra o vínculo, sem controles de edição.
  await renamedCard.getByRole('link', { name: artistName }).click();
  await expect(page).toHaveURL(new RegExp(`/artistas/${artistId}$`));
  await expect(page.getByText(renamedTo, { exact: false }).first()).toBeVisible();
  await expect(page.getByRole('button', { name: /Remover vínculo/ })).toHaveCount(0);

  await page.goto('/admin/estudios');
  const removed = page.waitForResponse((r) => r.url().endsWith(`/api/v2/admin/studios/${studioId}/artists/${artistId}`) && r.request().method() === 'DELETE');
  await page.getByRole('article', { name: renamedTo, exact: true }).getByRole('button', { name: `Remover vínculo de ${artistName} com ${renamedTo}` }).click();
  expect((await removed).status()).toBe(204);
  await expect(page.getByRole('article', { name: renamedTo, exact: true }).getByText('Vínculos públicos (0)')).toBeVisible();
  expect(await publicStudios(page, artistId)).not.toContain(renamedTo);
});

for (const actor of ['client', 'artist'] as const) {
  test(`conta ${actor} sem Admin não usa o painel nem a API administrativa`, async ({ page }) => {
    await login(page, actor);
    await expect(page.getByRole('link', { name: 'Admin: estúdios' })).toHaveCount(0);
    await page.goto('/admin/estudios');
    await expect(page.getByText('Acesso restrito à administração.')).toBeVisible();
    const listed = await api(page, 'GET', '/api/v2/admin/studios');
    expect(listed.status).toBe(403);
    expect((listed.json as { code: string }).code).toBe('catalog.admin_required');
    // Com CSRF válido, a autorização continua no serviço.
    const created = await api(page, 'POST', '/api/v2/admin/studios', { csrf: await antiforgery(page), body: { name: `Forjado ${actor}` } });
    expect(created.status).toBe(403);
    expect((created.json as { code: string }).code).toBe('catalog.admin_required');
  });
}
