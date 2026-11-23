// Accueil : un point de départ pour agir (docs/chantiers/REFONTE.md).
// 1. « Que souhaitez-vous faire ? » : l'action fréquente en avant (ajouter une bannière), trois autres à côté, et la
//    recherche directe « Voir la signature d'une personne ».
// 2. « En cours » : brouillons à reprendre, campagnes prêtes, programmées ou actives, avec l'action utile.
// 3. « Dernier envoi » : quand, combien de PC l'ont confirmé, et les problèmes qui demandent d'agir (chaque problème ouvre
//    les PC concernés).
import {
  state, h, api, refreshStatus, icon, momentText, publishNow, unavailable, contextLink, navigate, notify,
  confirmDialog,
} from './core.js';
import {
  ruleSentence, stateBadge, stampText, periodPicker, plural, searchPicker,
} from './ui-commun.js';

const AGENT_PROBLEMS = [
  ['Refused', 'danger', 'PC refuse les envois de la console (à réinstaller)', 'PC refusent les envois de la console (à réinstaller)'],
  ['Error', 'danger', 'PC signale une erreur en installant la signature', 'PC signalent une erreur en installant la signature'],
  ['SendCheck', 'danger', 'PC sans contrôle à l\'envoi (mode strict)', 'PC sans contrôle à l\'envoi (mode strict)'],
  ['Stale', 'warning', 'PC sans nouvelles depuis plus de {h} h', 'PC sans nouvelles depuis plus de {h} h'],
  ['Outdated', 'warning', 'PC n\'a pas encore reçu le dernier envoi', 'PC n\'ont pas encore reçu le dernier envoi'],
  ['UnknownAccount', 'warning', 'PC avec un compte Outlook inconnu (personne à associer)', 'PC avec un compte Outlook inconnu (personne à associer)'],
  ['NoOutlook', 'info', 'PC sans Outlook classique', 'PC sans Outlook classique'],
];

// ---------- 1. Que souhaitez-vous faire ? ----------

function actionsBlock() {
  const featured = h('a', { class: 'home-feature', id: 'home-banner', href: '#/banniere' },
    h('span', { class: 'home-feature-icon' }, icon('banner')),
    h('span', { class: 'home-feature-text' },
      h('strong', { text: 'Ajouter une bannière' }),
      h('span', { text: 'Noël, salon, portes ouvertes : une image sous la signature de chacun, pour la période de votre choix.' })),
    icon('arrow', { className: 'home-feature-arrow' }));
  const other = (id, href, iconName, title, text) => h('li', {}, h('a', { class: 'home-action', id, href },
    h('span', { class: 'home-action-icon' }, icon(iconName)),
    h('span', { class: 'home-action-text' }, h('strong', { text: title }), h('span', { class: 'muted small-text', text })),
    icon('chevron')));
  return h('section', { class: 'home-start', 'aria-labelledby': 'home-start-title' },
    h('h1', { id: 'home-start-title', text: 'Que souhaitez-vous faire ?' }),
    h('div', { class: 'home-start-grid' },
      featured,
      h('ul', { class: 'home-actions' },
        other('home-signature', '#/templates', 'pen', 'Créer ou modifier une signature', 'La signature complète de l\'organisation : logo, coordonnées, couleurs.'),
        other('home-image', '#/image', 'swap', 'Retirer ou remplacer une image', 'L\'ancien logo que chacun a recopié (ou plusieurs logos différents, ou toutes les images), remplacé si besoin.'),
        other('home-recipients', '#/rules?nouvelle=1', 'people', 'Choisir qui reçoit une signature', 'Un service, un groupe, des personnes, avec ou sans dates.'))),
    personSearch());
}

// Recherche directe : un nom, une adresse ou un service, et la fiche de la personne s'ouvre.
function personSearch() {
  const picker = searchPicker({
    id: 'home-person',
    placeholder: 'Nom, adresse ou service…',
    kinds: ['User'],
    limit: 8,
    onPick: (t) => {
      const p = state.directory.find((x) => String(x.email).toLowerCase() === String(t.value).toLowerCase());
      location.hash = '#/directory?personne=' + encodeURIComponent(p ? p.id : t.value);
    },
  });
  return h('div', { class: 'home-person' },
    h('label', { class: 'home-person-label', for: 'home-person' }, icon('search'), h('span', { text: 'Voir la signature d\'une personne' })),
    picker,
    h('p', { class: 'muted small-text', text: state.directory.length ? plural(state.directory.length, 'personne', 'personnes') + ' dans la console.' : 'Aucune personne pour l\'instant : importez la liste du personnel dans « Personnes et services ».' }));
}

