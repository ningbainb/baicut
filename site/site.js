'use strict';

const one = selector => document.querySelector(selector);
const menu = one('.burger');
const links = one('#links');
function setMenu(open) {
  links.classList.toggle('open', open);
  menu.setAttribute('aria-expanded', String(open));
  menu.setAttribute('aria-label', open ? '关闭导航' : '打开导航');
}
menu.addEventListener('click', () => setMenu(!links.classList.contains('open')));
document.addEventListener('click', event => {
  if (!menu.contains(event.target)) setMenu(false);
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && links.classList.contains('open')) {
    setMenu(false);
    menu.focus();
  }
});

const controls = [...document.querySelectorAll('.steps button')];
const current = one('.inspect img');
const caption = one('#screen figcaption');
function select(button) {
  for (const item of controls) item.setAttribute('aria-pressed', String(item === button));
  current.src = 'assets/' + button.dataset.image + '.webp?v=42.1';
  current.alt = caption.textContent = button.dataset.alt;
}
controls.forEach((button, index) => {
  button.addEventListener('click', () => select(button));
  button.addEventListener('keydown', event => {
    const delta = {ArrowRight: 1, ArrowLeft: -1, ArrowDown: 1, ArrowUp: -1}[event.key];
    if (!delta) return;
    event.preventDefault();
    const next = controls[(index + delta + controls.length) % controls.length];
    next.focus();
    select(next);
  });
});

const split = one('.split');
const slider = one('.split input');
function updateSplit() {
  const value = slider.valueAsNumber;
  split.style.setProperty('--position', value + '%');
  slider.setAttribute('aria-valuetext', '原片 ' + value + '%，成片 ' + (100 - value) + '%');
  one('.split .left').hidden = value < 19;
  one('.split .right').hidden = value > 75;
}
slider.addEventListener('input', updateSplit);
updateSplit();

const photo = one('#photo');
const zoom = one('.zoom');
const full = one('.zoom img');
const video = one('video');
const film = one('#film');
if (typeof film.showModal === 'function') {
  document.querySelectorAll('.film-link').forEach(link => link.addEventListener('click', event => {
    if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
    event.preventDefault();
    if (!video.poster) video.poster = one('.split .before').src;
    film.showModal();
    video.play().catch(() => { /* Native controls remain available if play is blocked. */ });
  }));
  video.addEventListener('error', () => one('.playback-error').hidden = false);
  one('video source').addEventListener('error', () => one('.playback-error').hidden = false);
  function stopFilm() {
    video.pause();
    if (video.readyState > 0) video.currentTime = 0;
  }
  film.addEventListener('cancel', stopFilm);
  film.querySelector('form').addEventListener('submit', stopFilm);
  film.addEventListener('close', () => { if (!film.open) stopFilm(); });
  for (const dialog of [photo, film]) {
    dialog.addEventListener('click', event => {
      if (event.target !== dialog) return;
      const box = dialog.getBoundingClientRect();
      if (event.clientX < box.left || event.clientX > box.right ||
          event.clientY < box.top || event.clientY > box.bottom) {
        if (dialog === film) stopFilm();
        dialog.close();
      }
    });
  }
}
one('.inspect').addEventListener('click', () => {
  if (typeof photo.showModal !== 'function') { location.href = current.src; return; }
  one('#picture-title').textContent = current.alt;
  full.src = current.src;
  full.alt = current.alt;
  zoom.classList.remove('large');
  photo.showModal();
  zoom.scrollTo(0,0);
});
zoom.addEventListener('keydown', event => {
  if (event.key === 'Enter' || event.key === ' ') {
    event.preventDefault();
    zoom.click();
  }
});
zoom.addEventListener('click', event => {
  const rect = full.getBoundingClientRect();
  const x = event.detail ? (event.clientX - rect.left) / rect.width : .5;
  const y = event.detail ? (event.clientY - rect.top) / rect.height : .5;
  if (zoom.classList.toggle('large')) {
    zoom.scrollTo(x * full.clientWidth - zoom.clientWidth / 2, y * full.clientHeight - zoom.clientHeight / 2);
  }
});

for (const copy of document.querySelectorAll('.copy')) {
  let timer;
  copy.addEventListener('click', async () => {
    clearTimeout(timer);
    const code = copy.closest('.command').querySelector('code');
    try {
      await navigator.clipboard.writeText(code.textContent);
      copy.textContent = '已复制';
    } catch {
      const range = document.createRange();
      range.selectNodeContents(code);
      const selection = window.getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
      copy.textContent = '已选中，请手动复制';
    }
    timer = setTimeout(() => {copy.textContent = '复制命令';}, 2300);
  });
}
