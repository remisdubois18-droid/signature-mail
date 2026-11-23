// Chantier R1 « Signatures et bannières » : formulations partagées par le catalogue et l'éditeur — utilisation réelle
// d'une signature ou d'une bannière, état d'envoi aux PC, schémas « avant / après » des trois façons d'agir, menu
// déroulant. Mots de la refonte (docs/chantiers/REFONTE.md) : jamais « modèle », « affectation » ni « publication ».
import { h, badge, contextLink, state, routeHref, isoToday } from './core.js';
import { dayTextAuto, addDays, plural, periodText, removesImages } from './ui-commun.js';

// ---------- nature d'une signature ----------

export const isAddition = (t) => Boolean(t) && t.placement === 'AppendToPersonal';

// Bannière qui ne fait que retirer des images (aucun bloc ; une ou plusieurs images précises, ou toutes).
export function isRemovalOnly(t) {
  const blocks = typeof t.blocks === 'number' ? t.blocks : (t.blocks || []).length;
  return isAddition(t) && blocks === 0 && removesImages(t);
}

// Assistant qui ouvre une bannière : « Retirer ou remplacer une image » dès qu'elle retire des images.
export const wizardOf = (t) => (isAddition(t) && removesImages(t) ? 'image' : 'banniere');

// Règle d'ajout (bannière préparée avec l'assistant) qui utilise cette bannière, s'il y en a une.
export function additionRuleOf(templateId) {
  return (state.rules || []).find((r) => r.layer === 'Addition' && r.templateId === templateId) || null;
}

// Adresse de l'assistant d'une bannière préparée avec ses destinataires (« Ajouter une bannière » ou « Retirer ou
// remplacer une image »), null si la bannière n'appartient à aucune règle d'ajout.
export function wizardHref(t) {
  const rule = additionRuleOf(t.id);
  if (!rule) return null;
  return '#/' + wizardOf(t) + '/' + encodeURIComponent(rule.id);
}

// Où ouvrir une carte du catalogue : l'assistant pour une bannière qui a ses destinataires, sinon l'éditeur.
export function openHref(t) {
  return wizardHref(t) || '#/templates/' + encodeURIComponent(t.id);
}

export const peopleHref = (templateId) => '#/result/template:' + encodeURIComponent(templateId);
// Choisir les destinataires : une signature de l'organisation → formulaire « qui reçoit » ; une bannière (ajout sous la
// signature de chacun) → l'assistant bannière (ou image), qui crée la règle d'ajout.
export const recipientsHref = (templateId) => {
  const t = state.templates.find((x) => x.id === templateId);
  if (t && t.placement === 'AppendToPersonal') {
    return routeHref(wizardOf(t), null, { modele: templateId });
  }
  return routeHref('rules', null, { nouvelle: 1, modele: templateId });
};
export const ruleHref = (ruleId) => routeHref('rules', null, { regle: ruleId });

// ---------- état d'envoi ----------

// Règles enregistrées (state.rules, brouillons compris) qui utilisent cette signature ou cette bannière.
export function rulesUsing(templateId) {
  return (state.rules || []).filter((r) => r.templateId === templateId && (r.action || 'ApplyTemplate') === 'ApplyTemplate');
}

// Pastille d'une carte : seulement s'il y a quelque chose à envoyer (signature ou destinataires modifiés depuis le
// dernier envoi aux PC), ou si elle n'est utilisée que par des brouillons. « Envoyée » est l'état normal : rien.
export function pendingBadge(templateState, templateId) {
  const rules = rulesUsing(templateId);
  const live = rules.filter((r) => !r.draft && state.ruleStates[r.id] !== 'draft');
  if (live.length) {
    const ruleChanged = live.some((r) => ['new', 'changed'].includes(state.ruleStates[r.id]));
    if (templateState === 'new' || templateState === 'modified' || ruleChanged) {
      return badgeWithHint('Prête à envoyer', 'warning', templateState === 'modified' ? 'Modifiée depuis le dernier envoi aux PC : partira au prochain envoi.' : 'Enregistrée : partira au prochain envoi aux PC.');
    }
    return null;
  }
  if (rules.length) return badgeWithHint('Brouillon', 'neutral', 'Ses destinataires sont gardés pour plus tard : rien n\'est envoyé aux PC.');
  return null;
}