// ---------- 2. En cours ----------

const KIND_ICON = { banniere: 'banner', image: 'swap', signature: 'pen' };

function resumeHref(line) {
  if (line.kind === 'banniere') return '#/banniere/' + encodeURIComponent(line.rule.id);
  if (line.kind === 'image') return '#/image/' + encodeURIComponent(line.rule.id);
  return '#/rules?regle=' + encodeURIComponent(line.rule.id);
}

function travailLine(line, ctx) {
  const rule = line.rule;
  const st = line.state;
  const title = (rule.name || '').trim() || line.templateName || 'Sans nom';
  const actions = [];
  if (st === 'brouillon') {
    actions.push(h('a', { class: 'btn-link small primary', href: resumeHref(line), 'data-action': 'reprendre', 'aria-label': 'Reprendre « ' + title + ' »', text: 'Reprendre' }));
  } else if (st === 'prete') {
    actions.push(h('button', { type: 'button', class: 'small primary', 'data-action': 'envoyer', text: 'Envoyer aux PC', onclick: () => publishNow({ highlight: { rules: [rule.id], templates: rule.templateId ? [rule.templateId] : [] } }) }));
    actions.push(h('a', { class: 'btn-link small', href: resumeHref(line), text: 'Modifier' }));
  } else {
    actions.push(h('button', { type: 'button', class: 'small', 'data-action': 'dates', text: 'Modifier les dates', onclick: () => editDates(rule, title, ctx) }));
    actions.push(h('button', { type: 'button', class: 'small', 'data-action': 'arreter', text: 'Arrêter', onclick: () => stopRule(rule, title, ctx) }));
  }
  const stamp = stampText(line.stamp, { currentUserId: ctx.userId, verb: st === 'brouillon' ? 'commencé' : 'modifié' });
  return h('li', { class: 'travail', 'data-rule': rule.id, 'data-state': st },
    h('span', { class: 'travail-icon' }, icon(KIND_ICON[line.kind] || 'pen')),
    h('div', { class: 'travail-main' },
      h('p', { class: 'travail-title' }, h('a', { href: st === 'brouillon' ? resumeHref(line) : '#/campagne/' + encodeURIComponent(rule.id), text: title }), ' ', stateBadge(st)),
      ruleSentence(rule, { className: 'travail-sentence muted small-text' }),
      h('p', { class: 'travail-meta small-text' },
        h('strong', { text: plural(line.audience, 'personne', 'personnes') }),
        stamp ? h('span', { class: 'muted', text: ' · ' + stamp }) : null)),
    h('div', { class: 'travail-actions' }, actions));
}

async function editDates(rule, title, ctx) {
  let value = { validFrom: rule.validFrom || null, validUntil: rule.validUntil || null, valid: true };
  const picker = periodPicker({ validFrom: rule.validFrom, validUntil: rule.validUntil, idPrefix: 'home-dates', onChange: (v) => { value = v; save.disabled = !v.valid; } });
  const error = h('p', { class: 'field-error', role: 'alert', hidden: true });
  const cancel = h('button', { type: 'button', text: 'Annuler', onclick: () => dialog.close() });
  const save = h('button', { type: 'button', class: 'primary', text: 'Enregistrer les dates' });
  const dialog = h('dialog', { class: 'dialog', 'aria-labelledby': 'home-dates-title' },
    h('div', { class: 'dialog-head' }, h('h2', { id: 'home-dates-title', text: 'Dates de « ' + title + ' »' })),
    h('div', { class: 'dialog-body' }, picker, error, h('p', { class: 'muted small-text', text: 'Les nouvelles dates partiront au prochain envoi aux PC.' })),
    h('div', { class: 'dialog-actions' }, cancel, save));
  save.addEventListener('click', async () => {
    save.disabled = true;
    const r = await api('POST', '/api/rules/' + encodeURIComponent(rule.id) + '/action', {
      action: 'dates', validFrom: value.validFrom, validUntil: value.validUntil, clearFrom: !value.validFrom, clearUntil: !value.validUntil,
    });
    if (!r.ok) { error.hidden = false; error.textContent = (r.data && r.data.message) || 'Enregistrement impossible : réessayez.'; save.disabled = false; return; }
    dialog.close();
    notify('Dates enregistrées : elles partiront au prochain envoi aux PC.', { kind: 'success' });
    await refreshStatus();
    ctx.redraw();
  });
  dialog.addEventListener('close', () => dialog.remove());
  document.body.append(dialog);
  dialog.showModal();
}

