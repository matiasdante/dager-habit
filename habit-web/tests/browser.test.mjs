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
// HABIT_TEST_BASE_URL requiere una instancia local descartable con la cuenta inicial pendiente.
const external = process.env.HABIT_TEST_BASE_URL;
const adminPassword = 'clave de pruebas admin';
let upstream;
let api;
let browser;
let directory;
let baseUrl = external;
let adminStorage;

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
const tab = (page, name) => page.getByRole('navigation', { name: 'Secciones' }).getByRole('link', { name, exact: true });
const settingsLink = (page, name) => page.getByRole('navigation', { name: 'Secciones de ajustes' }).getByRole('link', { name });
const visible = locator => locator.waitFor({ state: 'visible' });

async function configureAdmin() {
  const context = await browser.newContext({ viewport: { width: 390, height: 844 }, serviceWorkers: 'block' });
  try {
    const page = await context.newPage();
    page.setDefaultTimeout(7000);
    await page.goto(baseUrl + '/');
    await page.locator('.launch-intro').waitFor({ state: 'detached' });
    await visible(page.getByRole('heading', { name: 'Ingresar', exact: true }));
    assert.equal(await page.getByLabel('Usuario', { exact: true }).inputValue(), 'admin');
    assert.equal(await page.getByLabel('Contraseña', { exact: true }).inputValue(), '');
    assert.equal((await page.request.get(baseUrl + '/api/books')).status(), 401);
    await button(page, 'Ingresar').click();
    await visible(page.getByRole('heading', { name: 'Elegí la contraseña de admin' }));
    assert.equal((await page.request.get(baseUrl + '/api/books')).status(), 401);
    await page.getByLabel(/Contraseña nueva/).first().fill(adminPassword);
    await page.getByLabel('Repetí la contraseña nueva').fill('una clave diferente');
    await button(page, 'Guardar contraseña e ingresar').click();
    await visible(page.getByText('Las contraseñas no coinciden.'));
    await page.getByLabel('Repetí la contraseña nueva').fill(adminPassword);
    await button(page, 'Guardar contraseña e ingresar').click();
    const zoom = page.locator('.launch-login');
    await visible(zoom);
    assert.equal(await zoom.locator('.launch-wordmark').evaluate(element => getComputedStyle(element).animationName), 'launch-zoom');
    await zoom.waitFor({ state: 'detached' });
    await visible(page.getByRole('heading', { name: 'Hoy', exact: true }));
    return await context.storageState();
  } finally { await context.close(); }
}

function administratorStorage() { return adminStorage ??= configureAdmin(); }

async function open(t, { signedIn = true, ...options } = {}) {
  const storageState = signedIn ? await administratorStorage() : undefined;
  const context = await browser.newContext({ viewport: { width: 390, height: 844 }, reducedMotion: 'reduce', serviceWorkers: 'block', storageState, ...options });
  t.after(() => context.close());
  const page = await context.newPage();
  page.setDefaultTimeout(7000);
  await page.goto(baseUrl + '/');
  return page;
}

test('el primer ingreso obliga a elegir una contraseña y hace zoom al abrir la app', async () => {
  await administratorStorage();
});

test('Hoy abre en 390 px con la ficha, una sola acción y objetivos de 44 px', async t => {
  const page = await open(t);
  await visible(page.getByRole('heading', { name: 'Hoy', exact: true }));
  await visible(page.getByText('The Dager Habit', { exact: true }));
  const primary = button(page, 'Agregar un libro');
  await visible(primary);
  assert.ok((await primary.boundingBox()).height >= 44);
  for (const name of ['Hoy', 'Biblioteca', 'Ajustes']) assert.ok((await tab(page, name).boundingBox()).height >= 44);
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'hay scroll horizontal');
});

test('el teclado llega al contenido y las secciones admiten enlaces e historial', async t => {
  const page = await open(t);
  await visible(page.getByRole('heading', { name: 'Hoy', exact: true }));
  assert.equal(await page.locator('.launch-intro').count(), 0);
  assert.equal(await page.locator('.screen').evaluate(element => getComputedStyle(element).animationName), 'none');
  await page.keyboard.press('Tab');
  assert.equal(await page.locator(':focus').textContent(), 'Ir al contenido');
  await page.keyboard.press('Enter');
  assert.equal(await page.locator(':focus').getAttribute('id'), 'main');
  await page.keyboard.press('Tab');
  assert.equal(await page.locator(':focus').textContent(), 'Agregar un libro');
  await page.keyboard.press('Enter');
  await visible(page.getByRole('heading', { name: 'Biblioteca' }));
  assert.equal(new URL(page.url()).hash, '#biblioteca');
  assert.equal(await tab(page, 'Biblioteca').getAttribute('aria-current'), 'page');
  await page.goBack();
  await visible(page.getByRole('heading', { name: 'Hoy', exact: true }));
  await page.goForward();
  await page.reload();
  await visible(page.getByRole('heading', { name: 'Biblioteca' }));
});

