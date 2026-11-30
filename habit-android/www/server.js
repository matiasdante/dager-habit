const portal = window.Capacitor.Plugins.Server;
const panel = document.querySelector('#server');
const summary = panel.querySelector('summary');
const address = document.querySelector('#address');
const addressError = document.querySelector('#address-error');
const current = document.querySelector('#current-server');
const form = document.querySelector('form');
const connect = form.querySelector('button');
const feedback = document.querySelector('#feedback');
const welcome = document.querySelector('#welcome');
const main = document.querySelector('main');

function resize() {
  void portal.resize({ height: Math.ceil(main.getBoundingClientRect().height), expanded: panel.open });
}

function showAddress(url) {
  address.value = url;
  current.textContent = new URL(url).host;
}

function clearError() {
  address.removeAttribute('aria-invalid');
  address.setAttribute('aria-describedby', 'address-help');
  addressError.hidden = true;
  addressError.textContent = '';
}

function invalidAddress(message) {
  address.setAttribute('aria-invalid', 'true');
  address.setAttribute('aria-describedby', 'address-help address-error');
  addressError.textContent = message;
  addressError.hidden = false;
  address.focus();
}

new ResizeObserver(resize).observe(main);
panel.addEventListener('toggle', resize);
address.addEventListener('input', clearError);

portal.addListener('connectionError', ({ message }) => {
  feedback.textContent = message;
  panel.open = true;
});

form.addEventListener('submit', async event => {
  event.preventDefault();
  clearError();
  feedback.textContent = '';
  address.value = address.value.trim();
  if (!address.validity.valid) {
    invalidAddress('Ingresá una URL HTTPS, por ejemplo https://habit.ejemplo.com.');
    return;
  }

  connect.disabled = true;
  try {
    const saved = await portal.connect({ url: address.value });
    showAddress(saved.url);
    welcome.hidden = true;
    panel.open = false;
    summary.focus({ preventScroll: true });
  } catch (error) {
    invalidAddress(error.message);
  } finally {
    connect.disabled = false;
  }
});

portal.initialize().then(({ url }) => {
  if (url) showAddress(url);
  else {
    welcome.hidden = false;
    panel.open = true;
  }
});