function badgeWithHint(text, kind, hint) {
  const pill = badge(text, kind);
  pill.title = hint;
  return pill;
}

// État dans l'éditeur, par rapport au dernier envoi aux PC.
export function editorBadge(templateState) {
  switch (templateState) {
    case 'published': return badgeWithHint('Envoyée aux PC', 'ok', 'Identique à ce que les PC ont reçu au dernier envoi.');
    case 'modified': return badgeWithHint('Modifiée, pas encore envoyée', 'warning', 'Partira au prochain envoi aux PC.');
    case 'new': return badgeWithHint('Pas encore envoyée', 'neutral', 'Les PC ne l\'ont jamais reçue.');
    case 'draft': return badgeWithHint('Pas encore enregistrée', 'warning', 'Elle sera créée à votre premier « Enregistrer » ; vous choisirez ensuite qui la reçoit.');
    default: return null;
  }
}

// ---------- utilisation réelle ----------

// Prochain changement du nombre de personnes (campagne qui commence ou se termine).
const nextChange = (usage) => (usage.upcoming || []).find((u) => u.persons !== usage.persons) || null;

// Campagne programmée : « à partir du 1er décembre », ou « du 1er au 31 décembre inclus » si elle se termine ensuite.
function scheduled(usage, next) {
  const list = usage.upcoming || [];
  const after = list[list.indexOf(next) + 1];
  return after && after.persons === 0 ? periodText(next.date, addDays(after.date, -1)) : 'à partir du ' + dayTextAuto(next.date);
}

// Personnes visées dont la règle n'est pas encore partie aux PC : « Prévue pour », sinon « Reçue par ».
function notSentYet(usage) {
  const rules = (usage.rules || []).filter((r) => r.persons > 0);
  return rules.length > 0 && rules.every((r) => ['new', 'changed'].includes(state.ruleStates[r.id]));
}

// Ligne d'utilisation (nœuds) : « Reçue par 79 personnes jusqu'au 31 décembre inclus », « Programmée à partir du
// 1er décembre pour 248 personnes », « Pas encore utilisée ». Le nombre ouvre « Signature de chacun » filtré.
export function usageLine(usage, templateId, { assignLink = true } = {}) {
  const href = peopleHref(templateId);
  const count = (n, text) => contextLink({ href, className: 'tpl-count-link', text: text || plural(n, 'personne', 'personnes'), attrs: { 'data-count': String(n) }, label: 'Signatures et bannières' });
  const rules = usage.rules || [];
  const next = nextChange(usage);
  const when = next ? dayTextAuto(next.date) : '';
  if (usage.persons > 0) {
    const parts = [h('span', { text: notSentYet(usage) ? 'Prévue pour ' : 'Reçue par ' }), count(usage.persons)];
    if (next && next.persons === 0) parts.push(h('span', { text: ' jusqu\'au ' + dayTextAuto(addDays(next.date, -1)) + ' inclus' }));
    else if (next) parts.push(h('span', { class: 'muted', text: ' · ' + next.persons + ' à partir du ' + when }));
    return parts;
  }
  if (next && next.persons > 0) return [h('span', { text: 'Programmée ' + scheduled(usage, next) + ' pour ' }), count(next.persons)];
  const all = rulesUsing(templateId);
  if (!rules.length && !all.length) {
    return assignLink
      ? [h('span', { class: 'muted', text: 'Pas encore utilisée · ' }), contextLink({ href: recipientsHref(templateId), className: 'tpl-assign-link', text: 'Choisir les destinataires', label: 'Signatures et bannières' })]
      : [h('span', { class: 'muted', text: 'Pas encore utilisée' })];
  }
  if (all.length && all.every((r) => r.draft)) return [h('span', { class: 'muted', text: 'Destinataires en brouillon : rien n\'est envoyé' })];
  if (all.length && all.every((r) => r.enabled === false || r.draft)) return [h('span', { class: 'muted', text: 'Arrêtée : personne ne la reçoit' })];
  const ended = all.filter((r) => !r.draft && r.validUntil);
  if (ended.length && ended.length === all.filter((r) => !r.draft).length && ended.every((r) => r.validUntil < (usage.today || isoToday()))) {
    const last = ended.map((r) => r.validUntil).sort().pop();
    return [h('span', { class: 'muted', text: 'Terminée le ' + dayTextAuto(last) })];
  }
  return [h('span', { class: 'muted', text: 'Personne ne la reçoit aujourd\'hui' })];
}

