// Briques communes de la refonte « agir d'abord » (docs/chantiers/REFONTE.md) : mots de l'interface, phrases lisibles
// pour une règle (signature ou bannière), états, auteurs, choix des destinataires et de la période, aperçu sous un
// exemple de signature personnelle. Aucune donnée insérée par innerHTML : nœuds DOM, et HTML échappé pour les aperçus.
import { h, state, personName, isoToday, icon, previewFrame, momentText, groupsFromDirectory } from './core.js';

// ---------- mots de l'interface ----------

export const WORDS = {
  send: 'Envoyer aux PC',
  sends: 'Envois aux PC',
  signature: 'signature de l\'organisation',
  banner: 'bannière',
  personal: 'signature personnelle',
  people: 'Personnes et services',
  pcs: 'PC équipés',
};

// ---------- dates ----------

const MONTHS = ['janvier', 'février', 'mars', 'avril', 'mai', 'juin', 'juillet', 'août', 'septembre', 'octobre', 'novembre', 'décembre'];
const DAYS = ['dimanche', 'lundi', 'mardi', 'mercredi', 'jeudi', 'vendredi', 'samedi'];
const parts = (iso) => { const [y, m, d] = String(iso).split('-').map(Number); return { y, m, d }; };
const dayNumber = (d) => (d === 1 ? '1er' : String(d));

// « 1er mars », « 15 mars 2027 ».
export function dayText(iso, withYear = false) {
  const { y, m, d } = parts(iso);
  return dayNumber(d) + ' ' + MONTHS[m - 1] + (withYear ? ' ' + y : '');
}

export function dayTextAuto(iso) {
  return dayText(iso, parts(iso).y !== new Date().getFullYear());
}

// « lundi 1er décembre 2026 ».
export function longDayText(iso) {
  const { y, m, d } = parts(iso);
  return DAYS[new Date(Date.UTC(y, m - 1, d)).getUTCDay()] + ' ' + dayText(iso, true);
}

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

// Période complète, sans ambiguïté : « du lundi 1er décembre au mercredi 31 décembre 2026 inclus » ; « sans date de fin ».
export function periodSentence(from, until) {
  if (from && until) return 'du ' + longDayText(from).replace(/ \d{4}$/, parts(from).y !== parts(until).y ? ' ' + parts(from).y : '') + ' au ' + longDayText(until) + ' inclus';
  if (from) return 'à partir du ' + longDayText(from) + ', sans date de fin';
  if (until) return 'dès l\'envoi aux PC et jusqu\'au ' + longDayText(until) + ' inclus';
  return 'dès l\'envoi aux PC, sans date de fin';
}

// ---------- jours de la semaine ----------

// Jours des règles (format du serveur), du lundi au dimanche.
export const WEEKDAYS = [
  { key: 'Monday', name: 'lundi', short: 'Lun' }, { key: 'Tuesday', name: 'mardi', short: 'Mar' }, { key: 'Wednesday', name: 'mercredi', short: 'Mer' },
  { key: 'Thursday', name: 'jeudi', short: 'Jeu' }, { key: 'Friday', name: 'vendredi', short: 'Ven' }, { key: 'Saturday', name: 'samedi', short: 'Sam' },
  { key: 'Sunday', name: 'dimanche', short: 'Dim' },
];

// Jours retenus d'une règle, dans l'ordre de la semaine ; [] = tous les jours.
export function ruleDays(rule) {
  const days = new Set((rule && rule.days) || []);
  const list = WEEKDAYS.filter((d) => days.has(d.key));
  return list.length === 7 ? [] : list;
}

// « le lundi et le mardi », « du lundi au vendredi », « le lundi, le mercredi et le vendredi » ; '' = tous les jours.
export function daysText(days) {
  const list = WEEKDAYS.filter((d) => (days || []).includes(d.key));
  if (!list.length || list.length === 7) return '';
  const index = list.map((d) => WEEKDAYS.indexOf(d));
  const consecutive = index.every((n, i) => i === 0 || n === index[i - 1] + 1);
  if (list.length >= 3 && consecutive) return 'du ' + list[0].name + ' au ' + list[list.length - 1].name;
  const names = list.map((d) => 'le ' + d.name);
  return names.length === 1 ? names[0] : names.slice(0, -1).join(', ') + ' et ' + names[names.length - 1];
}