test('la introducción escribe el nombre completo antes del zoom y libera la página al terminar', async t => {
  const page = await open(t, { reducedMotion: 'no-preference' });
  const intro = page.locator('.launch-intro');
  await visible(intro);
  assert.equal(await intro.getAttribute('aria-hidden'), 'true');
  assert.equal(await intro.locator('button').count(), 0);
  const sequence = await intro.evaluate(element => {
    const wordmark = element.querySelector('.launch-wordmark');
    const zoom = wordmark.getAnimations()[0].effect;
    const lastLetter = wordmark.querySelector('.launch-line:last-child .launch-letter:last-child');
    const letter = lastLetter.getAnimations()[0].effect.getComputedTiming();
    return {
      lastLetterEnds: letter.endTime,
      zoomStarts: zoom.getTiming().duration * zoom.getKeyframes()[1].computedOffset,
      scale: zoom.getKeyframes().at(-1).transform,
    };
  });
  assert.ok(sequence.lastLetterEnds < sequence.zoomStarts);
  assert.match(sequence.scale, /^scale\([2-9]/);
  await intro.waitFor({ state: 'detached' });
  await visible(page.getByRole('heading', { name: 'Hoy', exact: true }));
});

test('el teclado conserva el acceso al contenido durante la introducción y las secciones entran con fundido', async t => {
  const page = await open(t, { reducedMotion: 'no-preference' });
  const intro = page.locator('.launch-intro');
  await visible(intro);
  await page.keyboard.press('Tab');
  await visible(page.getByRole('link', { name: 'Ir al contenido' }).and(page.locator(':focus')));
  await intro.waitFor({ state: 'detached' });
  await page.keyboard.press('Enter');
  await visible(page.locator('main:focus'));
  for (const name of ['Biblioteca', 'Ajustes', 'Hoy']) {
    await tab(page, name).click();
    await visible(page.getByRole('heading', { name, exact: true }));
    assert.deepEqual(await page.locator('.screen').evaluate(element => {
      const style = getComputedStyle(element);
      return [style.animationName, style.animationDuration];
    }), ['screen-fade', '0.3s']);
    assert.equal(await page.locator('.launch-intro').count(), 0);
  }
  await page.reload();
  await visible(intro);
  await page.keyboard.press('Escape');
  await intro.waitFor({ state: 'detached' });
});

test('agrega un libro a mano, lee, sella el volcado y ve su calendario', async t => {
  const page = await open(t, { reducedMotion: 'no-preference' });
  await page.addInitScript(() => {
    window.effectDurations = [];
    const start = AudioBufferSourceNode.prototype.start;
    AudioBufferSourceNode.prototype.start = function (...args) {
      window.effectDurations.push(this.buffer.duration);
      return start.apply(this, args);
    };
  });
  await page.reload();
  await page.locator('.launch-intro').waitFor({ state: 'detached' });
  await tab(page, 'Biblioteca').click();
  await page.getByLabel('Título, autor o ISBN').fill('Libro de prueba');
  await button(page, 'Agregar "Libro de prueba" igual').click();
  await visible(page.getByText('Agregué "Libro de prueba".'));

  await tab(page, 'Hoy').click();
  await button(page, 'Leer "Libro de prueba"').click();
  await visible(page.getByText('15 min', { exact: true }));
  await visible(page.getByText('30 min', { exact: true }));
  const free = page.getByRole('radio', { name: 'Libre', exact: true });
  await free.check();
  await visible(page.getByText(/cuenta como dos días de crecimiento/));
  await visible(page.getByText(/también te da un abono/));
  await button(page, 'Empezar').click();
  await visible(page.getByRole('timer'));
  const music = button(page, 'Música ambiente');
  const audio = await page.locator('audio').elementHandle();
  assert.ok(await audio.evaluate(element => element.paused));
  await music.click();
  await page.waitForFunction(element => !element.paused && element.currentTime > 0, audio);
  await visible(music.and(page.locator('[aria-pressed="true"]')));
  await music.click();
  await page.waitForFunction(element => element.paused, audio);
  await visible(music.and(page.locator('[aria-pressed="false"]')));
  await music.click();
  await page.waitForFunction(element => !element.paused, audio);
  await button(page, 'Terminé de leer').click();
  await visible(page.getByRole('heading', { name: 'Volcado', exact: true }).and(page.locator(':focus')));
  assert.ok(await audio.evaluate(element => element.paused));
  await page.getByLabel(/¿Qué recordás/).fill('Una historia sobre la memoria.');
  await page.getByLabel(/Hasta qué página/).fill('12');
  await page.goBack();
  await visible(page.getByRole('heading', { name: 'Biblioteca', exact: true }));
  await page.goForward();
  await visible(button(page, 'Retomar volcado'));
  await page.reload();
  await button(page, 'Retomar volcado').click();
  assert.equal(await page.getByLabel(/¿Qué recordás/).inputValue(), 'Una historia sobre la memoria.');
  assert.equal(await page.getByLabel(/Hasta qué página/).inputValue(), '12');
  let allowSave;
  const pendingSave = new Promise(resolve => { allowSave = resolve; });
  await page.route('**/api/sessions/*/finish', async route => { await pendingSave; await route.continue(); }, { times: 1 });
  try {
    await button(page, 'Sellar').click();
    assert.equal(await page.getByLabel(/¿Qué recordás/).evaluate(field => field.readOnly), true);
  } finally { allowSave(); }
  await visible(page.getByText('Sellado', { exact: true }));
  await visible(page.getByText(/Tu primer repaso es el/));
  const watering = page.locator('.watering-can');
  await watering.waitFor({ state: 'attached' });
  assert.equal(await watering.evaluate(element => getComputedStyle(element).animationName), 'tilt-can');
  assert.equal(await page.locator('.watering-drops path').count(), 3);
  await visible(page.getByText('Al cierre del día · 1 día de crecimiento'));
  await page.waitForFunction(() => window.effectDurations.length === 2);
  const [stamp, water] = await page.evaluate(() => window.effectDurations);
  assert.ok(stamp < 0.7 && water > 1 && water < 1.4, 'el sello tiene que sonar antes que el riego');
  await button(page, 'Volver a Hoy').click();

  await visible(page.getByText('+2 días', { exact: false }));
  await visible(page.getByText('Pendiente', { exact: true }));
  await visible(page.getByText('Al cierre del día aparece tu primera semilla.', { exact: true }));
  await page.reload();
  await visible(page.getByRole('heading', { name: 'Hoy', exact: true }));
  assert.equal(await button(page, 'Retomar volcado').count(), 0);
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
  await button(page, 'Repasar "Dune"').click();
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
  await visible(settingsLink(page, 'Hábito'));
  assert.equal(await button(page, 'Pausar esos días').isVisible(), false);
  await settingsLink(page, 'Hábito').press('Enter');
  assert.equal(new URL(page.url()).hash, '#ajustes/habito');
  await visible(page.getByRole('heading', { name: 'Hábito', exact: true }).and(page.locator(':focus')));
  await visible(button(page, 'Pausar esos días'));
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'hay scroll horizontal en Ajustes');
  const from = page.getByLabel('Desde', { exact: true });
  const to = page.getByLabel('Hasta', { exact: true });
  const originalEnd = await to.inputValue();
  await from.fill(originalEnd);
  await to.fill(await from.getAttribute('min'));
  await button(page, 'Pausar esos días').click();
  await visible(page.locator('#pause-to-error'));
  assert.equal(await to.getAttribute('aria-invalid'), 'true');
  assert.equal(await to.getAttribute('aria-describedby'), 'pause-to-error');
  assert.equal(await from.getAttribute('aria-invalid'), null);
  await from.fill(await from.getAttribute('min'));
  await to.fill(originalEnd);
  await button(page, 'Pausar esos días').click();
  await visible(page.getByText('Pausa guardada.'));
  const remove = page.getByRole('button', { name: /^Quitar pausa del/ });
  await visible(remove);
  await remove.click();
  await visible(page.getByText('Pausa quitada.'));
  await page.goBack();
  await visible(settingsLink(page, 'Avisos y sonido'));
});

