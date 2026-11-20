// Suivi des envois et des PC (refonte, chantier R3) : mots et calculs partagés par « Personnes et services », « Envois
// aux PC » et « PC équipés ». Un envoi se nomme par sa date (« envoi du 20 novembre à 10 h 42 (n° 12) ») ; un PC est
// « confirmé » quand il a signalé avoir appliqué cet envoi (ou un plus récent), « en attente » sinon, « en erreur »
// quand il signale une erreur. Les personnes ciblées (prévu) ne sont jamais présentées comme des PC confirmés (constaté).
import { h, api, state, personName, hourText, momentText } from './core.js';
import { dayTextAuto } from './ui-commun.js';

export const plural = (n, one, many) => Number(n).toLocaleString('fr-FR') + ' ' + (n > 1 ? many : one);

// Date locale « aaaa-mm-jj » d'un instant (l'heure affichée est celle du navigateur).
function localIso(iso) {
  const d = new Date(iso);
  return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
}

// « envoi du 20 novembre à 10 h 42 (n° 12) » ; sans date connue : « envoi n° 12 ».
export function envoiName(version, atUtc, { capital = false } = {}) {
  const text = atUtc ? 'envoi du ' + dayTextAuto(localIso(atUtc)) + ' à ' + hourText(atUtc) + ' (n° ' + version + ')' : 'envoi n° ' + version;
  return capital ? text.charAt(0).toUpperCase() + text.slice(1) : text;
}

export const envoiHref = (version, params) => '#/publications/' + version + (params ? '?' + new URLSearchParams(params).toString() : '');

// ---------- lecture du parc ----------

// { ok, agents, latest, latestAt, staleHours, skew, summary, settings, mappings } ; ok faux : lecture impossible
// (jamais confondue avec « aucun PC »).
export async function readFleet() {
  const r = await api('GET', '/api/agents');
  if (!r.ok || !r.data || !Array.isArray(r.data.agents)) return { ok: false };
  const d = r.data;
  return {
    ok: true, agents: d.agents, latest: d.latestVersion || 0, latestAt: d.latestPublishedAtUtc || null,
    staleHours: (d.settings && d.settings.staleHours) || 24, skew: d.serverTimeUtc ? Date.now() - new Date(d.serverTimeUtc).getTime() : 0,
    summary: d.summary || {}, settings: d.settings || {}, mappings: d.mappings || {},
  };
}

// Suivi d'un envoi (GET /api/publications/<n>/suivi) : personnes ciblées, confirmations datées des PC ; null si indisponible.
export async function readSuivi(version) {
  if (!version) return null;
  const r = await api('GET', '/api/publications/' + version + '/suivi');
  return r.ok && r.data ? r.data : null;
}

// ---------- un PC face à un envoi ----------

// Délai laissé à un PC allumé pour appliquer un envoi (le PC se manifeste chaque minute environ).
const GRACE_MS = 15 * 60000;
// L'agent se manifeste toutes les 60 secondes (SigMgr.Agent, « intervalle ») : au-delà de 10 minutes, il est silencieux.
const SILENT_MS = 10 * 60000;

const has = (agent, kind) => (agent.alerts || []).some((a) => a.kind === kind);

// Comptes du PC en erreur : « camille@… (dossier des signatures inaccessible) ».
function errorDetail(agent) {
  const errors = (agent.statuses || []).filter((s) => s.status === 'Error');
  return errors.map((s) => s.account + (s.detail ? ' (' + s.detail + ')' : '')).join(', ');
}

// État d'un PC pour l'envoi n° version :
// { key: 'confirme' | 'attente' | 'erreur', reason: 'eteint' | 'pas-revu' | 'recuperation' | 'retard' | null,
//   text: phrase courte, todo: ce qu'il faut faire (ou null) }.
// ctx : { publishedAt (instant de cet envoi), staleHours, skew, confirmation: { atUtc, atMost } }.
export function pcState(agent, version, ctx = {}) {
  const now = Date.now() - (ctx.skew || 0);
  const seen = new Date(agent.lastSeenUtc).getTime();
  const applied = agent.appliedVersion || 0;
  if (has(agent, 'Refused')) {
    return { key: 'erreur', reason: null, text: 'refuse les envois de la console' + (agent.refusal ? ' : ' + agent.refusal : '') + '.', todo: 'Réinstaller l\'agent sur ce PC (technicien).' };
  }
  if (has(agent, 'Error')) {
    return { key: 'erreur', reason: null, text: 'signale une erreur' + (errorDetail(agent) ? ' : ' + errorDetail(agent) : '') + '.', todo: 'À examiner par le technicien (fiche du PC).' };
  }
  if (applied >= version) {
    const c = ctx.confirmation;
    const when = c && c.atUtc ? (c.atMost ? ' au plus tard ' : ' ') + momentText(c.atUtc) : '';
    return { key: 'confirme', reason: null, text: (applied > version ? 'a confirmé un envoi plus récent (n° ' + applied + ')' : 'a confirmé l\'envoi n° ' + version + when) + '.', todo: null };
  }
  const has0 = applied ? 'a encore l\'envoi n° ' + applied : 'n\'a encore reçu aucun envoi';
  const stale = has(agent, 'Stale') || now - seen > (ctx.staleHours || 24) * 3600000;
  if (stale) {
    return { key: 'attente', reason: 'eteint', text: has0 + ' : il ne s\'est pas manifesté depuis ' + momentText(agent.lastSeenUtc) + '. Éteint ?', todo: 'Allumer ce PC et ouvrir Outlook : l\'envoi s\'installe dans les minutes qui suivent.' };
  }
  const published = ctx.publishedAt ? new Date(ctx.publishedAt).getTime() : null;
  // Un PC allumé se manifeste chaque minute : plus de 10 minutes de silence, il est sans doute éteint (ou Outlook fermé).
  if (now - seen > SILENT_MS) {
    return { key: 'attente', reason: 'pas-revu', text: has0 + ' : pas de nouvelles depuis ' + momentText(agent.lastSeenUtc) + (published && seen < published ? ', avant l\'envoi' : '') + '. Éteint ?', todo: 'Rien à faire s\'il est éteint : il recevra l\'envoi à son prochain démarrage. Sinon, vérifier que l\'agent tourne (fiche du PC).' };
  }
  if (published && now - published < GRACE_MS) {
    return { key: 'attente', reason: 'recuperation', text: has0 + ' : récupération en cours (dernier retour ' + momentText(agent.lastSeenUtc) + ').', todo: 'Patienter quelques minutes.' };
  }
  return { key: 'attente', reason: 'retard', text: has0 + ' alors qu\'il se manifeste (dernier retour ' + momentText(agent.lastSeenUtc) + ').', todo: 'À examiner par le technicien (fiche du PC).' };
}