// Pour quels messages : « pour les messages internes », « pour les messages vers l'extérieur » ; '' = tous les messages.
export function messagesText(rule) {
  const m = rule && rule.messages;
  return m === 'Internal' ? 'pour les messages internes' : m === 'External' ? 'pour les messages vers l\'extérieur' : '';
}

// Tous les messages / messages internes seulement / messages vers l'extérieur seulement. onChange(valeur ou null).
export function messagesPicker({ value, onChange, idPrefix = 'per' }) {
  let current = value === 'Internal' || value === 'External' ? value : null;
  const hint = h('p', { class: 'field-help', id: idPrefix + '-messages-help' });
  const drawHint = () => {
    hint.textContent = current === 'Internal' ? 'Message interne : tous ses destinataires sont dans l\'organisation. S\'il y a au moins un destinataire extérieur, c\'est la signature pour l\'extérieur qui part.'
      : current === 'External' ? 'Dès qu\'un destinataire est extérieur à l\'organisation. Les messages entre collègues reçoivent leur signature habituelle (ou celle prévue pour les messages internes).'
        : 'Même signature pour les collègues et pour l\'extérieur.';
  };
  const radio = (key, label) => h('label', { class: 'uc-choice' + ((current || 'all') === key ? ' selected' : '') },
    h('input', { type: 'radio', name: idPrefix + '-messages', value: key, id: idPrefix + '-messages-' + key.toLowerCase(), checked: (current || 'all') === key, onchange: () => {
      current = key === 'all' ? null : key;
      radios.querySelectorAll('.uc-choice').forEach((c) => c.classList.toggle('selected', c.querySelector('input').checked));
      drawHint();
      if (onChange) onChange(current);
    } }),
    h('span', { text: label }));
  const radios = h('div', { class: 'uc-choice-row', role: 'radiogroup', 'aria-label': 'Pour quels messages ?' },
    radio('all', 'Tous les messages'), radio('Internal', 'Messages internes seulement'), radio('External', 'Messages vers l\'extérieur seulement'));
  drawHint();
  const element = h('div', { class: 'messages-picker' }, radios, hint);
  element.getValue = () => current;
  return element;
}

// Quand : dates et jours ensemble (« du 1er au 14 décembre inclus, le lundi et le mardi ») ; '' = tout le temps.
export function ruleWhenText(rule) {
  return [periodText(rule.validFrom, rule.validUntil), daysText(rule.days)].filter(Boolean).join(', ');
}

