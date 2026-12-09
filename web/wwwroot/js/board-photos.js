// Public board: optional campus-photo motion; the first photo works without JavaScript.
(() => {
  const hero = document.querySelector('.hero-media')?.closest('.hero');
  const toggle = document.querySelector('.footer-photo-toggle');
  if (!hero || !toggle) return;

  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
  const syncMotion = () => {
    hero.classList.toggle('hero-motion-enabled', !reducedMotion.matches);
    toggle.hidden = reducedMotion.matches;
  };

  toggle.addEventListener('click', () => {
    const paused = hero.classList.toggle('hero-motion-paused');
    toggle.textContent = paused ? 'Play background motion' : 'Pause background motion';
  });
  reducedMotion.addEventListener('change', syncMotion);
  syncMotion();
})();
