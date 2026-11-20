// Écran « Affectations » : textes lisibles (phrases, périodes, dates en français). Aucune donnée n'est insérée par
// innerHTML : les phrases sont construites en nœuds DOM.
import { h, state, personName, isoToday } from './core.js';

const MONTHS = ['janvier', 'février', 'mars', 'avril', 'mai', 'juin', 'juillet', 'août', 'septembre', 'octobre', 'novembre', 'décembre'];

const parts = (iso) => { const [y, m, d] = String(iso).split('-').map(Number); return { y, m, d }; };
const dayNumber = (d) => (d === 1 ? '1er' : String(d));

// « 1er mars », « 15 mars 2027 » (année affichée si demandée).
export function dayText(iso, withYear = false) {
  const { y, m, d } = parts(iso);
  return dayNumber(d) + ' ' + MONTHS[m - 1] + (withYear ? ' ' + y : '');
}

// Année affichée seulement si elle n'est pas l'année en cours.
export function dayTextAuto(iso) {
  return dayText(iso, parts(iso).y !== new Date().getFullYear());
}

// Jour + n (dates « aaaa-mm-jj », sans fuseau).
export function addDays(iso, n) {
  const { y, m, d } = parts(iso);
  const date = new Date(Date.UTC(y, m - 1, d + n));
  return date.getUTCFullYear() + '-' + String(date.getUTCMonth() + 1).padStart(2, '0') + '-' + String(date.getUTCDate()).padStart(2, '0');
}

// « du 1er au 15 mars inclus », « à partir du 1er mars », « jusqu'au 15 mars inclus », « le 1er mars » ; '' sans période.
export function periodText(from, until) {
  const year = new Date().getFullYear();
  if (from && until) {
    const a = parts(from); const b = parts(until);
    if (from === until) return 'le ' + dayText(from, a.y !== year);
    const showYear = a.y !== year || b.y !== year;
    if (a.y === b.y && a.m === b.m) return 'du ' + dayNumber(a.d) + ' au ' + dayText(until, showYear) + ' inclus';
    return 'du ' + dayText(from, a.y !== b.y) + ' au ' + dayText(until, showYear) + ' inclus';
  }
  if (from) return 'à partir du ' + dayTextAuto(from);
  if (until) return 'jusqu\'au ' + dayTextAuto(until) + ' inclus';
  return '';
}

export function personByKey(value) {
  if (!value) return null;
  const v = String(value).toLowerCase();
  return state.directory.find((p) => p.id === value || String(p.email).toLowerCase() === v || (p.aliases || []).some((a) => String(a).toLowerCase() === v)) || null;
}

export function templateName(id) {
  const t = state.templates.find((x) => x.id === id);
  return t ? t.name : (id || '?');
}

export function ruleLabel(rule) {
  return (rule.name || '').trim() || 'Affectation sans nom';
}

// Sujet de la phrase : « Tout le monde », « Le groupe Conservatoire », « Camille Martin ».
export function subjectText(target) {
  if (!target || target.kind === 'All') return 'Tout le monde';
  if (target.kind === 'Group') return 'Le groupe ' + (target.value || '…');
  const p = personByKey(target.value);
  return p ? personName(p) : (target.value || '…');
}

// Complément pour un nom automatique : « Conservatoire », « tout le monde », « Camille Martin ».
function shortTarget(target) {
  if (!target || target.kind === 'All') return 'tout le monde';
  if (target.kind === 'Group') return target.value || '';
  const p = personByKey(target.value);
  return p ? personName(p) : (target.value || '');
}

export function signatureText(rule) {
  return rule.action === 'NoSignature' ? 'aucune signature' : templateName(rule.templateId);
}

export function autoName(rule) {
  const sig = rule.action === 'NoSignature' ? 'Aucune signature' : (rule.templateId ? templateName(rule.templateId) : 'Signature');
  const who = shortTarget(rule.target);
  return who ? sig + ' — ' + who : sig;
}

// Phrase lisible : « Le groupe Conservatoire reçoit Portes ouvertes du 1er au 15 mars inclus. »
export function sentence(rule, { tag = 'p', className = 'assign-sentence', id } = {}) {
  const period = periodText(rule.validFrom, rule.validUntil);
  const subject = h('strong', { text: subjectText(rule.target) });
  const tail = period ? ' ' + period + '.' : '.';
  if (rule.action === 'NoSignature') {
    return h(tag, { class: className, id }, subject, ' ne reçoit ', h('strong', { text: 'aucune signature' }), tail);
  }
  return h(tag, { class: className, id }, subject, ' reçoit ', h('strong', { text: rule.templateId ? templateName(rule.templateId) : '…' }), tail);
}

// État d'une affectation à une date : 'disabled' | 'permanent' | 'current' | 'upcoming' | 'ended'.
export function stateOf(rule, today = isoToday()) {
  if (rule.enabled === false) return 'disabled';
  if (!rule.validFrom && !rule.validUntil) return 'permanent';
  if (rule.validFrom && rule.validFrom > today) return 'upcoming';
  if (rule.validUntil && rule.validUntil < today) return 'ended';
  return 'current';
}

export const STATE_LABELS = {
  disabled: { text: 'Désactivée', kind: 'neutral' },
  current: { text: 'En cours', kind: 'ok' },
  upcoming: { text: 'À venir', kind: 'info' },
  ended: { text: 'Terminée', kind: 'neutral' },
};

export const plural = (n, one, many) => n + ' ' + (n > 1 ? many : one);

export const KIND_HINT = { SharedMailbox: 'boîte partagée', Service: 'compte technique' };
