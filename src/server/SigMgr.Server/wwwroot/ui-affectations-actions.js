// Écrans « Destinataires et périodes » : actions sur UNE ligne (arrêter, reprendre, modifier les dates, dupliquer,
// supprimer), depuis la liste ou la fiche d'une campagne. Chaque action passe par POST /api/rules/{id}/action : la liste
// n'est jamais réécrite depuis le navigateur (le brouillon d'un collègue ne peut pas être perdu). Avant de confirmer, on
// dit qui est concerné ; après, on dit que le changement partira au prochain envoi aux PC (rien n'est envoyé ici).
import { h, api, notify, confirmDialog, sidePanel, state, isoToday, refreshStatus, goWithReturn } from './core.js';
import { ruleLabel, ruleState, periodSentence, periodPicker, addDays, plural } from './ui-commun.js';
import { isAddition } from './ui-affectations-text.js';
import { asLive, compareRules, changesView } from './ui-affectations-checks.js';

export const NEXT_SEND = 'Ce changement partira au prochain envoi aux PC : rien n\'est envoyé tant que vous n\'avez pas cliqué sur « Envoyer aux PC ».';

const byPriority = (a, b) => (a.priority - b.priority) || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0);

// « Signature de chacun » telle qu'elle partirait (hors brouillons et bannières), dans l'ordre.
export function liveSignatureRules(rules = state.rules) {
  return rules.filter((r) => !isAddition(r) && !r.draft).slice().sort(byPriority);
}

export async function ruleAction(rule, action, extra = {}) {
  const r = await api('POST', '/api/rules/' + encodeURIComponent(rule.id) + '/action', { action, ...extra });
  if (!r.ok) return { ok: false, message: (r.data && r.data.message) || 'la console n\'a pas pu enregistrer (erreur ' + r.status + ')' };
  await refreshStatus();
  return { ok: true, rule: r.data && r.data.rule, state: r.data && r.data.state };
}

const stateOf = (rule) => ruleState(rule, state.ruleStates[rule.id]);

// Qui est concerné par un changement : personnes qui changent de signature (signature de chacun) ou nombre de personnes
// qui ont la bannière (bannière). Rien pour un brouillon (jamais compté).
async function impactOf(rule, after) {
  if (rule.draft) return null;
  if (isAddition(rule)) {
    const r = await api('POST', '/api/ajouts/bilan', { rule: { ...asLive(rule), enabled: true } });
    if (!r.ok || !r.data) return null;
    return h('p', { class: 'small-text', text: 'La bannière concerne ' + plural(r.data.audience, 'personne', 'personnes') + (r.data.reference && r.data.reference !== isoToday() ? ' à partir du premier jour.' : '.') });
  }
  const before = liveSignatureRules();
  const diff = await compareRules(before, after(before));
  return changesView(diff);
}

// quiet : pas de notification (la fiche affiche elle-même le message, avec « Envoyer aux PC »).

// Arrêter : la ligne n'est plus appliquée (rien n'est supprimé ; « Reprendre » la remet en place).
export async function stopRule(rule, { quiet = false } = {}) {
  const banner = isAddition(rule);
  const details = await impactOf(rule, (list) => list.map((r) => (r.id === rule.id ? { ...r, enabled: false } : r)));
  const ok = await confirmDialog({
    title: 'Arrêter « ' + ruleLabel(rule) + ' » ?',
    message: [banner ? 'La bannière ne sera plus ajoutée sous les signatures. Rien n\'est supprimé : vous pourrez la reprendre.' : 'Chaque personne concernée retrouvera la signature qu\'elle aurait sans elle (en général sa signature habituelle). Rien n\'est supprimé : vous pourrez la reprendre.', NEXT_SEND],
    details, confirmLabel: 'Arrêter',
  });
  if (!ok) return null;
  return done(await ruleAction(rule, 'arreter'), '« ' + ruleLabel(rule) + ' » est arrêtée. ' + NEXT_SEND, quiet);
}

export async function resumeRule(rule, { quiet = false } = {}) {
  const details = await impactOf({ ...rule, enabled: true }, (list) => list.map((r) => (r.id === rule.id ? { ...r, enabled: true } : r)));
  const ok = await confirmDialog({
    title: 'Reprendre « ' + ruleLabel(rule) + ' » ?',
    message: ['Elle sera de nouveau appliquée' + (rule.validFrom || rule.validUntil ? ', ' + periodSentence(rule.validFrom, rule.validUntil) : '') + '.', NEXT_SEND],
    details, confirmLabel: 'Reprendre',
  });
  if (!ok) return null;
  return done(await ruleAction(rule, 'reprendre'), '« ' + ruleLabel(rule) + ' » est reprise. ' + NEXT_SEND, quiet);
}

export async function deleteRule(rule) {
  if (rule.draft) {
    const ok = await confirmDialog({ title: 'Supprimer le brouillon « ' + ruleLabel(rule) + ' » ?', message: 'Il n\'a jamais été envoyé aux PC : personne n\'est concerné. La suppression est définitive.', confirmLabel: 'Supprimer le brouillon', danger: true });
    if (!ok) return null;
    return done(await ruleAction(rule, 'supprimer'), 'Brouillon « ' + ruleLabel(rule) + ' » supprimé. Rien n\'a été envoyé.');
  }
  const details = await impactOf(rule, (list) => list.filter((r) => r.id !== rule.id));
  const sent = state.ruleStates[rule.id] === 'sent' || state.ruleStates[rule.id] === 'changed';
  const ok = await confirmDialog({
    title: 'Supprimer « ' + ruleLabel(rule) + ' » ?',
    message: [sent ? 'Elle a déjà été envoyée aux PC : la suppression les concernera aussi. Pour la mettre seulement de côté, choisissez plutôt « Arrêter ».' : 'Elle n\'a pas encore été envoyée aux PC.', sent ? NEXT_SEND : 'La suppression est définitive.'],
    details, confirmLabel: 'Supprimer', danger: true,
  });
  if (!ok) return null;
  return done(await ruleAction(rule, 'supprimer'), '« ' + ruleLabel(rule) + ' » supprimée. ' + (sent ? NEXT_SEND : ''));
}