// Tous les jours / certains jours seulement (cases Lun … Dim). onChange({ days, valid }) ; days = null pour tous les jours.
export function weekdaysPicker({ days, onChange, idPrefix = 'per' }) {
  let chosen = new Set(ruleDays({ days }).map((d) => d.key));
  let mode = chosen.size ? 'some' : 'all';
  const error = h('p', { class: 'field-error', id: idPrefix + '-days-error', role: 'alert', hidden: true });
  const summary = h('p', { class: 'period-summary', id: idPrefix + '-days-summary', 'aria-live': 'polite' });
  const value = () => (mode === 'all' ? null : WEEKDAYS.filter((d) => chosen.has(d.key)).map((d) => d.key));
  const boxes = h('div', { class: 'day-chips', role: 'group', 'aria-label': 'Jours de la semaine' }, WEEKDAYS.map((d) => {
    const input = h('input', { type: 'checkbox', id: idPrefix + '-day-' + d.key, value: d.key, checked: chosen.has(d.key) });
    input.addEventListener('change', () => { if (input.checked) chosen.add(d.key); else chosen.delete(d.key); update(); });
    return h('label', { class: 'day-chip', for: input.id, title: d.name }, input, h('span', { text: d.short }));
  }));
  const update = () => {
    boxes.hidden = mode === 'all';
    boxes.querySelectorAll('.day-chip').forEach((c) => c.classList.toggle('checked', c.querySelector('input').checked));
    const v = value();
    const empty = mode === 'some' && (!v || !v.length);
    error.hidden = !empty;
    error.textContent = empty ? 'Cochez au moins un jour.' : '';
    summary.textContent = mode === 'all' ? '' : empty ? '' : v.length === 7 ? 'Tous les jours.' : 'Seulement ' + daysText(v) + '. Les autres jours, chacun reçoit sa signature habituelle.';
    summary.hidden = !summary.textContent;
    if (onChange) onChange({ days: v && v.length && v.length < 7 ? v : null, valid: !empty });
  };
  const radio = (key, label) => h('label', { class: 'uc-choice' + (mode === key ? ' selected' : '') },
    h('input', { type: 'radio', name: idPrefix + '-days-mode', value: key, id: idPrefix + '-days-' + key, checked: mode === key, onchange: () => {
      mode = key; radios.querySelectorAll('.uc-choice').forEach((c) => c.classList.toggle('selected', c.querySelector('input').checked)); update();
      if (key === 'some') { const first = boxes.querySelector('input'); if (first) first.focus(); }
    } }),
    h('span', { text: label }));
  const radios = h('div', { class: 'uc-choice-row', role: 'radiogroup', 'aria-label': 'Quels jours ?' }, radio('all', 'Tous les jours'), radio('some', 'Certains jours de la semaine'));
  const element = h('div', { class: 'weekdays-picker' }, radios, boxes, error, summary);
  element.getValue = value;
  update();
  return element;
}

// ---------- noms ----------

export function personByKey(value) {
  if (!value) return null;
  const v = String(value).toLowerCase();
  return state.directory.find((p) => p.id === value || String(p.email).toLowerCase() === v || (p.aliases || []).some((a) => String(a).toLowerCase() === v)) || null;
}

export function templateName(id) {
  const t = state.templates.find((x) => x.id === id);
  return t ? (t.name || t.id) : (id || '?');
}

export function templateOf(id) {
  return state.templates.find((x) => x.id === id) || null;
}

export function isBanner(template) {
  return Boolean(template) && template.placement === 'AppendToPersonal';
}

export function ruleLabel(rule) {
  return (rule.name || '').trim() || (rule.layer === 'Addition' ? 'Bannière sans nom' : 'Choix sans nom');
}

export const plural = (n, one, many) => n + ' ' + (n > 1 ? many : one);

// ---------- destinataires ----------

export function targetsOf(rule) {
  return [rule.target, ...(rule.alsoTargets || [])].filter(Boolean);
}

function targetName(t) {
  if (!t || t.kind === 'All') return 'tout le personnel';
  if (t.kind === 'Group') return t.value || '…';
  const p = personByKey(t.value);
  return p ? personName(p) : (t.value || '…');
}

function joinNames(list) {
  if (list.length <= 1) return list.join('');
  return list.slice(0, -1).join(', ') + ' et ' + list[list.length - 1];
}

// « tout le personnel », « le groupe Ventes », « les groupes Ventes et Direction », « Camille Rousseau »,
// « le groupe Ventes et Camille Rousseau », « 12 personnes choisies ». of : complément introduit par « de »
// (« de tout le personnel », « du groupe Ventes », « des groupes … », « de Camille Rousseau »).
export function audienceText(rule, { exceptions = true, of = false } = {}) {
  const text = audienceBase(rule, exceptions);
  if (!of) return text;
  return text.startsWith('le ') ? 'du ' + text.slice(3) : text.startsWith('les ') ? 'des ' + text.slice(4) : 'de ' + text;
}

