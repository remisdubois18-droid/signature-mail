// Chantier S1 (signatures) : champ unique « Aperçu pour… » de l'éditeur. Une zone de saisie qui affiche la personne
// choisie ; un clic ou une frappe ouvre la liste (profils d'essai, puis « Personnes et services » filtré, 300 noms au plus :
// la recherche couvre toutes les personnes). Clavier : flèches, Entrée, Échap ; la première personne trouvée devient celle de l'aperçu.
// Valeurs : « p:<id> » (personne de l'annuaire) ou « essai:<profil> » (profil d'essai, jamais enregistré).
import { h, personName } from './core.js';

const fold = (text) => String(text || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();

export function personPicker({ people, profiles, value, onChange, max = 300 }) {
  let current = value;
  let active = -1;
  let options = [];
  const labelOf = (v) => {
    if (v.startsWith('essai:')) {
      const profile = profiles.find(([id]) => 'essai:' + id === v);
      return 'Profil d\'essai : ' + (profile ? profile[1] : v.slice(6));
    }
    const p = people.find((x) => 'p:' + x.id === v);
    return p ? personName(p) : '';
  };
  const input = h('input', {
    type: 'text', id: 'tpl-preview-search', class: 'tpl-picker-input', autocomplete: 'off', spellcheck: 'false',
    role: 'combobox', 'aria-autocomplete': 'list', 'aria-expanded': 'false', 'aria-controls': 'tpl-preview-list',
    placeholder: 'Nom, e-mail ou « essai »…', value: labelOf(current),
  });
  const list = h('ul', { class: 'tpl-picker-list', id: 'tpl-preview-list', role: 'listbox', 'aria-label': 'Personnes et profils d\'essai', hidden: true });
  const toggle = h('button', { type: 'button', class: 'tpl-picker-toggle', tabindex: '-1', 'aria-label': 'Afficher la liste', title: 'Afficher la liste' }, h('span', { 'aria-hidden': 'true', text: '▾' }));
  const wrap = h('div', { class: 'tpl-picker' }, input, toggle, list);

  function draw(query) {
    const q = fold(query.trim());
    const shownProfiles = profiles.filter(([, label]) => !q || fold('profil d\'essai ' + label).includes(q));
    const matches = q ? people.filter((p) => fold(personName(p) + ' ' + p.email).includes(q)) : people;
    const shownPeople = matches.slice(0, max);
    options = [];
    const option = (v, text, extra) => {
      const el = h('li', { role: 'option', id: 'tpl-preview-opt-' + options.length, class: 'tpl-picker-option', 'data-value': v, 'aria-selected': String(v === current) },
        h('span', { text }), extra ? h('span', { class: 'muted small-text', text: extra }) : null);
      el.addEventListener('mousedown', (e) => { e.preventDefault(); choose(v); });
      options.push(el);
      return el;
    };
    const items = [];
    if (shownProfiles.length) {
      items.push(h('li', { role: 'presentation', class: 'tpl-picker-group', text: 'Profils d\'essai' }),
        ...shownProfiles.map(([id, label]) => option('essai:' + id, label)));
    }
    items.push(h('li', { role: 'presentation', class: 'tpl-picker-group', text: q ? 'Personnes et services (' + matches.length + ' résultat' + (matches.length > 1 ? 's' : '') + ')' : 'Personnes et services' }),
      ...shownPeople.map((p) => option('p:' + p.id, personName(p) + (p.kind === 'SharedMailbox' ? ' (boîte partagée)' : ''), p.email)));
    if (matches.length > shownPeople.length) items.push(h('li', { role: 'presentation', class: 'tpl-picker-more muted small-text', text: 'Précisez la recherche pour voir les autres personnes.' }));
    if (!shownProfiles.length && !matches.length) items.push(h('li', { role: 'presentation', class: 'tpl-picker-more muted small-text', text: 'Personne ne correspond à cette recherche.' }));
    list.replaceChildren(...items);
    setActive(options.findIndex((o) => o.dataset.value === current));
    return shownPeople;
  }

  function setActive(i) {
    if (active >= 0 && options[active]) options[active].classList.remove('active');
    active = i;
    if (active >= 0 && options[active]) {
      options[active].classList.add('active');
      input.setAttribute('aria-activedescendant', options[active].id);
      options[active].scrollIntoView({ block: 'nearest' });
    } else {
      input.removeAttribute('aria-activedescendant');
    }
  }

  function open(query = '') {
    draw(query);
    list.hidden = false;
    input.setAttribute('aria-expanded', 'true');
  }

  function close() {
    list.hidden = true;
    input.setAttribute('aria-expanded', 'false');
    input.removeAttribute('aria-activedescendant');
    input.value = labelOf(current);
  }

  function apply(v) {
    if (v === current) return;
    current = v;
    onChange(v);
  }

  function choose(v) {
    apply(v);
    close();
  }

  input.addEventListener('focus', () => { input.select(); open(''); });
  input.addEventListener('click', () => { if (list.hidden) open(''); });
  input.addEventListener('blur', () => close());
  // Recherche : la première personne trouvée devient la personne de l'aperçu (comme avant ; « Échap » la garde).
  input.addEventListener('input', () => {
    if (list.hidden) { list.hidden = false; input.setAttribute('aria-expanded', 'true'); }
    const found = draw(input.value);
    if (input.value.trim() && found.length) {
      apply('p:' + found[0].id);
      setActive(options.findIndex((o) => o.dataset.value === current));
    }
  });
  input.addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (list.hidden) { open(''); return; }
      if (!options.length) return;
      const step = e.key === 'ArrowDown' ? 1 : -1;
      setActive(active < 0 ? (step > 0 ? 0 : options.length - 1) : (active + step + options.length) % options.length);
    } else if (e.key === 'Enter') {
      if (!list.hidden && active >= 0 && options[active]) { e.preventDefault(); choose(options[active].dataset.value); }
    } else if (e.key === 'Escape') {
      if (!list.hidden) { e.preventDefault(); e.stopPropagation(); close(); input.select(); }
    }
  });
  toggle.addEventListener('mousedown', (e) => e.preventDefault());
  toggle.addEventListener('click', () => { if (list.hidden) { input.focus(); open(''); } else close(); });

  return {
    element: wrap,
    input,
    setValue: (v) => { current = v; if (list.hidden) input.value = labelOf(v); },
  };
}