// Dupliquer : une bannière est copiée par la console (sa propre image, en brouillon) puis ouverte dans l'assistant ; une
// ligne « signature de chacun » ouvre le formulaire prérempli (rien n'est enregistré avant « Enregistrer »).
export async function duplicateRule(rule) {
  if (!isAddition(rule)) { goWithReturn('#/rules?nouvelle=1&copie=' + encodeURIComponent(rule.id)); return { ok: true, navigated: true }; }
  const r = await ruleAction(rule, 'dupliquer');
  if (!r.ok) { notify('Copie impossible : ' + r.message + '.', { kind: 'error' }); return r; }
  notify('Copie enregistrée comme brouillon : « ' + ruleLabel(r.rule) + ' ». Rien n\'est envoyé aux PC. Elle est dans « Brouillons ».', { kind: 'success' });
  goWithReturn('#/campagne/' + encodeURIComponent(r.rule.id) + '?copie=1');
  return { ok: true, navigated: true, rule: r.rule };
}

// Modifier les dates ou prolonger (panneau latéral) : dates incluses, raccourcis « une semaine de plus », « un mois de plus ».
export function editDates(rule, { quiet = false } = {}) {
  return new Promise((resolve) => {
    let value = { validFrom: rule.validFrom || null, validUntil: rule.validUntil || null, valid: true };
    let result = null;
    const error = h('p', { class: 'field-error', role: 'alert', hidden: true, id: 'dates-save-error' });
    const picker = periodPicker({ validFrom: rule.validFrom, validUntil: rule.validUntil, idPrefix: 'dates', onChange: (v) => { value = v; } });
    const extend = (days, label) => h('button', {
      type: 'button', class: 'small', text: label,
      onclick: () => {
        const until = picker.querySelector('#dates-until');
        const periodRadio = picker.querySelector('#dates-period');
        if (periodRadio && !periodRadio.checked) { periodRadio.checked = true; periodRadio.dispatchEvent(new Event('change')); }
        const base = until.value || rule.validUntil || isoToday();
        until.value = days === 'month' ? addMonth(base) : addDays(base, days);
        until.dispatchEvent(new Event('input'));
      },
    });
    const save = h('button', { type: 'button', class: 'primary', id: 'dates-save', text: 'Enregistrer les dates' });
    const panel = sidePanel({
      title: 'Modifier les dates de « ' + ruleLabel(rule) + ' »',
      description: 'Premier et dernier jours inclus. ' + (state.ruleStates[rule.id] === 'draft' ? 'Brouillon : rien n\'est envoyé.' : 'Le changement partira au prochain envoi aux PC.'),
      body: [
        h('p', { class: 'small-text muted', text: 'Actuellement : ' + periodSentence(rule.validFrom, rule.validUntil) + '.' }),
        picker,
        rule.validUntil ? h('div', { class: 'row extend-row' }, h('span', { class: 'small-text', text: 'Prolonger :' }), extend(7, 'D\'une semaine'), extend('month', 'D\'un mois')) : null,
        error,
      ],
      footer: [h('button', { type: 'button', text: 'Annuler', onclick: () => panel.close() }), save],
      onClose: () => resolve(result),
    });
    save.addEventListener('click', async () => {
      if (!value.valid) { error.textContent = value.validFrom && value.validUntil && value.validUntil < value.validFrom ? 'Le dernier jour doit être après le premier jour.' : 'Indiquez le premier ou le dernier jour.'; error.hidden = false; return; }
      save.disabled = true;
      const r = await ruleAction(rule, 'dates', { validFrom: value.validFrom, validUntil: value.validUntil, clearFrom: !value.validFrom, clearUntil: !value.validUntil });
      save.disabled = false;
      if (!r.ok) { error.textContent = 'Dates non enregistrées : ' + r.message + '. Votre saisie est conservée : réessayez.'; error.hidden = false; return; }
      result = { ...r, message: 'Nouvelles dates enregistrées : ' + periodSentence(value.validFrom, value.validUntil) + '.' };
      if (!quiet) notify('Nouvelles dates enregistrées : ' + periodSentence(value.validFrom, value.validUntil) + '. ' + (rule.draft ? 'Brouillon : rien n\'est envoyé.' : NEXT_SEND), { kind: 'success' });
      panel.close();
    });
  });
}

function addMonth(iso) {
  const [y, m, d] = iso.split('-').map(Number);
  const last = new Date(Date.UTC(y, m + 1, 0)).getUTCDate(); // dernier jour du mois suivant
  const date = new Date(Date.UTC(y, m, Math.min(d, last)));
  return date.getUTCFullYear() + '-' + String(date.getUTCMonth() + 1).padStart(2, '0') + '-' + String(date.getUTCDate()).padStart(2, '0');
}

function done(result, message, quiet = false) {
  if (!result.ok) { notify('Action impossible : ' + result.message + '.', { kind: 'error' }); return result; }
  if (!quiet) notify(message.trim(), { kind: 'success' });
  return result;
}

export { stateOf };