async function stopRule(rule, title, ctx) {
  const ok = await confirmDialog({
    title: 'Arrêter « ' + title + ' » ?',
    message: ['Elle ne sera plus appliquée après le prochain envoi aux PC. Vous pourrez la reprendre depuis sa fiche.'],
    confirmLabel: 'Arrêter',
  });
  if (!ok) return;
  const r = await api('POST', '/api/rules/' + encodeURIComponent(rule.id) + '/action', { action: 'arreter' });
  if (!r.ok) { notify((r.data && r.data.message) || 'Impossible d\'arrêter : réessayez.', { kind: 'error' }); return; }
  notify('Arrêtée : la décision partira au prochain envoi aux PC.', { kind: 'success' });
  await refreshStatus();
  ctx.redraw();
}

function enCoursBlock(travaux, status, ctx) {
  const box = h('section', { class: 'card home-block', id: 'home-en-cours', 'aria-labelledby': 'home-en-cours-title' },
    h('h2', { id: 'home-en-cours-title', text: 'En cours' }));
  if (!travaux) {
    box.append(unavailable({ title: 'Liste indisponible', text: 'la console n\'a pas pu lire les travaux en cours.', onRetry: () => navigate() }));
    return box;
  }
  const pending = status && status.lastPublishedVersion > 0 && status.hasUnpublishedChanges ? status.pendingCount || 1 : 0;
  if (pending) {
    box.append(h('div', { class: 'home-ready', id: 'home-ready' },
      icon('send'),
      h('p', {}, h('strong', { text: pending > 1 ? pending + ' changements sont prêts à partir.' : '1 changement est prêt à partir.' }), ' Rien ne part tant que vous n\'envoyez pas.'),
      h('button', { type: 'button', class: 'primary small', id: 'home-send', text: 'Vérifier et envoyer aux PC', onclick: () => publishNow() })));
  }
  const lines = [...(travaux.drafts || []), ...(travaux.campaigns || [])];
  if (!lines.length) {
    box.append(h('p', { class: 'muted', id: 'home-rien', text: 'Aucun brouillon ni campagne programmée.' }));
    return box;
  }
  const groups = [
    ['Brouillons à reprendre', (travaux.drafts || [])],
    ['Prêts à envoyer', (travaux.campaigns || []).filter((l) => l.state === 'prete')],
    ['Programmés', (travaux.campaigns || []).filter((l) => l.state === 'programmee')],
    ['En place', (travaux.campaigns || []).filter((l) => l.state === 'active')],
  ].filter(([, list]) => list.length);
  for (const [title, list] of groups) {
    box.append(...[h('h3', { class: 'travail-group', text: title + ' (' + list.length + ')' }),
      h('ul', { class: 'travaux' }, list.slice(0, 6).map((l) => travailLine(l, ctx))),
      list.length > 6 ? contextLink({ href: '#/rules', text: 'Voir les ' + list.length + ' dans Destinataires et périodes', className: 'home-more' }) : null].filter(Boolean));
  }
  return box;
}

// ---------- 3. Dernier envoi ----------