test('la preferencia de efectos queda guardada en el navegador', async t => {
  const page = await open(t);
  await tab(page, 'Ajustes').click();
  await settingsLink(page, 'Avisos y sonido').click();
  const sound = page.getByRole('checkbox', { name: 'Efectos de sello, riego y repaso' });
  assert.equal(await sound.isChecked(), true);
  await sound.uncheck();
  await page.reload();
  await visible(sound);
  assert.equal(await sound.isChecked(), false);
});

test('Ajustes conserva el menú lateral y restaura una sección al recargar', async t => {
  const page = await open(t, { viewport: { width: 1440, height: 900 } });
  await tab(page, 'Ajustes').click();
  await visible(page.getByRole('heading', { name: 'Pausa', exact: true }));
  const account = settingsLink(page, 'Cuenta y acceso');
  await account.click();
  await visible(page.getByRole('heading', { name: 'Segundo factor' }));
  assert.equal(await account.getAttribute('aria-current'), 'page');
  await visible(settingsLink(page, 'Datos y respaldo'));
  assert.equal(await button(page, 'Pausar esos días').count(), 0);
  await page.reload();
  await visible(page.getByRole('heading', { name: 'Cuenta y acceso', exact: true }));
  assert.equal(await account.getAttribute('aria-current'), 'page');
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
  await visible(page.getByText('Jorge Luis Borges, 174 págs.'));
  await button(page, 'Agregar Ficciones').click();
  await visible(page.getByText('Agregué "Ficciones".'));
  await visible(page.getByText('pág. 0 de 174'));
});

