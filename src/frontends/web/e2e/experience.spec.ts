import { expect, test, type Page } from '@playwright/test';
import { mockBackend } from './mock-backend';

const widths = [360, 768, 1280];

const clientPages = ['/', '/explorar?buscar=1', '/artistas/a1', '/meu-espaco', '/mensagens', '/mensagens/c1', '/atendimentos/e1', '/termos'];
const artistPages = ['/estudio', '/estudio/agenda?dia=2030-01-15', '/estudio/mensagens', '/estudio/financeiro', '/estudio/portfolio', '/estudio/atendimentos/e1'];

async function expectNoHorizontalOverflow(page: Page) {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow).toBeLessThanOrEqual(0);
}

for (const width of widths) {
  test.describe(`largura ${width}px`, () => {
    test.use({ viewport: { width, height: 900 } });

    for (const path of clientPages) {
      test(`cliente ${path} sem sobreposição horizontal`, async ({ page }) => {
        await mockBackend(page, 'client');
        await page.goto(path);
        await expect(page.locator('main h1, main h2').first()).toBeVisible();
        await page.waitForLoadState('networkidle');
        await expect(page.getByText(/^Carregando/)).toHaveCount(0);
        await expectNoHorizontalOverflow(page);
        await page.screenshot({ path: `test-results/screens/${width}${path.replace(/[/?=]/g, '_') || '_home'}.png`, fullPage: true });
      });
    }

    for (const path of artistPages) {
      test(`artista ${path} sem sobreposição horizontal`, async ({ page }) => {
        await mockBackend(page, 'artist');
        await page.goto(path);
        await expect(page.locator('main h1').first()).toBeVisible();
        await page.waitForLoadState('networkidle');
        await expect(page.getByText(/^Carregando/)).toHaveCount(0);
        await expectNoHorizontalOverflow(page);
        await page.screenshot({ path: `test-results/screens/${width}${path.replace(/[/?=]/g, '_')}.png`, fullPage: true });
      });
    }
  });
}

test('recarregar o endereço de uma conversa mantém a seleção', async ({ page }) => {
  await mockBackend(page, 'client');
  await page.goto('/mensagens/c1');
  await expect(page.getByRole('heading', { name: 'Rafael Moura' })).toBeVisible();
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Rafael Moura' })).toBeVisible();
  await expect(page.getByText('Oi, Rafael! Quero uma tattoo botânica')).toBeVisible();
});

test('sugestões funcionam só com teclado', async ({ page }) => {
  await mockBackend(page, 'anonymous');
  await page.goto('/explorar');
  const input = page.getByRole('combobox', { name: 'O que você está procurando?' });
  await input.focus();
  await page.keyboard.type('sa');
  await expect(page.getByRole('listbox').getByRole('option', { name: /São Paulo/ })).toBeVisible();
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter');
  await expect(input).toHaveValue('São Paulo');
  await page.keyboard.type(' ');
  await page.keyboard.press('Escape');
  await expect(page.getByRole('listbox')).toBeHidden();
});

test('diálogo recebe o foco, mantém o contexto e devolve o foco ao fechar', async ({ page }) => {
  await mockBackend(page, 'client');
  await page.goto('/atendimentos/e1');
  const open = page.getByRole('button', { name: 'Aceitar e pagar' });
  await open.focus();
  await page.keyboard.press('Enter');
  const dialog = page.getByRole('dialog', { name: 'Aceitar e pagar' });
  await expect(dialog).toBeVisible();
  const focusedInside = await dialog.evaluate((node) => node.contains(document.activeElement));
  expect(focusedInside).toBe(true);
  for (let i = 0; i < 4; i++) await page.keyboard.press('Tab');
  expect(await dialog.evaluate((node) => node.contains(document.activeElement) || document.activeElement === document.body)).toBe(true);
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
  await expect(open).toBeFocused();
});

test('abas do perfil respondem às setas', async ({ page }) => {
  await mockBackend(page, 'anonymous');
  await page.goto('/artistas/a1');
  const first = page.getByRole('tab', { name: 'Tatuagens realizadas' });
  await first.focus();
  await page.keyboard.press('ArrowRight');
  await expect(page.getByRole('tab', { name: 'Flashes' })).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByRole('tab', { name: 'Flashes' })).toBeFocused();
});

test('diálogo da foto de perfil recebe o foco e o devolve ao menu da conta', async ({ page }) => {
  await mockBackend(page, 'client');
  await page.goto('/meu-espaco');
  const trigger = page.getByRole('button', { name: 'Abrir menu da conta' });
  await trigger.click();
  await page.getByRole('button', { name: 'Foto de perfil' }).click();
  const dialog = page.getByRole('dialog', { name: 'Foto de perfil' });
  await expect(dialog).toBeVisible();
  expect(await dialog.evaluate((node) => node.contains(document.activeElement))).toBe(true);
  await expect(dialog.getByLabel('Escolher imagem')).toBeAttached();
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
  await expect(page.getByRole('button', { name: 'Abrir menu da conta' })).toBeFocused();
});

