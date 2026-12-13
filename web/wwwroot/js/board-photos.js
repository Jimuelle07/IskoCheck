// Public board: optional campus-photo motion; the first photo works without JavaScript.
(() => {
  const hero = document.querySelector('.hero-media')?.closest('.hero');
  const toggle = document.querySelector('.footer-photo-toggle');
  if (!hero || !toggle) return;

  let photosLoaded = false;
  const loadPhotos = () => {
    const connection = navigator.connection;
    if (connection?.saveData ||
        ['slow-2g', '2g', '3g'].includes(connection?.effectiveType)) return;

    const images = hero.querySelectorAll('.hero-photo-track img[data-src]');
    for (const image of images) {
      image.srcset = image.dataset.srcset;
      image.src = image.dataset.src;
    }
    photosLoaded = images.length > 0;
    syncMotion();
  };
  const loadWhenIdle = () => {
    const loadAfterConnectionSettles = () => setTimeout(loadPhotos, 500);
    if ('requestIdleCallback' in window) requestIdleCallback(loadAfterConnectionSettles, { timeout: 2000 });
    else setTimeout(loadAfterConnectionSettles, 0);
  };
  if (document.readyState === 'complete') loadWhenIdle();
  else window.addEventListener('load', loadWhenIdle, { once: true });

  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
  const syncMotion = () => {
    hero.classList.toggle('hero-motion-enabled', !reducedMotion.matches);
    toggle.hidden = reducedMotion.matches || !photosLoaded;
  };

  toggle.addEventListener('click', () => {
    const paused = hero.classList.toggle('hero-motion-paused');
    toggle.textContent = paused ? 'Play background motion' : 'Pause background motion';
  });
  reducedMotion.addEventListener('change', syncMotion);
  syncMotion();
})();