// Heure de confirmation d'un envoi d'après l'historique d'un PC (fiche d'un PC) : même calcul que le serveur
// (GET /api/publications/<n>/suivi) ; { atUtc, atMost } ou null.
export function confirmationFromHistory(agent, version) {
  const history = agent.history || [];
  if ((agent.appliedVersion || 0) < version) return null;
  let at = null;
  let older = false;
  for (const entry of history) {
    if ((entry.appliedVersion || 0) < version) { older = true; break; }
    at = entry.firstUtc;
  }
  return at ? { atUtc: at, atMost: !older && history.length >= 10 } : null;
}

// ---------- mots des alertes (vocabulaire « PC », « envoi ») ----------

const SEND_CHECK_WORDS = 'contrôle des messages envoyés';

// Phrase d'une alerte, à partir des données du PC (le message du serveur garde l'ancien vocabulaire).
export function alertText(alert, agent, latest) {
  switch (alert.kind) {
    case 'Stale': return 'Ne s\'est pas manifesté depuis ' + momentText(agent.lastSeenUtc) + ' : PC éteint, agent arrêté ou retiré ?';
    case 'NoOutlook': return 'Outlook classique introuvable sur ce PC : aucune signature ne peut y être installée.';
    case 'NoAccount': return 'Aucun compte de messagerie dans Outlook : il faut ouvrir Outlook une fois avec son compte.';
    case 'Error': return 'Erreur sur ' + (errorDetail(agent) || 'un compte Outlook') + '.';
    case 'UnknownAccount': {
      const unknown = (agent.statuses || []).filter((s) => s.status === 'Unknown').map((s) => s.account);
      return (unknown.length > 1 ? 'Comptes sans signature : ' : 'Compte sans signature : ') + unknown.join(', ') + ' — adresse inconnue des personnes : associez-la à une personne.';
    }
    case 'Refused': return 'Ce PC refuse les envois de la console' + (agent.refusal ? ' : ' + agent.refusal : '') + '.';
    case 'Outdated': return (agent.appliedVersion ? 'A encore l\'envoi n° ' + agent.appliedVersion : 'N\'a encore reçu aucun envoi') + ' alors que l\'envoi n° ' + latest + ' est parti.';
    case 'SendCheck': return 'Le ' + SEND_CHECK_WORDS + ' est indisponible' + (agent.sendCheck && agent.sendCheck.detail ? ' : ' + agent.sendCheck.detail : '') + '.';
    default: return alert.message;
  }
}

// ---------- PC et personnes ----------

function personOf(address) {
  const a = String(address || '').toLowerCase();
  return state.directory.find((p) => p.email.toLowerCase() === a || (p.aliases || []).some((x) => x.toLowerCase() === a)) || null;
}

// Personnes du PC (adresses de la liste utilisées par ses comptes Outlook) : [{ person, address }].
export function pcPeople(agent) {
  const addresses = [...new Set([...(agent.persons || []), ...(agent.accounts || [])].map((x) => String(x).toLowerCase()))];
  const seen = new Set();
  const list = [];
  for (const address of addresses) {
    const person = personOf(address);
    const key = person ? person.id : address;
    if (seen.has(key)) continue;
    seen.add(key);
    list.push({ person, address });
  }
  return list;
}

// Lien vers la fiche de chaque personne du PC (ou l'adresse seule si elle n'est pas dans la liste).
export function pcPeopleLinks(agent, linkFor) {
  const list = pcPeople(agent).filter((x) => x.person);
  if (!list.length) return h('span', { class: 'muted', text: (agent.accounts || []).join(', ') || 'aucun compte Outlook' });
  return h('span', {}, ...list.flatMap((x, i) => [i ? ', ' : '', linkFor('#/directory?personne=' + encodeURIComponent(x.person.id), personName(x.person))]));
}

// PC dont un compte (ou l'adresse appliquée) correspond à une des adresses données.
export function pcsFor(agents, addresses) {
  const mine = new Set(addresses.map((a) => String(a).toLowerCase()));
  return agents.filter((a) => (a.accounts || []).some((x) => mine.has(String(x).toLowerCase()))
    || (a.persons || []).some((x) => mine.has(String(x).toLowerCase()))
    || (a.statuses || []).some((s) => s.appliedAddress && mine.has(String(s.appliedAddress).toLowerCase())));
}