function dernierEnvoiBlock(publications, fleet, assignments, status) {
  const box = h('section', { class: 'card home-block', id: 'home-dernier-envoi', 'aria-labelledby': 'home-envoi-title' },
    h('h2', { id: 'home-envoi-title', text: 'Dernier envoi' }));
  if (!publications) {
    box.append(unavailable({ title: 'Historique indisponible', text: 'la console n\'a pas pu lire les envois.', onRetry: () => navigate() }));
    return box;
  }
  const last = publications[0];
  if (!last) {
    box.append(h('p', { class: 'home-lead', text: 'Rien n\'a encore été envoyé aux PC.' }),
      h('p', { class: 'muted small-text', text: 'Les PC équipés recevront leur signature au premier envoi.' }),
      h('button', { type: 'button', class: 'primary', id: 'home-first-send', text: 'Vérifier et envoyer aux PC', onclick: () => publishNow() }));
    return box;
  }
  box.append(h('p', { class: 'home-lead' }, 'Envoyé ', h('a', { href: '#/publications/' + last.version, id: 'home-last-link', text: momentText(last.publishedAtUtc) }), h('span', { class: 'muted small-text', text: ' (envoi n° ' + last.version + ')' })),
    h('p', { class: 'muted small-text', text: plural(last.addresses - last.withoutSignature, 'adresse e-mail concernée', 'adresses e-mail concernées') + ' — ce sont des personnes ciblées, pas des PC.' }));
  if (!fleet.ok) {
    box.append(unavailable({ text: 'la confirmation des PC n\'a pas pu être lue.', onRetry: () => navigate() }));
    return box;
  }
  const agents = fleet.agents;
  if (!agents.length) {
    box.append(h('p', { text: 'Aucun PC équipé ne s\'est encore manifesté : aucune confirmation possible.' }),
      contextLink({ href: '#/agents', text: 'Équiper un PC', className: 'button-link' }));
  } else {
    const on = agents.filter((a) => a.appliedVersion >= last.version).length;
    // Le lien ouvre directement la liste utile du suivi : les PC en attente s'il en reste, sinon ceux qui ont confirmé.
    const liste = on < agents.length ? 'attente' : 'confirmes';
    box.append(h('p', { class: 'home-confirm' }, contextLink({ href: '#/publications/' + last.version + '?liste=' + liste, text: 'Confirmé par ' + on + ' PC sur ' + agents.length, className: 'home-count-link', attrs: { id: 'home-confirmed' } })),
      h('div', { class: 'meter', role: 'img', 'aria-label': on + ' PC sur ' + agents.length + ' ont confirmé' }, h('div', { class: 'meter-bar', style: 'width:' + Math.round((on / agents.length) * 100) + '%' })));
  }
  const problems = [];
  const byKind = (fleet.ok && fleet.summary && fleet.summary.byKind) || {};
  for (const [kind, tone, one, many] of AGENT_PROBLEMS) {
    const n = byKind[kind] || 0;
    if (n) problems.push(h('li', { class: 'problem ' + tone }, icon(tone === 'danger' ? 'error' : 'alert'), contextLink({ href: '#/agents?filtre=' + kind, className: 'problem-link', children: [h('strong', { text: String(n) }), h('span', { text: ' ' + (n > 1 ? many : one).replace('{h}', String(fleet.staleHours)) })] })));
  }
  const users = new Set(state.directory.filter((p) => p.enabled !== false && (p.kind || 'User') === 'User').map((p) => p.id));
  const without = ((assignments && assignments.rows) || []).filter((r) => r.action === 'NoSignature' && !r.personal && users.has(r.personId));
  if (without.length) problems.push(h('li', { class: 'problem warning' }, icon('alert'), contextLink({ href: '#/result/template:none', className: 'problem-link', children: [h('strong', { text: String(without.length) }), h('span', { text: without.length > 1 ? ' personnes n\'ont aucune signature' : ' personne n\'a aucune signature' })] })));
  box.append(problems.length
    ? h('div', { class: 'home-problems' }, h('h3', { text: 'À vérifier' }), h('ul', { class: 'problems', id: 'home-problems' }, problems))
    : h('p', { class: 'ok-line', id: 'home-ok' }, icon('ok'), h('span', { text: 'Aucun problème signalé par les PC.' })));
  if (status && status.drafts) {
    box.append(h('p', { class: 'muted small-text', text: plural(status.drafts, 'brouillon est gardé', 'brouillons sont gardés') + ' pour plus tard : ils ne partent pas avec les envois.' }));
  }
  return box;
}

// ---------- écran ----------

export async function renderHome(main) {
  const [, travauxRes, agentsRes, assignmentsRes, publicationsRes, sessionRes] = await Promise.all([
    refreshStatus(), api('GET', '/api/travaux'), api('GET', '/api/agents'), api('GET', '/api/assignments'), api('GET', '/api/publications'), api('GET', '/api/session'),
  ]);
  const fleet = agentsRes.ok && agentsRes.data && Array.isArray(agentsRes.data.agents)
    ? { ok: true, agents: agentsRes.data.agents, summary: agentsRes.data.summary, staleHours: agentsRes.data.staleHours || 24 }
    : { ok: false, agents: [] };
  const ctx = {
    userId: sessionRes.ok && sessionRes.data && sessionRes.data.user ? sessionRes.data.user.id : null,
    redraw: () => navigate(),
  };
  const status = state.status;
  main.replaceChildren(
    actionsBlock(),
    h('div', { class: 'home-columns' },
      enCoursBlock(travauxRes.ok ? travauxRes.data : null, status, ctx),
      dernierEnvoiBlock(publicationsRes.ok && Array.isArray(publicationsRes.data) ? publicationsRes.data : null, fleet, assignmentsRes.ok ? assignmentsRes.data : null, status)));
}
