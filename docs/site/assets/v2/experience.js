(() => {
  'use strict';
  const one = (selector) => document.querySelector(selector);
  const all = (selector) => [...document.querySelectorAll(selector)];
  const reduced = window.matchMedia('(prefers-reduced-motion: reduce)');
  const theme = one('.theme-switch');
  function syncTheme() {
    const light = document.documentElement.dataset.theme === 'light';
    theme?.setAttribute('aria-pressed', String(light));
    one('meta[name="theme-color"]')?.setAttribute('content', light ? '#f4f6f1' : '#071311');
  }
  theme?.addEventListener('click', () => {
    const selected = document.documentElement.dataset.theme === 'light' ? 'dark' : 'light';
    document.documentElement.dataset.theme = selected;
    try { localStorage.setItem('ghayl-theme', selected); } catch {}
    syncTheme();
  });
  syncTheme();
  const shots = all('[data-shot]');
  const shot = one('#shot');
  const zoom = one('.zoom-dialog');
  function select(button, peers) {
    for (const peer of peers) peer.setAttribute('aria-pressed', String(peer === button));
  }
  for (const button of shots) {
    button.addEventListener('click', () => {
      if (button.getAttribute('aria-pressed') === 'true') return;
      select(button, shots);
      shot.alt = button.dataset.alt;
      shot.src = button.dataset.image;
      one('#shot-caption').textContent = button.dataset.title;
      if (!reduced.matches) shot.animate([{opacity:.35,transform:'translateY(4px)'},{opacity:1,transform:'translateY(0)'}], {duration:260});
    });
  }
  one('[data-expand]')?.addEventListener('click', () => {
    const target = zoom.querySelector('img');
    target.src = shot.currentSrc || shot.src;
    target.alt = shot.alt;
    zoom.showModal();
  });
  zoom?.querySelector('.close')?.addEventListener('click', () => zoom.close());
  zoom?.addEventListener('click', (event) => { if(event.target === zoom) zoom.close(); });
  const nodes = all('[data-node]');
  for (const button of nodes) {
    button.addEventListener('click', () => {
      select(button, nodes);
      one('#node-title').textContent = button.dataset.head;
      one('#node-tech').textContent = button.dataset.tech;
      one('#node-info').textContent = button.dataset.info;
      one('.arch-box').dataset.active = button.dataset.node;
      if (!reduced.matches) one('.inspect').animate([{opacity:.45},{opacity:1}],{duration:210});
    });
  }
  const clips = all('[data-clip]');
  for (const button of clips) {
    button.addEventListener('click', () => {
      select(button, clips);
      for (const panel of all('.videopanel')) {
        const active = panel.id === button.getAttribute('aria-controls');
        if (!active) panel.querySelector('video').pause();
        panel.hidden = !active;
      }
    });
  }
  const navLanguage = one('.lang');
  if(navLanguage && location.hash && /^#[\w-]+$/.test(location.hash)) {
    navLanguage.hash = location.hash;
  }
  const art = one('.hero-art');
  if (art && matchMedia('(hover:hover) and (pointer:fine)').matches) {
    let frame = 0;
    art.addEventListener('pointermove', (event) => {
      if(reduced.matches) return;
      const rect = art.getBoundingClientRect();
      const x = ((event.clientX-rect.left)/rect.width-.5)*7;
      const y = ((event.clientY-rect.top)/rect.height-.5)*6;
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => {
        art.style.setProperty('--art-x', x.toFixed(2)+'px');
        art.style.setProperty('--art-y', y.toFixed(2)+'px');
      });
    });
    art.addEventListener('pointerleave', () => {
      cancelAnimationFrame(frame);
      art.style.setProperty('--art-x', '0px'); art.style.setProperty('--art-y', '0px');
    });
  }
})();