function audienceBase(rule, exceptions) {
  const targets = targetsOf(rule);
  let text;
  if (!targets.length || targets.some((t) => t.kind === 'All')) {
    text = 'tout le personnel';
  } else {
    const groups = targets.filter((t) => t.kind === 'Group').map(targetName);
    const people = targets.filter((t) => t.kind === 'User').map(targetName);
    const pieces = [];
    if (groups.length) pieces.push((groups.length > 1 ? 'les groupes ' : 'le groupe ') + joinNames(groups));
    if (people.length > 3) pieces.push(people.length + ' personnes choisies');
    else if (people.length) pieces.push(joinNames(people));
    text = joinNames(pieces);
  }
  const excluded = (rule.exclusions || []).map(targetName);
  if (exceptions && excluded.length) text += ', sauf ' + (excluded.length > 3 ? excluded.length + ' exceptions' : joinNames(excluded));
  return text;
}

const capital = (t) => t.charAt(0).toUpperCase() + t.slice(1);

// Phrase lisible d'une règle (nœud) :
// « La bannière « Noël » est ajoutée sous la signature de tout le personnel du 1er au 31 décembre inclus. »
// « Le groupe Conservatoire reçoit la signature « Portes ouvertes » du 1er au 15 mars inclus. »
// « Tout le personnel garde sa propre signature. »  « Le groupe Comptes techniques ne reçoit aucune signature. »
// « Camille Rousseau reçoit la signature « Pôle Culture » le lundi et le mardi. »
// « Tout le personnel reçoit la signature « Courte » pour les messages internes. »
export function ruleSentence(rule, { tag = 'p', className = 'rule-sentence', id } = {}) {
  const period = [ruleWhenText(rule), messagesText(rule)].filter(Boolean).join(', ');
  // « …, sauf Conservatoire — Accueil, reçoit… » : l'exception est encadrée de virgules.
  const except = (rule.exclusions || []).length > 0;
  const tail = period ? (except && rule.layer === 'Addition' ? ', ' : ' ') + period + '.' : '.';
  const who = audienceText(rule) + (except && rule.layer !== 'Addition' ? ',' : '');
  if (rule.layer === 'Addition') {
    const t = templateOf(rule.templateId);
    const blocks = t ? (typeof t.blocks === 'number' ? t.blocks : (t.blocks || []).length) : 0;
    if (removesImages(t)) {
      const count = (t.removeImages || []).length;
      const what = t.removeAllImages ? 'toutes les images' : count > 1 ? count + ' anciennes images' : 'l\'ancienne image';
      return h(tag, { class: className, id }, h('strong', { text: '« ' + templateName(rule.templateId) + ' »' }), ' retire ' + what + ' de la signature personnelle ', h('strong', { text: audienceText(rule, { of: true }) }),
        blocks ? (except ? ', et ajoute la nouvelle image dessous' : ' et ajoute la nouvelle image dessous') : null, tail);
    }
    return h(tag, { class: className, id }, 'La bannière ', h('strong', { text: '« ' + templateName(rule.templateId) + ' »' }), ' est ajoutée sous la signature ', h('strong', { text: audienceText(rule, { of: true }) }), tail);
  }
  const subject = h('strong', { text: capital(who) });
  // Accord : « Les groupes Ventes et Direction reçoivent… », « Le groupe Ventes et Camille Rousseau gardent… ».
  const many = targetsOf(rule).filter((t) => t.kind !== 'All' && t.value).length > 1;
  if (rule.action === 'NoSignature') return h(tag, { class: className, id }, subject, many ? ' ne reçoivent aucune signature' : ' ne reçoit aucune signature', tail);
  if (rule.action === 'KeepPersonal') return h(tag, { class: className, id }, subject, many ? ' gardent leur propre signature (écrite dans Outlook)' : ' garde sa propre signature (écrite dans Outlook)', tail);
  return h(tag, { class: className, id }, subject, many ? ' reçoivent la signature ' : ' reçoit la signature ', h('strong', { text: '« ' + (rule.templateId ? templateName(rule.templateId) : '…') + ' »' }), tail);
}

// ---------- états ----------