// Phrase courte de l'utilisation (titre de l'éditeur, texte seul).
export function usageHeadline(usage) {
  const next = nextChange(usage);
  if (usage.persons > 0) {
    const head = (notSentYet(usage) ? 'Prévue pour ' : 'Reçue par ') + plural(usage.persons, 'personne', 'personnes');
    if (next && next.persons === 0) return head + ' jusqu\'au ' + dayTextAuto(addDays(next.date, -1)) + ' inclus';
    return head + (next ? ' · ' + next.persons + ' à partir du ' + dayTextAuto(next.date) : '');
  }
  if (next && next.persons > 0) return 'Programmée ' + scheduled(usage, next) + ' pour ' + plural(next.persons, 'personne', 'personnes');
  const all = rulesUsing(usage.id);
  if (all.length && all.every((r) => r.draft)) return 'Destinataires en brouillon : rien n\'est envoyé';
  if (all.length && all.every((r) => r.enabled === false || r.draft)) return 'Arrêtée : personne ne la reçoit';
  return 'Personne ne la reçoit aujourd\'hui';
}

// Ce que deviennent les modifications d'une signature utilisée (éditeur, avant et après « Enregistrer »).
export function impactSentence(usage) {
  if (!usage) return '';
  const next = (usage.upcoming || []).find((u) => u.persons > usage.persons);
  const who = (n) => plural(n, 'personne', 'personnes');
  if (usage.persons > 0 && next) return 'Vos modifications enregistrées partiront au prochain envoi aux PC : elles concernent ' + who(usage.persons) + ' aujourd\'hui, puis ' + next.persons + ' à partir du ' + dayTextAuto(next.date) + '.';
  if (usage.persons > 0) return 'Vos modifications enregistrées partiront au prochain envoi aux PC : elles concernent ' + who(usage.persons) + '.';
  if (next) return 'Personne ne la reçoit aujourd\'hui ; ' + plural(next.persons, 'personne la recevra', 'personnes la recevront') + ' à partir du ' + dayTextAuto(next.date) + '.';
  return '';
}

// ---------- schémas « avant / après » ----------
// Trois façons d'agir sur les signatures, dessinées sans image : la signature personnelle (traits gris), la signature
// de l'organisation (logo et traits colorés), une bannière (bandeau), une image recherchée (ancien logo).
// kind : 'organisation' | 'ajout' | 'image'. Décoratif : le texte qui l'accompagne dit la même chose.

const lines = (className, n = 3) => h('span', { class: 'ba-lines ' + className }, Array.from({ length: n }, (_, i) => h('span', { class: 'ba-line' + (i === 0 ? ' ba-strong' : '') })));
const personal = (extra = []) => h('span', { class: 'ba-sig ba-personal' }, lines('ba-grey'), ...extra);
const organisation = () => h('span', { class: 'ba-sig ba-org' }, h('span', { class: 'ba-logo' }), lines('ba-blue'));
const bannerBar = () => h('span', { class: 'ba-banner' });
const oldLogo = (crossed = false) => h('span', { class: 'ba-old-logo' + (crossed ? ' ba-crossed' : '') });
const newLogo = () => h('span', { class: 'ba-new-logo' });

export function beforeAfter(kind, { compact = false } = {}) {
  let before;
  let after;
  if (kind === 'organisation') {
    before = personal();
    after = organisation();
  } else if (kind === 'image') {
    before = personal([oldLogo()]);
    after = personal([newLogo()]);
  } else {
    before = personal();
    after = h('span', { class: 'ba-stack' }, personal(), bannerBar());
  }
  return h('span', { class: 'ba' + (compact ? ' ba-compact' : ''), 'aria-hidden': 'true', 'data-kind': kind },
    h('span', { class: 'ba-side' }, h('span', { class: 'ba-caption', text: 'Avant' }), before),
    h('span', { class: 'ba-arrow', text: '→' }),
    h('span', { class: 'ba-side' }, h('span', { class: 'ba-caption', text: 'Après' }), after));
}

// ---------- menu déroulant ----------

// Menu : bouton de menu, flèches haut/bas, Origine/Fin, Échap (rend le focus au bouton), Tab ou clic à côté pour fermer.
// items : [{ label, onSelect, kind, attrs, children }] ; { separator: true } trace un trait ; null ignoré.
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
