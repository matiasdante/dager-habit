import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, rm } from 'node:fs/promises';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { after, before, test } from 'node:test';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const root = fileURLToPath(new URL('../..', import.meta.url));
// Con HABIT_TEST_BASE_URL se prueba un servidor que ya está corriendo y no se simula Open Library.
const external = process.env.HABIT_TEST_BASE_URL;
let upstream;
let api;
let browser;
let directory;
let baseUrl = external;

function fixture(request, response) {
  const url = new URL(request.url, 'http://localhost');
  if (url.pathname !== '/search.json') return void response.writeHead(404).end();
  response.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify({
    docs: [{ title: 'Ficciones', author_name: ['Jorge Luis Borges'], number_of_pages_median: 174, first_publish_year: 1944 }],
  }));
}

before(async () => {
  if (!external) {
    directory = await mkdtemp(join(tmpdir(), 'dager-habit-browser-'));
    upstream = createServer(fixture);
    upstream.listen(0, '127.0.0.1');
    await once(upstream, 'listening');
    api = spawn('dotnet', [
      resolve(process.env.HABIT_TEST_API_DLL ?? join(root, 'habit-api/bin/Debug/net10.0/Habit.Api.dll')),
      '--urls', 'http://127.0.0.1:0',
    ], {
      cwd: directory,
      env: {
        ...process.env,
        ASPNETCORE_ENVIRONMENT: 'Development',
        DOTNET_ENVIRONMENT: 'Development',
        HABIT_DATA_DIR: join(directory, 'data'),
        HABIT_WEB_ROOT: resolve(process.env.HABIT_TEST_WEB_ROOT ?? join(root, 'habit-web/dist/habit-web/browser')),
        CATALOG_DEV_URL: 'http://127.0.0.1:' + upstream.address().port,
      },
      stdio: ['ignore', 'pipe', 'pipe'],
    });
    let logs = '';
    const lines = createInterface({ input: api.stdout });
    lines.on('line', line => { logs += line + '\n'; });
    api.stderr.on('data', data => { logs += data.toString(); });
    const controller = new AbortController();
    try {
      baseUrl = await Promise.race([
        (async () => {
          for await (const line of lines) {
            const address = line.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/);
            if (address) return address[1];
          }
          throw new Error('La API se cerró al arrancar.\n' + logs);
        })(),
        delay(20_000, null, { signal: controller.signal }).then(() => { throw new Error('La API no arrancó.\n' + logs); }),
      ]);
    } finally { controller.abort(); }
  }
  browser = await chromium.launch({ executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE });
}, { timeout: 25_000 });

after(async () => {
  await browser?.close();
  if (api && api.exitCode === null && api.signalCode === null) {
    api.kill();
    await once(api, 'exit');
  }
  if (upstream?.listening) await new Promise(resolveClose => upstream.close(resolveClose));
  if (directory) await rm(directory, { recursive: true, force: true });
});

const button = (page, name) => page.getByRole('button', { name, exact: true });
const tab = (page, name) => page.getByRole('navigation', { name: 'Secciones' }).getByRole('button', { name, exact: true });
const visible = locator => locator.waitFor({ state: 'visible' });

async function open(t, options = {}) {
  const context = await browser.newContext({ viewport: { width: 390, height: 844 }, reducedMotion: 'reduce', serviceWorkers: 'block', ...options });
  t.after(() => context.close());
  const page = await context.newPage();
  page.setDefaultTimeout(7000);
  await page.goto(baseUrl + '/');
  return page;
}

test('Hoy abre en 390 px con la ficha, una sola acción y objetivos de 44 px', async t => {
  const page = await open(t);
  await visible(page.getByRole('heading', { name: 'Fecha de vencimiento' }));
  await visible(page.getByText('The Dager Habit', { exact: true }));
  const primary = button(page, 'Agregar un libro');
  await visible(primary);
  assert.ok((await primary.boundingBox()).height >= 44);
  for (const name of ['Hoy', 'Biblioteca', 'Ajustes']) assert.ok((await tab(page, name).boundingBox()).height >= 44);
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'hay scroll horizontal');
});

test('agrega un libro a mano, lee, sella el volcado y ve su calendario', async t => {
  const page = await open(t);
  await tab(page, 'Biblioteca').click();
  await page.getByLabel('Título, autor o ISBN').fill('Libro de prueba');
  await button(page, 'Agregar «Libro de prueba» igual').click();
  await visible(page.getByText('Agregué «Libro de prueba».'));

  await tab(page, 'Hoy').click();
  await button(page, 'Leer «Libro de prueba»').click();
  await button(page, 'Empezar').click();
  await visible(page.getByRole('timer'));
  await button(page, 'Terminé de leer').click();
  await page.getByLabel(/¿Qué recordás/).fill('Una historia sobre la memoria.');
  await button(page, 'Sellar').click();
  await visible(page.getByText('Sellado', { exact: true }));
  await visible(page.getByText(/Tu primer repaso es el/));
  await button(page, 'Volver a Hoy').click();

  await visible(page.getByText('+2 días', { exact: false }));
  await visible(page.getByText('Pendiente', { exact: true }));
  await visible(page.getByText('Tu primer repaso o volcado planta la semilla.'));
});