test('envio de obra no Portfólio é operável por teclado e sinaliza obra legada', async ({ page }) => {
  await mockBackend(page, 'artist');
  await page.goto('/estudio/portfolio');
  const flashes = page.locator('section').filter({ has: page.getByRole('heading', { name: /^Flashes/ }) });
  await expect(flashes.getByText('Imagem externa: envie um arquivo')).toBeVisible();
  const add = flashes.getByRole('button', { name: /Adicionar/ });
  await add.focus();
  await page.keyboard.press('Enter');
  const dialog = page.getByRole('dialog', { name: 'Nova flash' });
  await expect(dialog).toBeVisible();
  expect(await dialog.evaluate((node) => node.contains(document.activeElement))).toBe(true);
  await expect(dialog.getByLabel('Imagem')).toBeAttached();
  await expect(dialog.getByLabel('Texto alternativo')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
  await expect(add).toBeFocused();
});

for (const width of widths) {
  test(`página de login ${width}px sem sobreposição e com layout dividido`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    await mockBackend(page, 'anonymous');
    await page.goto('/entrar?destino=%2Fmeu-espaco');
    await expect(page.getByRole('heading', { level: 1, name: 'Bem-vindo ao InkLink.' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Entrar', exact: true })).toBeEnabled();
    await expect(page.getByRole('button', { name: 'Criar conta' })).toBeEnabled();
    await expect(page.locator('input')).toHaveCount(0);
    await expectNoHorizontalOverflow(page);
    const brand = await page.locator('.login-brand').boundingBox();
    const panel = await page.locator('.login-panel').boundingBox();
    if (width >= 1280) {
      expect(Math.abs(brand!.width - panel!.width)).toBeLessThanOrEqual(1);
      expect(Math.abs(brand!.y - panel!.y)).toBeLessThanOrEqual(1);
    } else {
      expect(panel!.y).toBeGreaterThanOrEqual(brand!.y + brand!.height - 1);
    }
    await page.screenshot({ path: `test-results/screens/${width}_entrar.png`, fullPage: true });
  });

  test(`confirmação do cadastro ${width}px sem sobreposição e operável por teclado`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    await mockBackend(page, 'pending');
    // Conta pendente que tenta abrir Meu espaço é levada à confirmação (decisão 0020).
    await page.goto('/meu-espaco');
    await expect(page).toHaveURL(/\/cadastro\/confirmar\?destino=%2Fmeu-espaco$/);
    await expect(page.getByRole('heading', { level: 1, name: 'Confirme seu cadastro.' })).toBeVisible();
    await expect(page.getByRole('heading', { name: /E-mail \(concluído\)/ })).toBeVisible();
    const terms = page.getByRole('checkbox', { name: /Termos de uso/ });
    await terms.focus();
    await page.keyboard.press('Space');
    await expect(terms).toBeChecked();
    await expect(page.getByRole('button', { name: 'Aceitar termos' })).toBeEnabled();
    await expect(page.getByLabel('Celular com DDD')).toBeVisible();
    await expectNoHorizontalOverflow(page);
    await page.screenshot({ path: `test-results/screens/${width}_cadastro-confirmar.png`, fullPage: true });
  });

  test(`menu da conta ${width}px abre informações do usuário`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    await mockBackend(page, 'client');
    await page.goto('/meu-espaco');
    const trigger = page.getByRole('button', { name: 'Abrir menu da conta' });
    // Foto de perfil (T10.18) no lugar das iniciais.
    await expect(trigger.locator('img')).toHaveAttribute('src', /^data:image/);
    await trigger.focus();
    await page.keyboard.press('Enter');
    const panel = page.locator('.user-menu-panel');
    await expect(panel.getByText('Júlia Vieira')).toBeVisible();
    await expect(panel.getByRole('button', { name: 'Sair da conta' })).toBeVisible();
    // Até 860 px o painel também reúne a navegação da área.
    await expect(panel.getByRole('link', { name: 'Explorar' })).toBeVisible({ visible: width <= 860 });
    expect(await panel.evaluate((node) => node.contains(document.activeElement))).toBe(true);
    const box = await panel.boundingBox();
    expect(box!.x).toBeGreaterThanOrEqual(0);
    expect(box!.x + box!.width).toBeLessThanOrEqual(width);
    await expectNoHorizontalOverflow(page);
    await page.screenshot({ path: `test-results/screens/${width}_menu-conta.png` });
    await page.keyboard.press('Escape');
    await expect(panel).toBeHidden();
    await expect(page.getByRole('button', { name: 'Abrir menu da conta' })).toBeFocused();
  });
}

for (const width of widths) {
  test(`painel Admin de estúdios ${width}px sem sobreposição e operável por teclado`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    await mockBackend(page, 'admin');
    await page.goto('/admin/estudios');
    await expect(page.getByRole('heading', { level: 1, name: 'Estúdios' })).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Estúdios cadastrados' })).toBeVisible();
    await expect(page.getByLabel('Nome do estúdio')).toHaveCount(2);
    // Vínculos por nome, com remoção identificada por artista e estúdio.
    const longStudio = page.getByRole('article', { name: /^Ateliê Linha Fina/ });
    await expect(longStudio.getByRole('link', { name: 'Bruno Costa' })).toBeVisible();
    await expect(longStudio.getByRole('button', { name: /^Remover vínculo de Camila Azevedo com Ateliê Linha Fina/ })).toBeVisible();
    const name = page.getByLabel('Nome público', { exact: true });
    await name.focus();
    await page.keyboard.type('Novo estúdio');
    await page.keyboard.press('Tab');
    await expect(page.getByRole('button', { name: 'Criar estúdio' })).toBeFocused();
    const created = page.waitForRequest((request) => request.method() === 'POST' && request.url().endsWith('/api/v2/admin/studios'));
    await page.keyboard.press('Enter');
    expect((await created).headers()['x-csrf-token']).toBe('t');
    await expectNoHorizontalOverflow(page);
    await page.screenshot({ path: `test-results/screens/${width}_admin-estudios.png`, fullPage: true });
  });
}

