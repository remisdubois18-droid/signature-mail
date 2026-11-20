// Chantier B (modèles) : formulations partagées par le catalogue et l'éditeur — utilisation réelle d'un modèle,
// état de publication, phrase décrivant une affectation, menu déroulant. Texte simple, sans jargon.
import { h, badge, contextLink } from './core.js';

const MONTHS = ['janvier', 'février', 'mars', 'avril', 'mai', 'juin', 'juillet', 'août', 'septembre', 'octobre', 'novembre', 'décembre'];

const plural = (n, one, many) => n + ' ' + (n > 1 ? many : one);

// « 1er mars », « 15 mars », « 2 janvier 2028 » (année seulement si ce n'est pas l'année de référence).
export function frenchDay(iso, referenceIso) {
  if (!iso) return '';
  const [y, m, d] = String(iso).slice(0, 10).split('-').map(Number);
  const year = referenceIso ? Number(String(referenceIso).slice(0, 4)) : new Date().getFullYear();
  return (d === 1 ? '1er' : String(d)) + ' ' + MONTHS[m - 1] + (y !== year ? ' ' + y : '');
}

// Période d'une affectation : « du 1er au 15 mars inclus », « à partir du 1er mars », « jusqu'au 15 mars inclus ».
export function periodText(from, until, today) {
  if (from && until) {
    const sameMonth = from.slice(0, 7) === until.slice(0, 7);
    const start = sameMonth ? (Number(from.slice(8, 10)) === 1 ? '1er' : String(Number(from.slice(8, 10)))) : frenchDay(from, today);
    return 'du ' + start + ' au ' + frenchDay(until, today) + ' inclus';
  }
  if (from) return 'à partir du ' + frenchDay(from, today);
  if (until) return 'jusqu\'au ' + frenchDay(until, today) + ' inclus';
  return '';
}

// État d'un modèle par rapport à la dernière publication.
export function stateBadge(state, publishedVersion) {
  switch (state) {
    case 'published': return badge('Publié' + (publishedVersion ? ' (version ' + publishedVersion + ')' : ''), 'ok');
    case 'modified': return badge('Modifié, pas encore publié', 'warning');
    case 'new': return badge('Jamais publié', 'neutral');
    case 'draft': return badge('Pas encore enregistré', 'warning');
    default: return null;
  }
}

// État à signaler sur une carte du catalogue : seulement s'il y a quelque chose à publier (modèle affecté, jamais publié
// ou modifié depuis la publication). « Publié » est l'état normal : rien n'est affiché.
export function pendingBadge(state, used) {
  if (!used || (state !== 'modified' && state !== 'new')) return null;
  return stateBadge(state);
}

// Ligne d'utilisation : « Reçu par 248 personnes · 290 à partir du 1er mars », « Personne aujourd'hui · 42 à partir du
// 1er mars », « Affecté à personne ». Le nombre ouvre « Qui reçoit quoi » filtré sur le modèle ; l'infobulle cite les
// affectations (elles sont aussi dans le menu « ⋯ » de la carte et dans l'éditeur).
export function usageLine(usage, templateId) {
  const href = '#/result/template:' + encodeURIComponent(templateId);
  const rules = usage.rules || [];
  if (!rules.length) return [h('span', { class: 'muted', text: 'Affecté à personne' })];
  const title = (rules.length > 1 ? 'Affectations ' : 'Affectation ') + rules.map((r) => '« ' + r.name + ' »').join(', ');
  const next = (usage.upcoming || []).find((u) => u.persons !== usage.persons);
  const parts = [];
  if (usage.persons > 0) {
    parts.push(h('span', { text: 'Reçu par ' }),
      contextLink({ href, className: 'tpl-count-link', title, text: plural(usage.persons, 'personne', 'personnes'), attrs: { 'data-count': String(usage.persons) } }));
  } else {
    parts.push(h('span', { text: 'Personne aujourd\'hui', title }));
  }
  if (next) {
    parts.push(h('span', { class: 'muted', text: ' · ' }));
    const text = (next.persons > 0 ? String(next.persons) : 'plus personne') + ' à partir du ' + frenchDay(next.date, usage.today);
    parts.push(usage.persons === 0 && next.persons > 0 ? contextLink({ href, className: 'tpl-count-link', title, text }) : h('span', { class: 'muted', text }));
  }
  return parts;
}