test('el repaso muestra el volcado recién después de intentar recordar y se califica con dos botones', async t => {
  const page = await open(t);
  const item = { sessionId: 7, bookId: 1, bookTitle: 'Dune', readOn: '2026-11-20', dueOn: '2026-11-22', stage: 0 };
  await page.route('**/api/reviews', route => route.fulfill({ json: { today: '2026-11-22', due: [item], upcoming: [] } }));
  await page.route('**/api/sessions/7', route => route.fulfill({
    json: { id: 7, bookId: 1, bookTitle: 'Dune', readOn: '2026-11-20', recall: 'Arrakis y la especia.', dueOn: '2026-11-22', stage: 0 },
  }));
  let sent;
  await page.route('**/api/sessions/7/review', route => {
    sent = route.request().postDataJSON();
    return route.fulfill({ json: { id: 7, stage: 1, dueOn: '2026-11-25', done: false } });
  });
  await page.reload();
  await button(page, 'Repasar «Dune»').click();
  await visible(page.getByText(/¿Qué recordás de lo que leíste el/));
  assert.equal(await page.getByText('Arrakis y la especia.').count(), 0);
  await button(page, 'Ver mi volcado').click();
  await visible(page.getByText('Arrakis y la especia.'));
  await button(page, 'Lo recordaba').click();
  await visible(page.getByText(/Próximo repaso/));
  assert.deepEqual(sent, { remembered: true });
});

test('Ajustes guarda y quita una pausa', async t => {
  const page = await open(t);
  await tab(page, 'Ajustes').click();
  await visible(button(page, 'Pausar esos días'));
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'hay scroll horizontal en Ajustes');
  await button(page, 'Pausar esos días').click();
  await visible(page.getByText('Pausa guardada.'));
  await visible(page.getByRole('heading', { name: 'Recordatorios' }));
  await visible(button(page, 'Quitar'));
  await button(page, 'Quitar').click();
  await visible(page.getByText('Pausa quitada.'));
});

test('un pedido que cambia datos sin la cabecera de la web se rechaza', async t => {
  const page = await open(t);
  const response = await page.request.post(baseUrl + '/api/pauses', { data: { from: '2030-01-01', to: '2030-01-02' } });
  assert.equal(response.status(), 403);
});

test('busca un libro en el catálogo y lo agrega con un toque', { skip: Boolean(external) }, async t => {
  const page = await open(t);
  await tab(page, 'Biblioteca').click();
  await page.getByLabel('Título, autor o ISBN').fill('ficciones');
  await button(page, 'Buscar').click();
  await visible(page.getByText('Jorge Luis Borges · 174 págs.'));
  await button(page, 'Agregar').first().click();
  await visible(page.getByText('Agregué «Ficciones».'));
  await visible(page.getByText('pág. 0 de 174'));
});

test('trae un respaldo de la versión anterior y avisa cuánto importó', async t => {
  const page = await open(t);
  await tab(page, 'Ajustes').click();
  const backup = { version: 1, books: [{ id: 'x', title: 'Libro viejo', author: 'Autora', totalPages: 120, page: 30 }],
    study: { sessions: [{ id: 's', bookId: 'x', step: 'done', recall: 'Lo que recordaba', exam: ['¿Qué?'], closedOn: '2026-11-15' }], attempts: [] } };
  await page.getByLabel('Archivo de respaldo').setInputFiles({ name: 'respaldo.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(backup)) });
  await visible(page.getByText(/Traje 1 libros y 1 sesiones/));
  await page.getByLabel('Archivo de respaldo').setInputFiles({ name: 'roto.json', mimeType: 'application/json', buffer: Buffer.from('{no es json') });
  await visible(page.getByText('Ese archivo no es un respaldo válido.'));
});

test('activa el acceso con contraseña, vuelve a ingresar y lo desactiva', async t => {
  const page = await open(t);
  await tab(page, 'Ajustes').click();
  await page.getByLabel('Usuario', { exact: true }).fill('matias');
  await page.getByLabel(/Contraseña \(10/).fill('una clave larga');
  await button(page, 'Activar el acceso con contraseña').click();
  await visible(page.getByText('Listo: desde ahora hace falta ingresar.'));

  await button(page, 'Cerrar sesión').click();
  await visible(page.getByRole('heading', { name: 'Ingresar' }));
  await page.getByLabel('Usuario').fill('matias');
  await page.getByLabel('Contraseña').fill('clave equivocada');
  await button(page, 'Ingresar').click();
  await visible(page.getByRole('alert').filter({ hasText: 'Usuario o contraseña incorrectos.' }));
  await page.getByLabel('Contraseña').fill('una clave larga');
  await button(page, 'Ingresar').click();
  await visible(page.getByRole('heading', { name: 'Fecha de vencimiento' }));

  await page.reload();
  await visible(page.getByRole('heading', { name: 'Fecha de vencimiento' }));
  await tab(page, 'Ajustes').click();
  await page.getByLabel('Contraseña', { exact: true }).fill('una clave larga');
  await button(page, 'Desactivar el acceso con contraseña').click();
  await visible(page.getByText('El acceso volvió a ser abierto.'));
});
