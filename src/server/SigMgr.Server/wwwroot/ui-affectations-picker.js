// Champ « rechercher puis choisir » (motif ARIA « combobox » avec liste) pour l'écran « Affectations » :
// groupes, personnes, adresses. Clavier : flèches pour parcourir, Entrée pour choisir, Échap pour fermer.
import { h } from './core.js';

let pickerCounter = 0;
const fold = (t) => String(t || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();

export { fold };

// search(texte) → [{ value, label, hint, kind }] ; onPick(élément). freeText(texte) → élément ou null (ex. adresse saisie).
// hideLabel : libellé lu par les lecteurs d'écran seulement (le titre de l'étape le dit déjà à l'écran).
export function picker({ id, label, placeholder, search, onPick, freeText, max = 30, help, hideLabel = false }) {
  const base = id || 'picker-' + (++pickerCounter);
  const listId = base + '-liste';
  const input = h('input', {
    type: 'text', id: base, role: 'combobox', autocomplete: 'off', placeholder,
    'aria-autocomplete': 'list', 'aria-expanded': 'false', 'aria-controls': listId,
  });
  const list = h('ul', { id: listId, role: 'listbox', class: 'picker-list', hidden: true, 'aria-label': label });
  const status = h('p', { class: 'sr-only', 'aria-live': 'polite' });
  let items = [];
  let active = -1;

  const close = () => { list.hidden = true; input.setAttribute('aria-expanded', 'false'); input.removeAttribute('aria-activedescendant'); active = -1; };
  const highlight = (i) => {
    active = i;
    [...list.children].forEach((li, k) => li.setAttribute('aria-selected', k === i ? 'true' : 'false'));
    const el = list.children[i];
    if (el && el.id) { input.setAttribute('aria-activedescendant', el.id); el.scrollIntoView({ block: 'nearest' }); }
  };
  const choose = (item) => {
    if (!item) return;
    onPick(item);
    input.value = '';
    close();
  };
  const draw = () => {
    const q = input.value.trim();
    const found = search(q);
    items = found.slice(0, max);
    const free = freeText ? freeText(q) : null;
    if (free && !items.some((i) => fold(i.value) === fold(free.value))) items.unshift(free);
    list.replaceChildren(...items.map((item, i) => h('li', {
      id: base + '-opt-' + i, role: 'option', 'aria-selected': 'false', class: 'picker-option',
      onmousedown: (e) => { e.preventDefault(); choose(item); },
    }, h('span', { class: 'picker-label', text: item.label }), item.hint ? h('span', { class: 'picker-hint', text: item.hint }) : null)));
    if (!items.length) list.append(h('li', { class: 'picker-empty', role: 'presentation', text: q ? 'Aucun résultat pour « ' + q + ' ».' : 'Tapez quelques lettres.' }));
    if (found.length > max) list.append(h('li', { class: 'picker-empty', role: 'presentation', text: (found.length - max) + ' autres résultats : précisez la recherche.' }));
    list.hidden = false;
    input.setAttribute('aria-expanded', 'true');
    status.textContent = items.length ? items.length + ' résultat(s), flèches pour parcourir, Entrée pour choisir.' : 'Aucun résultat.';
    active = -1;
  };
  // La liste s'ouvre quand on tape (ou flèche bas, ou clic) : pas à l'arrivée du focus, pour ne pas masquer la page.
  input.addEventListener('input', draw);
  input.addEventListener('click', () => { if (list.hidden) draw(); });
  input.addEventListener('blur', () => setTimeout(close, 120));
  input.addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); if (list.hidden) draw(); highlight(Math.min(items.length - 1, active + 1)); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); highlight(Math.max(0, active - 1)); }
    else if (e.key === 'Enter') { if (!list.hidden && items.length) { e.preventDefault(); choose(items[active >= 0 ? active : 0]); } }
    else if (e.key === 'Escape') { if (!list.hidden) { e.preventDefault(); e.stopPropagation(); close(); } }
  });
  const helpId = help ? base + '-aide' : null;
  if (helpId) input.setAttribute('aria-describedby', helpId);
  const element = h('div', { class: 'picker' },
    h('label', { for: base, text: label, class: hideLabel ? 'sr-only' : undefined }),
    h('div', { class: 'picker-box' }, input, list),
    help ? h('p', { class: 'field-help', id: helpId, text: help }) : null,
    status);
  element.input = input;
  return element;
}