// État lisible d'une règle : brouillon, prête (pas encore envoyée), programmée, active, terminée, arrêtée.
// sent : état serveur (« draft », « new », « changed », « sent ») de GET /api/rules (states).
export function ruleState(rule, sent, today = isoToday()) {
  if (rule.draft || sent === 'draft') return 'brouillon';
  if (rule.enabled === false) return sent === 'sent' ? 'arretee' : 'prete';
  if (sent === 'new' || sent === 'changed') return 'prete';
  if (rule.validUntil && rule.validUntil < today) return 'terminee';
  if (rule.validFrom && rule.validFrom > today) return 'programmee';
  return 'active';
}

export const STATES = {
  brouillon: { text: 'Brouillon', kind: 'neutral', hint: 'Gardé pour plus tard : rien n\'est envoyé aux PC.' },
  prete: { text: 'Prête à envoyer', kind: 'warning', hint: 'Enregistrée : partira au prochain envoi aux PC.' },
  programmee: { text: 'Programmée', kind: 'info', hint: 'Envoyée aux PC : commencera à la date prévue.' },
  active: { text: 'Active', kind: 'ok', hint: 'Envoyée aux PC et en place.' },
  terminee: { text: 'Terminée', kind: 'neutral', hint: 'Sa période est passée.' },
  arretee: { text: 'Arrêtée', kind: 'neutral', hint: 'Arrêtée : n\'est plus appliquée.' },
};

export function stateBadge(key) {
  const s = STATES[key] || { text: key, kind: 'neutral' };
  return h('span', { class: 'pill ' + s.kind, title: s.hint, text: s.text });
}

// « préparé par Bruno Martin aujourd'hui à 10 h 12 » ; « modifié aujourd'hui à 10 h 12 » (mode poste ou soi-même).
export function stampText(stamp, { currentUserId, verb = 'préparé' } = {}) {
  if (!stamp || !stamp.atUtc) return '';
  const by = stamp.by && stamp.byId !== currentUserId ? ' par ' + stamp.by : stamp.by && currentUserId ? ' par vous' : '';
  return verb + by + ' ' + momentText(stamp.atUtc);
}

// ---------- choix des destinataires ----------