for (const role of ['client', 'artist'] as const) {
  test(`painel Admin recusa conta ${role} sem a função Admin`, async ({ page }) => {
    await mockBackend(page, role);
    await page.goto('/admin/estudios');
    await expect(page.getByText('Acesso restrito à administração.')).toBeVisible();
    await expect(page.getByRole('link', { name: 'Admin: estúdios' })).toHaveCount(0);
  });
}

// Pagamentos (P15, T15.04): aceitar e pagar, situação da cobrança e conta de recebimento.
for (const width of widths) {
  test(`aceitar e pagar com Pix ${width}px sem sobreposição e operável por teclado`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    await mockBackend(page, 'client');
    await page.goto('/atendimentos/e1');
    const open = page.getByRole('button', { name: 'Aceitar e pagar' });
    await open.focus();
    await page.keyboard.press('Enter');
    const dialog = page.getByRole('dialog', { name: 'Aceitar e pagar' });
    await expect(dialog).toBeVisible();
    const pix = dialog.getByRole('radio', { name: /Pix/ });
    await expect(pix).toBeFocused();
    await expect(pix).toBeChecked();
    // As setas trocam o meio de pagamento; o formulário do cartão cabe no diálogo.
    await page.keyboard.press('ArrowDown');
    await expect(dialog.getByRole('radio', { name: /Cartão de crédito/ })).toBeChecked();
    await expect(dialog.getByLabel('Número do cartão')).toBeVisible();
    expect(await dialog.evaluate((node) => node.scrollWidth - node.clientWidth)).toBeLessThanOrEqual(0);
    await page.screenshot({ path: `test-results/screens/${width}_pagamento-cartao.png` });
    await page.keyboard.press('ArrowUp');
    await expect(pix).toBeChecked();
    await page.keyboard.press('Tab');
    await expect(dialog.getByRole('button', { name: /Confirmar e gerar Pix/ })).toBeFocused();
    const created = page.waitForRequest((request) => request.method() === 'POST' && request.url().endsWith('/api/v1/payments/charges'));
    await page.keyboard.press('Enter');
    const request = await created;
    expect(request.headers()['x-csrf-token']).toBe('t');
    expect(request.headers()['idempotency-key']).toMatch(/^[0-9a-f-]{36}$/);
    expect(request.postDataJSON()).toEqual({ engagementId: 'e1', proposalId: 'p1', method: 'pix', cardToken: null });
    await expect(dialog).toBeHidden();
    // O foco vai à situação do pagamento, que substitui o botão de origem.
    await expect(page.getByRole('heading', { name: 'Pague com Pix para concluir o aceite' })).toBeFocused();
    await expect(page.getByRole('img', { name: /QR Code do Pix/ })).toBeVisible();
    await page.keyboard.press('Tab');
    await expect(page.getByLabel('Código Pix copia e cola')).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(page.getByRole('button', { name: 'Copiar código' })).toBeFocused();
    await expect(page.getByRole('button', { name: 'Cancelar e trocar meio de pagamento' })).toBeVisible();
    await expectNoHorizontalOverflow(page);
    await page.screenshot({ path: `test-results/screens/${width}_pagamento-pix.png`, fullPage: true });
    // Simulador de desenvolvimento: o pagamento confirmado leva ao aceite concluído pelo backend.
    await page.getByRole('button', { name: 'Simular pagamento confirmado' }).click();
    await expect(page.getByText(/A proposta está aceita/)).toBeVisible({ timeout: 15_000 });
    await expectNoHorizontalOverflow(page);
  });

  test(`conta de recebimento ${width}px sem sobreposição e operável por teclado`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    await mockBackend(page, 'artist', { recipient: 'notStarted' });
    await page.goto('/estudio');
    const section = page.locator('#conta-de-recebimento');
    await expect(section.getByText('Não cadastrada')).toBeVisible();
    const start = section.getByRole('button', { name: 'Cadastrar conta de recebimento' });
    await start.focus();
    await page.keyboard.press('Enter');
    await expect(section.getByRole('heading', { name: 'Cadastrar conta de recebimento' })).toBeFocused();
    await page.keyboard.press('Tab');
    const kind = section.getByLabel('Tipo de pessoa');
    await expect(kind).toBeFocused();
    await kind.selectOption('cnpj');
    await expect(section.getByRole('group', { name: 'Representante legal' })).toBeVisible();
    const submit = section.getByRole('button', { name: 'Enviar cadastro' });
    await submit.focus();
    await page.keyboard.press('Enter');
    // Envio incompleto: o foco vai ao primeiro campo inválido, com a mensagem associada.
    await expect(section.getByLabel('CNPJ')).toBeFocused();
    await expect(section.getByLabel('CNPJ')).toHaveAttribute('aria-invalid', 'true');
    await expectNoHorizontalOverflow(page);
    await page.screenshot({ path: `test-results/screens/${width}_conta-recebimento.png`, fullPage: true });
  });

  test(`pagamento na visão do artista ${width}px mostra taxa e parte do artista sem sobreposição`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    await mockBackend(page, 'artist', { charge: 'pending' });
    await page.goto('/estudio/atendimentos/e1');
    const summary = page.locator('section').filter({ has: page.getByRole('heading', { name: 'Pagamento do cliente' }) });
    await expect(summary.getByText('Taxa da plataforma (10%)')).toBeVisible();
    await expect(summary.getByText('Parte do artista')).toBeVisible();
    await expect(summary.getByText('R$ 405,00')).toBeVisible();
    await expect(page.getByText(/copia e cola/i)).toHaveCount(0);
    await expectNoHorizontalOverflow(page);
    await page.screenshot({ path: `test-results/screens/${width}_pagamento-artista.png`, fullPage: true });
  });
}