// Phrase d'une affectation : « Groupe « Conservatoire », du 1er au 15 mars inclus ».
export function ruleSentence(rule, today) {
  const period = rule.isTemporary ? periodText(rule.validFrom, rule.validUntil, today) : '';
  return rule.target + (period ? ', ' + period : '') + (rule.enabled ? '' : ' (désactivée)');
}

// Résumé de l'impact d'une modification d'un modèle utilisé (éditeur, avant enregistrement et publication).
export function impactSentence(usage) {
  if (!usage) return '';
  const next = (usage.upcoming || []).find((u) => u.persons > usage.persons);
  if (usage.persons > 0 && next) return 'Vos modifications enregistrées seront envoyées à ' + plural(usage.persons, 'personne', 'personnes') + ' à la prochaine publication, puis à ' + next.persons + ' à partir du ' + frenchDay(next.date, usage.today) + '.';
  if (usage.persons > 0) return 'Vos modifications enregistrées seront envoyées à ' + plural(usage.persons, 'personne', 'personnes') + ' à la prochaine publication.';
  if (next) return 'Personne ne reçoit ce modèle aujourd\'hui ; ' + plural(next.persons, 'personne le recevra', 'personnes le recevront') + ' à partir du ' + frenchDay(next.date, usage.today) + '.';
  return '';
}

// Menu déroulant : bouton de menu, flèches haut/bas, Origine/Fin, Échap (rend le focus au bouton), Tab ou clic à côté
// pour fermer. items : [{ label, onSelect, kind, attrs, children }] ; { separator: true } trace un trait ; null ignoré.
let menuCounter = 0;
export function popupMenu({ trigger, items, label, className = '' }) {
  const menuId = 'tpl-menu-' + (++menuCounter);
  trigger.setAttribute('aria-haspopup', 'menu');
  trigger.setAttribute('aria-expanded', 'false');
  trigger.setAttribute('aria-controls', menuId);
  const menu = h('div', { class: 'tpl-menu' + (className ? ' ' + className : ''), role: 'menu', id: menuId, hidden: true, 'aria-label': label });
  const wrap = h('div', { class: 'tpl-menu-wrap' }, trigger, menu);
  const outside = (e) => { if (!wrap.contains(e.target)) close(false); };
  function open(focusLast = false) {
    menu.hidden = false;
    trigger.setAttribute('aria-expanded', 'true');
    menu.scrollIntoView({ block: 'nearest' });
    const list = entries();
    (focusLast ? list[list.length - 1] : list[0]).focus({ preventScroll: true });
    document.addEventListener('mousedown', outside);
  }
  function close(restore = true) {
    if (menu.hidden) return;
    menu.hidden = true;
    trigger.setAttribute('aria-expanded', 'false');
    document.removeEventListener('mousedown', outside);
    if (restore) trigger.focus();
  }
  for (const item of items.filter(Boolean)) {
    if (item.separator) { menu.append(h('div', { class: 'tpl-menu-sep', role: 'separator' })); continue; }
    menu.append(h('button', {
      type: 'button', role: 'menuitem', tabindex: '-1', class: 'tpl-menu-item' + (item.kind ? ' ' + item.kind : ''), ...(item.attrs || {}),
      onclick: () => { close(true); item.onSelect(); },
    }, ...(item.children || [h('span', { text: item.label })])));
  }
  const entries = () => [...menu.querySelectorAll('[role="menuitem"]')];
  trigger.addEventListener('click', () => (menu.hidden ? open() : close()));
  trigger.addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); open(); }
    if (e.key === 'ArrowUp') { e.preventDefault(); open(true); }
  });
  menu.addEventListener('keydown', (e) => {
    const list = entries();
    const i = list.indexOf(document.activeElement);
    if (e.key === 'ArrowDown') { e.preventDefault(); list[(i + 1) % list.length].focus(); }
    if (e.key === 'ArrowUp') { e.preventDefault(); list[(i - 1 + list.length) % list.length].focus(); }
    if (e.key === 'Home') { e.preventDefault(); list[0].focus(); }
    if (e.key === 'End') { e.preventDefault(); list[list.length - 1].focus(); }
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); close(); }
    if (e.key === 'Tab') close(false);
  });
  return wrap;
}