// Tout le personnel / un ou plusieurs groupes / des personnes précises, puis exceptions facultatives.
// value : { target, alsoTargets, exclusions } (format des règles). onChange(value) à chaque modification.
export function audiencePicker({ value, onChange, idPrefix = 'aud' }) {
  let current = clone(value || { target: { kind: 'All' }, alsoTargets: null, exclusions: [] });
  const targets = targetsOf(current);
  let mode = !targets.length || targets.some((t) => t.kind === 'All') ? 'all' : targets.every((t) => t.kind === 'Group') ? 'groups' : 'people';
  let chosen = mode === 'all' ? [] : targets.filter((t) => t.value).map((t) => ({ kind: t.kind, value: t.value }));
  let excluded = (current.exclusions || []).map((t) => ({ kind: t.kind, value: t.value }));

  const emit = () => {
    const list = mode === 'all' ? [] : chosen.filter((t) => (mode === 'groups' ? t.kind === 'Group' : true));
    current = {
      target: mode === 'all' || !list.length ? { kind: mode === 'all' ? 'All' : (mode === 'groups' ? 'Group' : 'User'), value: null } : list[0],
      alsoTargets: list.length > 1 ? list.slice(1) : null,
      exclusions: excluded,
    };
    if (onChange) onChange(current);
  };

  const radios = h('div', { class: 'uc-choice-row', role: 'radiogroup', 'aria-label': 'Qui la reçoit ?' });
  const options = [['all', 'Tout le personnel'], ['groups', 'Un ou plusieurs groupes'], ['people', 'Des personnes précises']];
  const chooserBox = h('div', { class: 'audience-chooser' });
  const exceptionsBox = h('div', { class: 'audience-exceptions' });

  const drawRadios = () => radios.replaceChildren(...options.map(([key, label]) => h('label', { class: 'uc-choice' + (mode === key ? ' selected' : '') },
    h('input', { type: 'radio', name: idPrefix + '-mode', value: key, id: idPrefix + '-' + key, checked: mode === key, onchange: () => { mode = key; if (key !== 'people') chosen = chosen.filter((t) => t.kind === 'Group'); drawAll(); emit(); } }),
    h('span', { text: label }))));

  const chips = (list, onRemove, label) => h('ul', { class: 'uc-chips', 'aria-label': label }, list.map((t, i) => h('li', { class: 'uc-chip' },
    h('span', { text: t.kind === 'Group' ? 'Groupe ' + t.value : targetName(t) }),
    h('button', { type: 'button', class: 'uc-chip-remove', 'aria-label': 'Retirer ' + (t.kind === 'Group' ? 'le groupe ' + t.value : targetName(t)), onclick: () => onRemove(i) }, icon('close')))));

  const drawChooser = () => {
    if (mode === 'all') { chooserBox.replaceChildren(); return; }
    const picker = searchPicker({
      id: idPrefix + '-search',
      placeholder: mode === 'groups' ? 'Ajouter un groupe…' : 'Ajouter une personne (nom, adresse, service)…',
      kinds: mode === 'groups' ? ['Group'] : ['User', 'Group'],
      exclude: chosen,
      onPick: (t) => { chosen.push(t); drawChooser(); emit(); },
    });
    chooserBox.replaceChildren(picker, chosen.length ? chips(chosen, (i) => { chosen.splice(i, 1); drawChooser(); emit(); }, 'Destinataires choisis') : h('p', { class: 'muted small-text', text: mode === 'groups' ? 'Aucun groupe choisi.' : 'Aucune personne choisie.' }));
  };

  const drawExceptions = () => {
    const open = excluded.length > 0;
    const picker = searchPicker({
      id: idPrefix + '-except', placeholder: 'Exclure une personne ou un groupe…', kinds: ['User', 'Group'], exclude: excluded,
      onPick: (t) => { excluded.push(t); drawExceptions(); emit(); },
    });
    exceptionsBox.replaceChildren(h('details', { class: 'fold', open: open || undefined, id: idPrefix + '-exceptions' },
      h('summary', { text: excluded.length ? 'Exceptions (' + excluded.length + ')' : 'Ajouter des exceptions' }),
      picker, excluded.length ? chips(excluded, (i) => { excluded.splice(i, 1); drawExceptions(); emit(); }, 'Exceptions') : null));
  };

  const drawAll = () => { drawRadios(); drawChooser(); drawExceptions(); };
  drawAll();
  const element = h('div', { class: 'audience-picker' }, radios, chooserBox, exceptionsBox);
  element.getValue = () => current;
  return element;
}

