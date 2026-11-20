// Sélection multiple de groupes avec recherche (chantier UX Annuaire) : les groupes choisis sont des étiquettes
// retirables ; la zone de saisie propose les groupes existants et permet d'en créer un nouveau.
// Accessible au clavier (motif « combobox » + « listbox ») : flèches pour parcourir, Entrée pour choisir, Échap pour
// fermer la liste, Retour arrière (zone vide) pour retirer le dernier groupe.
import { h, icon } from './core.js';

let counter = 0;
const fold = (t) => String(t || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();

/**
 * @param {{ id?: string, label: string, selected: string[], available: string[], disabled?: boolean, help?: string,
 *           onChange?: (groups: string[]) => void }} options
 * @returns {HTMLElement & { value: string[], setError: (message: string | null) => void }}
 */
export function groupPicker({ id, label, selected = [], available = [], disabled = false, help, onChange }) {
  const uid = id || 'grp-' + (++counter);
  let groups = [...new Set(selected)];
  let options = [];
  let active = -1;
  const known = [...new Set(available)].sort((a, b) => a.localeCompare(b, 'fr'));

  const chips = h('ul', { class: 'grp-chips', 'aria-label': 'Groupes choisis' });
  const input = h('input', {
    type: 'text', id: uid, role: 'combobox', autocomplete: 'off', 'aria-autocomplete': 'list', 'aria-expanded': 'false',
    'aria-controls': uid + '-liste', placeholder: disabled ? '' : 'Rechercher ou créer un groupe…', disabled: disabled || undefined,
  });
  const list = h('ul', { class: 'grp-options', role: 'listbox', id: uid + '-liste', 'aria-label': 'Groupes proposés', hidden: true });
  const status = h('span', { class: 'sr-only', 'aria-live': 'polite' });
  const error = h('p', { class: 'field-error', id: uid + '-erreur', role: 'alert', hidden: true });
  const helpEl = help ? h('p', { class: 'field-help', id: uid + '-aide', text: help }) : null;
  input.setAttribute('aria-describedby', [helpEl ? uid + '-aide' : '', uid + '-erreur'].filter(Boolean).join(' '));

  const changed = () => { drawChips(); if (onChange) onChange([...groups]); };
  const add = (name) => {
    const value = String(name || '').trim().replace(/\s+/g, ' ');
    if (!value) return;
    const existing = groups.find((g) => fold(g) === fold(value)) || known.find((g) => fold(g) === fold(value));
    const finalName = existing || value;
    if (!groups.some((g) => fold(g) === fold(finalName))) {
      groups.push(finalName);
      status.textContent = 'Groupe « ' + finalName + ' » ajouté.';
      changed();
    }
    input.value = '';
    close();
  };
  const remove = (name) => {
    groups = groups.filter((g) => g !== name);
    status.textContent = 'Groupe « ' + name + ' » retiré.';
    changed();
    input.focus();
  };

  function drawChips() {
    chips.replaceChildren(...groups.map((g) => h('li', { class: 'grp-chip' },
      h('span', { text: g }),
      disabled ? null : h('button', { type: 'button', class: 'grp-remove', 'aria-label': 'Retirer le groupe ' + g, title: 'Retirer', onclick: () => remove(g) }, icon('close')))));
    chips.hidden = groups.length === 0;
  }

  function open() {
    const q = fold(input.value.trim());
    const matches = known.filter((g) => !groups.some((x) => fold(x) === fold(g)) && (!q || fold(g).includes(q))).slice(0, 30);
    options = matches.map((g) => ({ value: g, label: g, create: false }));
    const typed = input.value.trim();
    if (typed && !known.some((g) => fold(g) === fold(typed)) && !groups.some((g) => fold(g) === fold(typed))) {
      options.push({ value: typed, label: 'Créer le groupe « ' + typed + ' »', create: true });
    }
    active = options.length ? 0 : -1;
    list.replaceChildren(...options.map((o, i) => h('li', {
      role: 'option', id: uid + '-opt-' + i, class: 'grp-option' + (o.create ? ' create' : ''), 'aria-selected': String(i === active),
      onmousedown: (e) => { e.preventDefault(); add(o.value); },
    }, o.create ? icon('plus') : null, h('span', { text: o.label }))));
    if (!options.length && input.value.trim() === '' && known.length === 0) list.replaceChildren(h('li', { class: 'grp-empty', text: 'Tapez le nom d\'un nouveau groupe.' }));
    list.hidden = list.children.length === 0;
    input.setAttribute('aria-expanded', String(!list.hidden));
    highlight();
  }

  function close() {
    list.hidden = true;
    active = -1;
    input.setAttribute('aria-expanded', 'false');
    input.removeAttribute('aria-activedescendant');
  }

  function highlight() {
    [...list.querySelectorAll('[role="option"]')].forEach((el, i) => el.setAttribute('aria-selected', String(i === active)));
    if (active >= 0) {
      input.setAttribute('aria-activedescendant', uid + '-opt-' + active);
      const el = document.getElementById(uid + '-opt-' + active);
      if (el) el.scrollIntoView({ block: 'nearest' });
    } else input.removeAttribute('aria-activedescendant');
  }

  input.addEventListener('input', open);
  input.addEventListener('focus', open);
  input.addEventListener('blur', () => setTimeout(close, 120));
  input.addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); if (list.hidden) open(); else if (options.length) { active = (active + 1) % options.length; highlight(); } }
    else if (e.key === 'ArrowUp') { e.preventDefault(); if (options.length) { active = (active - 1 + options.length) % options.length; highlight(); } }
    else if (e.key === 'Enter') {
      e.preventDefault();
      if (!list.hidden && active >= 0 && options[active]) add(options[active].value);
      else add(input.value);
    } else if (e.key === 'Escape') { if (!list.hidden) { e.preventDefault(); e.stopPropagation(); close(); } }
    else if (e.key === 'Backspace' && input.value === '' && groups.length) { remove(groups[groups.length - 1]); }
    else if (e.key === ',' || e.key === ';') { e.preventDefault(); add(input.value); }
  });

  const root = h('div', { class: 'field grp-field' },
    h('label', { for: uid, text: label }),
    h('div', { class: 'grp-box' + (disabled ? ' disabled' : '') }, chips, input, list),
    helpEl, error, status);
  drawChips();
  Object.defineProperty(root, 'value', { get: () => [...groups] });
  root.setError = (message) => {
    error.textContent = message || '';
    error.hidden = !message;
    if (message) input.setAttribute('aria-invalid', 'true'); else input.removeAttribute('aria-invalid');
  };
  root.focusInput = () => input.focus();
  return root;
}
