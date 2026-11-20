// Chantier B (modèles) : formulations partagées par le catalogue et l'éditeur — utilisation réelle d'un modèle,
// état de publication, phrase décrivant une affectation. Texte simple, sans jargon (« affectation », « bénéficiaire »).
import { h, badge, contextLink, routeHref } from './core.js';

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

// Ligne d'utilisation : « 248 bénéficiaires aujourd'hui · 290 à partir du 1er mars », ou
// « Aucun bénéficiaire aujourd'hui · 42 à partir du 1er mars ». Le nombre ouvre « Qui reçoit quoi » filtré sur le modèle.
export function usageLine(usage, templateId) {
  const href = '#/result/template:' + encodeURIComponent(templateId);
  const next = (usage.upcoming || []).find((u) => u.persons !== usage.persons);
  const parts = [];
  if (usage.persons > 0) {
    parts.push(contextLink({ href, className: 'tpl-count-link', text: plural(usage.persons, 'bénéficiaire', 'bénéficiaires') + ' aujourd\'hui', attrs: { 'data-count': String(usage.persons) } }));
  } else {
    parts.push(h('span', { text: (usage.rules || []).length ? 'Aucun bénéficiaire aujourd\'hui' : 'Aucune affectation : personne ne reçoit ce modèle' }));
  }
  if (next) {
    parts.push(h('span', { class: 'muted', text: ' · ' }));
    const text = (next.persons > 0 ? String(next.persons) : 'plus aucun') + ' à partir du ' + frenchDay(next.date, usage.today);
    parts.push(usage.persons === 0 && next.persons > 0 ? contextLink({ href, className: 'tpl-count-link', text }) : h('span', { text }));
  }
  return parts;
}

// Phrase d'une affectation : « Groupe « Conservatoire », du 1er au 15 mars inclus ».
export function ruleSentence(rule, today) {
  const period = rule.isTemporary ? periodText(rule.validFrom, rule.validUntil, today) : '';
  return rule.target + (period ? ', ' + period : '') + (rule.enabled ? '' : ' (désactivée)');
}

// « Affectation « Tous les utilisateurs » » ou « 3 affectations : A, B, C » (noms cliquables : formulaire de l'affectation).
export function rulesLine(rules) {
  if (!rules || !rules.length) return [];
  const link = (r) => contextLink({ href: routeHref('rules', null, { regle: r.id }), className: 'tpl-rule-link', text: '« ' + r.name + ' »' });
  if (rules.length === 1) return [h('span', { text: 'Affectation ' }), link(rules[0])];
  const shown = rules.slice(0, 3);
  return [h('span', { text: rules.length + ' affectations : ' }), ...shown.flatMap((r, i) => [i ? h('span', { text: ', ' }) : null, link(r)]),
    rules.length > 3 ? h('span', { text: '…' }) : null].filter(Boolean);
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