// Recherche dans l'annuaire (personnes et groupes) avec liste de suggestions au clavier.
export function searchPicker({ id, placeholder, kinds = ['User', 'Group'], exclude = [], onPick, limit = 8 }) {
  const input = h('input', { type: 'search', id, placeholder, autocomplete: 'off', role: 'combobox', 'aria-expanded': 'false', 'aria-autocomplete': 'list', 'aria-controls': id + '-list' });
  const list = h('ul', { class: 'uc-suggestions', id: id + '-list', role: 'listbox', hidden: true });
  let items = [];
  let active = -1;
  const fold = (t) => String(t || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
  const taken = (t) => exclude.some((e) => e.kind === t.kind && String(e.value).toLowerCase() === String(t.value).toLowerCase());
  const close = () => { list.hidden = true; input.setAttribute('aria-expanded', 'false'); active = -1; };
  const pick = (item) => { if (!item) return; onPick({ kind: item.kind, value: item.value }); input.value = ''; close(); input.focus(); };
  const draw = () => {
    const q = fold(input.value.trim());
    if (!q) { close(); return; }
    const groups = kinds.includes('Group') ? groupsFromDirectory().filter((g) => fold(g).includes(q)).map((g) => ({ kind: 'Group', value: g, label: 'Groupe ' + g, sub: state.directory.filter((p) => (p.groups || []).includes(g)).length + ' personnes' })) : [];
    const people = kinds.includes('User') ? state.directory.filter((p) => fold(personName(p) + ' ' + p.email + ' ' + ((p.fields || {}).department || '')).includes(q))
      .map((p) => ({ kind: 'User', value: p.email, label: personName(p), sub: p.email + ((p.fields || {}).department ? ' · ' + p.fields.department : '') })) : [];
    items = [...groups, ...people].filter((t) => !taken(t)).slice(0, limit);
    active = items.length ? 0 : -1;
    list.replaceChildren(...(items.length ? items.map((it, i) => h('li', {
      role: 'option', id: id + '-opt-' + i, class: i === active ? 'active' : undefined, 'aria-selected': String(i === active),
      onmousedown: (e) => { e.preventDefault(); pick(it); },
    }, h('strong', { text: it.label }), h('span', { class: 'muted small-text', text: it.sub }))) : [h('li', { class: 'muted', text: 'Aucun résultat.' })]));
    list.hidden = false;
    input.setAttribute('aria-expanded', 'true');
    input.setAttribute('aria-activedescendant', active >= 0 ? id + '-opt-' + active : '');
  };
  const move = (delta) => {
    if (!items.length) return;
    active = (active + delta + items.length) % items.length;
    [...list.children].forEach((li, i) => { li.classList.toggle('active', i === active); li.setAttribute('aria-selected', String(i === active)); });
    input.setAttribute('aria-activedescendant', id + '-opt-' + active);
  };
  input.addEventListener('input', draw);
  input.addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); if (list.hidden) draw(); else move(1); } else if (e.key === 'ArrowUp') { e.preventDefault(); move(-1); } else if (e.key === 'Enter') { if (!list.hidden && active >= 0) { e.preventDefault(); pick(items[active]); } } else if (e.key === 'Escape') { close(); }
  });
  input.addEventListener('blur', () => setTimeout(close, 150));
  return h('div', { class: 'uc-search-picker' }, h('label', { class: 'sr-only', for: id, text: placeholder }), input, list);
}

// ---------- période ----------

// « Sans date de fin » ou « Pendant une période » (premier et dernier jours inclus). onChange({ validFrom, validUntil }).
export function periodPicker({ validFrom, validUntil, onChange, idPrefix = 'per', today = isoToday() }) {
  let mode = validFrom || validUntil ? 'period' : 'always';
  const from = h('input', { type: 'date', id: idPrefix + '-from', value: validFrom || '', min: today });
  const until = h('input', { type: 'date', id: idPrefix + '-until', value: validUntil || '', min: validFrom || today });
  const summary = h('p', { class: 'period-summary', id: idPrefix + '-summary', 'aria-live': 'polite' });
  const error = h('p', { class: 'field-error', id: idPrefix + '-error', role: 'alert', hidden: true });
  const datesBox = h('div', { class: 'period-dates' },
    h('div', { class: 'field' }, h('label', { for: from.id, text: 'Premier jour (inclus)' }), from),
    h('div', { class: 'field' }, h('label', { for: until.id, text: 'Dernier jour (inclus)' }), until));
  const value = () => (mode === 'always' ? { validFrom: null, validUntil: null } : { validFrom: from.value || null, validUntil: until.value || null });
  const update = () => {
    datesBox.hidden = mode === 'always';
    until.min = from.value || today;
    const v = value();
    const bad = v.validFrom && v.validUntil && v.validUntil < v.validFrom;
    error.hidden = !bad;
    error.textContent = bad ? 'Le dernier jour doit être après le premier jour.' : '';
    summary.textContent = mode === 'always' ? 'Visible dès l\'envoi aux PC, jusqu\'à ce que vous l\'arrêtiez.'
      : v.validFrom || v.validUntil ? 'Visible ' + periodSentence(v.validFrom, v.validUntil) + (v.validUntil ? ', puis retirée automatiquement.' : '.') : 'Choisissez le premier et le dernier jour.';
    if (onChange) onChange({ ...v, valid: !bad && (mode === 'always' || Boolean(v.validFrom || v.validUntil)) });
  };
  const radio = (key, label) => h('label', { class: 'uc-choice' + (mode === key ? ' selected' : '') },
    h('input', { type: 'radio', name: idPrefix + '-mode', value: key, id: idPrefix + '-' + key, checked: mode === key, onchange: () => { mode = key; radios.querySelectorAll('.uc-choice').forEach((c) => c.classList.toggle('selected', c.querySelector('input').checked)); update(); if (key === 'period' && !from.value) from.focus(); } }),
    h('span', { text: label }));
  const radios = h('div', { class: 'uc-choice-row', role: 'radiogroup', 'aria-label': 'Quand ?' }, radio('always', 'Sans date de fin'), radio('period', 'Pendant une période'));
  from.addEventListener('change', update);
  until.addEventListener('change', update);
  from.addEventListener('input', update);
  until.addEventListener('input', update);
  const element = h('div', { class: 'period-picker' }, radios, datesBox, error, summary);
  element.getValue = value;
  update();
  return element;
}

