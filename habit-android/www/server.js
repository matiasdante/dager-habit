const portal = window.Capacitor.Plugins.Server;
const panel = document.querySelector('#server');
const address = document.querySelector('#address');
const form = document.querySelector('form');
const connect = form.querySelector('button');
const feedback = document.querySelector('#feedback');
const welcome = document.querySelector('#welcome');
const main = document.querySelector('main');

new ResizeObserver(() => portal.resize({ height: Math.ceil(main.getBoundingClientRect().height) })).observe(main);

portal.addListener('connectionError', ({ message }) => {
  feedback.textContent = message;
  panel.open = true;
});

form.addEventListener('submit', async (event) => {
  event.preventDefault();
  connect.disabled = true;
  feedback.textContent = '';
  try {
    const saved = await portal.connect({ url: address.value });
    address.value = saved.url;
    welcome.hidden = true;
    panel.open = false;
    document.querySelector('summary').focus();
  } catch (error) {
    feedback.textContent = error.message;
  } finally {
    connect.disabled = false;
  }
});

portal.initialize().then(({ url }) => {
  if (url) address.value = url;
  else {
    welcome.hidden = false;
    panel.open = true;
  }
});
