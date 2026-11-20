// Menu « ⋯ » des écrans de l'annuaire (chantier « Simple d'abord ») : les actions secondaires (importer, Active
// Directory, exporter ; désactiver, supprimer) sont rangées derrière un seul bouton.
// Motif « bouton de menu » : Entrée, Espace ou flèche bas ouvrent sur la première action, flèche haut sur la dernière ;
// flèches, Début et Fin pour parcourir ; Échap ou Tab ferment ; un clic en dehors ferme.
import { h } from './core.js';

let counter = 0;

/**
 * @param {{ label: string, text?: string, id?: string,
 *           items: Array<{ label: string, id?: string, href?: string, onSelect?: () => void, danger?: boolean }> }} options
 *   label : nom accessible du bouton (« Plus d'actions pour Camille Martin ») ; text : texte visible à côté de « ⋯ ».
 *   Une action avec href est un lien (navigation) ; sinon onSelect est appelé après la fermeture du menu.
 */
export function moreMenu({ label, text = 'Plus', id, items }) {
  const menuId = (id || 'dir-menu-' + (++counter)) + '-liste';
  const trigger = h('button', {
    type: 'button', class: 'dir-menu-button', id, 'aria-haspopup': 'menu', 'aria-expanded': 'false', 'aria-controls': menuId,
    'aria-label': label, title: label,
  }, h('span', { class: 'dir-menu-dots', 'aria-hidden': 'true', text: '⋯' }), text ? h('span', { text }) : null);
  const entries = items.map((item) => {
    const props = {
      role: 'menuitem', tabindex: '-1', id: item.id, class: 'dir-menu-item' + (item.danger ? ' danger' : ''), text: item.label,
    };
    if (item.href) return h('a', { ...props, href: item.href, onclick: () => close(false) });
    return h('button', { ...props, type: 'button', onclick: () => { close(false); item.onSelect(); } });
  });
  const menu = h('div', { class: 'dir-menu-list', role: 'menu', id: menuId, 'aria-label': label, hidden: true }, entries);
  const wrap = h('div', { class: 'dir-menu' }, trigger, menu);

  const outside = (e) => { if (!wrap.contains(e.target)) close(false); };
  function open(focusLast = false) {
    menu.hidden = false;
    trigger.setAttribute('aria-expanded', 'true');
    (focusLast ? entries[entries.length - 1] : entries[0]).focus();
    document.addEventListener('mousedown', outside);
  }
  function close(restore = true) {
    if (menu.hidden) return;
    menu.hidden = true;
    trigger.setAttribute('aria-expanded', 'false');
    document.removeEventListener('mousedown', outside);
    if (restore) trigger.focus();
  }

  trigger.addEventListener('click', () => { if (menu.hidden) open(); else close(); });
  trigger.addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); open(); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); open(true); }
  });
  menu.addEventListener('keydown', (e) => {
    const i = entries.indexOf(document.activeElement);
    const move = (to) => { e.preventDefault(); entries[(to + entries.length) % entries.length].focus(); };
    if (e.key === 'ArrowDown') move(i + 1);
    else if (e.key === 'ArrowUp') move(i - 1);
    else if (e.key === 'Home') move(0);
    else if (e.key === 'End') move(entries.length - 1);
    else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); close(); }
    else if (e.key === 'Tab') close(false);
  });
  return wrap;
}