test('cartão simulado por teclado: recusa com mensagem e nova tentativa sem enviar o número', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 900 });
  await mockBackend(page, 'client');
  await page.goto('/atendimentos/e1');
  await page.getByRole('button', { name: 'Aceitar e pagar' }).click();
  const dialog = page.getByRole('dialog', { name: 'Aceitar e pagar' });
  await dialog.getByRole('radio', { name: /Cartão de crédito/ }).check();
  await dialog.getByLabel('Nome impresso no cartão').fill('JULIA VIEIRA');
  await dialog.getByLabel('Número do cartão').fill('4000 0000 0000 0002');
  await dialog.getByLabel('Mês').fill('12');
  await dialog.getByLabel('Ano').fill('30');
  await dialog.getByLabel('Código de segurança').fill('123');
  const created = page.waitForRequest((request) => request.method() === 'POST' && request.url().endsWith('/api/v1/payments/charges'));
  await page.keyboard.press('Enter');
  const request = await created;
  expect(request.postDataJSON()).toEqual({ engagementId: 'e1', proposalId: 'p1', method: 'card', cardToken: 'sim_visa_0002' });
  expect(request.postData()).not.toContain('4000');
  await expect(page.getByRole('heading', { name: 'Pagamento recusado' })).toBeFocused();
  await expect(page.getByText(/O cartão foi recusado pelo banco emissor/)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Tentar pagar novamente' })).toBeVisible();
  await expectNoHorizontalOverflow(page);
});

test('recarregar mantém a cobrança pendente consultada no backend', async ({ page }) => {
  await mockBackend(page, 'client', { charge: 'pending' });
  await page.goto('/atendimentos/e1');
  await expect(page.getByRole('heading', { name: 'Pague com Pix para concluir o aceite' })).toBeVisible();
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Pague com Pix para concluir o aceite' })).toBeVisible();
  await expect(page.getByRole('img', { name: /QR Code do Pix/ })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Aceitar e pagar' })).toHaveCount(0);
});