// ---------- aperçus ----------

const escapeHtml = (t) => String(t === undefined || t === null ? '' : t).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', '\'': '&#39;' }[c]));

// Exemple de signature personnelle (la vraie est sur le PC de chacun, la console ne la connaît pas).
// imageSrc : image à montrer dans l'exemple (ancien logo recherché).
// images : plusieurs images dans l'exemple (anciens logos d'époques différentes, icône…), côte à côte.
export function personalExampleHtml({ name, title, imageSrc, images } = {}) {
  const list = [...(imageSrc ? [imageSrc] : []), ...(images || [])];
  return '<div style="border:1px dashed #9aa4b2;border-radius:6px;padding:8px 10px 10px;margin:0 0 8px;font-family:Arial,sans-serif;font-size:13px;color:#333;background:#fbfbfc">'
    + '<div style="font-size:11px;color:#6b7686;margin:0 0 6px;text-transform:uppercase;letter-spacing:.04em">Exemple de signature personnelle</div>'
    + '<strong>' + escapeHtml(name || 'Camille Rousseau') + '</strong><br>' + escapeHtml(title || 'Chargée de mission') + '<br><span style="color:#555">04 70 00 00 00</span>'
    + (list.length ? '<br>' + list.map((src) => '<img src="' + escapeHtml(src) + '" alt="" style="max-width:' + (list.length > 1 ? 130 : 180) + 'px;max-height:80px;margin:6px 8px 0 0;vertical-align:middle">').join('') : '')
    + '</div>';
}

// Bannière (ajout sous la signature de chacun) qui retire des images de la signature personnelle : une ou plusieurs
// images précises, ou toutes ses images.
export const removesImages = (t) => Boolean(t) && ((t.removeImages || []).length > 0 || Boolean(t.removeAllImages));

// Aperçu d'une bannière : la signature du dessus (organisation, ou exemple personnel), puis la bannière.
// example : réponse « example » de POST /api/ajouts/bilan, ou { baseKind: 'personnelle', additionHtml } avant tout calcul.
export function bannerPreview(example, { personName: who, legend = true } = {}) {
  const ex = example || {};
  const top = ex.baseKind === 'organisation' && ex.baseHtml ? ex.baseHtml : personalExampleHtml({ name: ex.name || who });
  const others = (ex.otherAdditions || []).join('');
  const frame = previewFrame(top + others + '<div data-ajout="1">' + (ex.additionHtml || '') + '</div>', { fit: true });
  const caption = !legend ? null : ex.baseKind === 'organisation'
    ? h('p', { class: 'preview-legend' }, icon('info'), h('span', { text: 'Signature de l\'organisation « ' + (ex.baseName || '') + ' » de ' + (ex.name || '') + ', inchangée ; la bannière s\'ajoute dessous' + (others ? ', après celle déjà en place.' : '.') }))
    : h('p', { class: 'preview-legend' }, icon('info'), h('span', { text: 'En pointillés : un exemple de signature personnelle. La vraie, écrite par chacun dans Outlook, est conservée telle quelle ; la bannière s\'ajoute dessous.' }));
  return h('div', { class: 'banner-preview' }, frame, caption);
}

function clone(v) { return JSON.parse(JSON.stringify(v)); }
