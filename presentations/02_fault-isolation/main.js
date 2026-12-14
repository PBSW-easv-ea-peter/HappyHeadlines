import Reveal from './node_modules/reveal.js/dist/reveal.mjs';
import Notes from './node_modules/reveal.js/dist/plugin/notes.mjs';
import slides from './slides.js';

const container = document.querySelector('.reveal .slides');

const fragments = await Promise.all(
  slides.map(async (path) => {
    const res = await fetch(path);
    if (!res.ok) throw new Error(`Could not load slide ${path} (${res.status})`);
    return res.text();
  })
);
container.innerHTML = fragments.join('\n');

Reveal.initialize({
  width: 1280,
  height: 720,
  margin: 0.04,
  hash: true,
  slideNumber: 'c/t',
  transition: 'fade',
  plugins: [Notes],
});