test('trae un respaldo de la versión anterior y avisa cuánto importó', async t => {
  const page = await open(t);
  await tab(page, 'Ajustes').click();
  await settingsLink(page, 'Datos y respaldo').click();
  const backup = { version: 1, books: [{ id: 'x', title: 'Libro viejo', author: 'Autora', totalPages: 120, page: 30 }],
    study: { sessions: [{ id: 's', bookId: 'x', step: 'done', recall: 'Lo que recordaba', exam: ['¿Qué?'], closedOn: '2026-11-15' }], attempts: [] } };
  await page.getByLabel('Archivo de respaldo').setInputFiles({ name: 'respaldo.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(backup)) });
  await visible(page.getByText(/Importé 1 libro y 1 sesión/));
  await page.getByLabel('Archivo de respaldo').setInputFiles({ name: 'roto.json', mimeType: 'application/json', buffer: Buffer.from('{no es json') });
  await visible(page.getByText('Ese archivo no es un respaldo JSON válido.'));
  assert.equal(await page.getByLabel('Archivo de respaldo').getAttribute('aria-describedby'), 'backup-help backup-file-error');
});

test('Ajustes confirma la contraseña de admin y el usuario nuevo puede ingresar', async t => {
  const page = await open(t, { signedIn: false });
  await page.getByLabel('Usuario', { exact: true }).fill('admin');
  await page.getByLabel('Contraseña', { exact: true }).fill('clave equivocada');
  await button(page, 'Ingresar').click();
  await visible(page.getByRole('alert').filter({ hasText: 'Usuario o contraseña incorrectos.' }));
  await page.getByLabel('Contraseña', { exact: true }).fill(adminPassword);
  await button(page, 'Ingresar').click();
  await visible(page.getByRole('heading', { name: 'Hoy', exact: true }));
  assert.equal(await page.locator('.launch-login').count(), 0);

  await page.reload();
  await visible(page.getByRole('heading', { name: 'Hoy', exact: true }));
  await tab(page, 'Ajustes').click();
  await settingsLink(page, 'Cuenta y acceso').click();
  await page.getByLabel('Usuario nuevo').fill('ana');
  await page.getByLabel('Contraseña inicial').fill('clave de lectura de ana');
  const validate = page.getByLabel('Tu contraseña de administración');
  await validate.fill('clave equivocada');
  await button(page, 'Crear persona').click();
  await visible(page.getByText('La contraseña de administración no coincide.'));
  assert.equal(await validate.getAttribute('aria-describedby'), 'person-admin-password-error');
  assert.equal(await page.getByLabel('Usuario nuevo').getAttribute('aria-invalid'), null);
  await validate.fill(adminPassword);
  await button(page, 'Crear persona').click();
  await visible(page.getByText('Creé la persona.'));
  await button(page, 'Cerrar sesión').click();
  await visible(page.getByRole('heading', { name: 'Ingresar' }));
  assert.equal((await page.request.get(baseUrl + '/api/books')).status(), 401);
  await page.getByLabel('Usuario', { exact: true }).fill('ana');
  await page.getByLabel('Contraseña', { exact: true }).fill('clave de lectura de ana');
  await button(page, 'Ingresar').click();
  await visible(button(page, 'Agregar un libro'));
  await tab(page, 'Ajustes').click();
  await settingsLink(page, 'Cuenta y acceso').click();
  assert.equal(await button(page, 'Crear persona').count(), 0);
});
