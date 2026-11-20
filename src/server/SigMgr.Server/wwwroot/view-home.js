import {
  state, h, api, refreshStatus, isoToday, frDate, personName,
  icon, badge, pageHeader, card, emptyState, momentText, partsText, publishNow, unavailable, contextLink, navigate,
} from './core.js';

// ---------- vue : tableau de bord (écran d'accueil) ----------
// Trois questions à l'ouverture : qu'est-ce qui attend d'être publié ? la dernière diffusion s'est-elle bien passée ?
// qu'est-ce qui demande mon intervention ? Chaque nombre ouvre la liste correspondante déjà filtrée.

const HIDE_STEPS_KEY = 'sigmgr.accueil.premiersPasMasques';
const plural = (n, one, many) => n + ' ' + (n > 1 ? many : one);

function storedFlag(key) {
  try { return window.localStorage.getItem(key) === '1'; } catch { return false; }
}

function storeFlag(key, value) {
  try { if (value) window.localStorage.setItem(key, '1'); else window.localStorage.removeItem(key); } catch { /* stockage indisponible : sans conséquence */ }
}

function daysBetween(fromIso, toIso) {
  return Math.round((new Date(toIso + 'T00:00:00') - new Date(fromIso + 'T00:00:00')) / 86400000);
}

function targetText(rule) {
  const t = rule.target || {};
  if (t.kind === 'All') return 'tout le monde';
  if (t.kind === 'Group') return 'le groupe ' + (t.value || '?');
  const person = state.directory.find((p) => p.email.toLowerCase() === String(t.value || '').toLowerCase() || p.id === t.value);
  return person ? personName(person) : (t.value || 'une personne');
}

// --- 1. Qu'est-ce qui attend d'être publié ? ---

function pendingCard(review, s) {
  const title = h('h2', { id: 'home-pending-title', text: 'À publier' });
  const box = h('section', { class: 'card home-question', id: 'home-pending', 'aria-labelledby': 'home-pending-title' }, title);
  if (!review) {
    box.append(unavailable({ title: 'Bilan indisponible', text: 'la console n\'a pas pu calculer ce qui attend d\'être publié.', onRetry: () => navigate() }));
    return box;
  }
  const version = review.lastPublishedVersion || 0;
  const a = review.addresses;
  const verify = h('button', { type: 'button', class: 'primary', id: 'home-review', 'data-publish': '', onclick: () => publishNow() }, icon('publish'), h('span', { text: 'Vérifier les changements' }));
  if (!review.canPublish) {
    const errors = (review.issues || []).filter((i) => String(i.severity).toLowerCase() === 'error');
    box.classList.add('tone-danger');
    box.append(h('p', { class: 'home-lead', text: plural(errors.length || 1, 'erreur empêche', 'erreurs empêchent') + ' de publier.' }),
      h('p', { class: 'muted', text: (errors[0] && errors[0].message) || 'Voir le détail.' }),
      h('div', { class: 'row' }, contextLink({ href: '#/result', text: 'Voir le détail', className: 'button-link' })));
    return box;
  }
  if (version === 0) {
    box.classList.add('tone-warning');
    box.append(h('p', { class: 'home-lead', text: 'Rien n\'est encore publié.' }),
      h('p', { class: 'muted', text: a ? 'La première publication enverra une signature à ' + plural(a.withSignature, 'adresse', 'adresses') + '.' : 'Vérifiez puis publiez : les postes Outlook recevront les signatures automatiquement.' }),
      h('div', { class: 'row' }, verify));
    return box;
  }
  const pending = review.hasUnpublishedChanges !== false || (a && a.changedCount + a.gainingCount + a.losingCount > 0);
  if (!pending) {
    box.classList.add('tone-ok');
    box.append(h('p', { class: 'home-lead', text: 'Rien n\'attend d\'être publié.' }),
      h('p', { class: 'muted', text: 'La version ' + version + ' correspond à tout ce qui est enregistré.' }));
    return box;
  }
  box.classList.add('tone-warning');
  const items = [];
  const ch = review.changes;
  if (ch && ch.hasBaseline) {
    for (const [label, group] of [['modèle', ch.templates], ['affectation', ch.rules], ['personne', ch.persons]]) {
      const n = group ? group.added + group.removed + group.modified : 0;
      if (n) items.push(plural(n, label + ' modifié' + (label === 'affectation' || label === 'personne' ? 'e' : ''), label + 's modifié' + (label === 'affectation' || label === 'personne' ? 'es' : 's')));
    }
  }
  box.append(h('p', { class: 'home-lead', text: 'Modifications en attente : ' + (items.length ? items.join(', ') : partsText(review.unpublishedParts) || 'configuration modifiée') + '.' }));
  if (a) {
    // Chaque nombre ouvre la revue sur la liste nominative correspondante.
    const count = (n, one, many, focus, cls) => h('li', { class: cls }, h('button', { type: 'button', class: 'link-button home-impact-link', onclick: () => publishNow({ focus }) }, h('strong', { text: String(n) }), ' ' + (n > 1 ? many : one)));
    box.append(h('ul', { class: 'home-impact' },
      a.losingCount ? count(a.losingCount, 'adresse va perdre sa signature', 'adresses vont perdre leur signature', 'review-losing', 'danger') : null,
      a.changedCount ? count(a.changedCount, 'adresse change de signature', 'adresses changent de signature', 'review-changed') : null,
      a.gainingCount ? count(a.gainingCount, 'adresse reçoit une signature', 'adresses reçoivent une signature', 'review-gaining') : null,
      !a.losingCount && !a.changedCount && !a.gainingCount ? h('li', { text: 'Aucune adresse ne change de signature.' }) : null));
  }
  box.append(h('div', { class: 'row' }, verify));
  return box;
}

// --- 2. La dernière diffusion s'est-elle bien passée ? ---

function lastDiffusionCard(publications, fleet) {
  const box = h('section', { class: 'card home-question', id: 'home-last', 'aria-labelledby': 'home-last-title' }, h('h2', { id: 'home-last-title', text: 'Dernière diffusion' }));
  const last = publications && publications[0];
  if (!publications) {
    box.append(unavailable({ title: 'Historique indisponible', text: 'la console n\'a pas pu lire les publications.', onRetry: () => navigate() }));
    return box;
  }
  if (!last) {
    box.append(h('p', { class: 'home-lead', text: 'Aucune version publiée.' }), h('p', { class: 'muted', text: 'Tant que rien n\'est publié, aucun poste ne peut appliquer de signature.' }));
    return box;
  }
  box.append(h('p', { class: 'home-lead' }, h('a', { href: '#/publications/' + last.version, text: 'Version ' + last.version }), ' publiée ' + momentText(last.publishedAtUtc)),
    h('p', { class: 'muted small-text' }, plural(last.addresses - last.withoutSignature, 'adresse avec signature', 'adresses avec signature'),
      last.withoutSignature ? [' · ', contextLink({ href: '#/result/template:none', text: last.withoutSignature + ' sans signature' })] : null));
  if (!fleet.ok) {
    box.classList.add('tone-neutral');
    box.append(unavailable({ text: 'la remontée des postes n\'a pas pu être lue.', onRetry: () => navigate() }));
    return box;
  }
  const agents = fleet.agents;
  if (!agents.length) {
    box.append(h('p', { text: 'Aucun poste n\'a encore contacté la console : rien n\'a été signalé.' }),
      h('div', { class: 'row' }, contextLink({ href: '#/agents', text: 'Installer sur un poste', className: 'button-link' })));
    return box;
  }
  const on = agents.filter((ag) => ag.appliedVersion >= last.version).length;
  box.classList.add(on === agents.length ? 'tone-ok' : 'tone-warning');
  box.append(
    h('p', {}, contextLink({ href: '#/publications/' + last.version, text: 'Version ' + last.version + ' signalée par ' + on + ' poste' + (on > 1 ? 's' : '') + ' sur ' + plural(agents.length, 'connu', 'connus'), className: 'home-count-link' })),
    h('div', { class: 'meter', role: 'img', 'aria-label': on + ' postes sur ' + agents.length + ' ont signalé la version ' + last.version }, h('div', { class: 'meter-bar', style: 'width:' + Math.round((on / agents.length) * 100) + '%' })),
    on < agents.length ? h('p', { class: 'muted small-text', text: plural(agents.length - on, 'poste n\'a', 'postes n\'ont') + ' pas encore signalé cette version (éteint, ou en cours de récupération).' }) : null);
  return box;
}

// --- 3. Qu'est-ce qui demande mon intervention ? ---

const AGENT_ITEMS = [
  ['Refused', 'danger', 'poste refuse les publications de la console (à réinstaller)', 'postes refusent les publications de la console (à réinstaller)'],
  ['Error', 'danger', 'poste signale une erreur d\'installation de la signature', 'postes signalent une erreur d\'installation de la signature'],
  ['SendCheck', 'danger', 'poste sans contrôle à l\'envoi (mode strict)', 'postes sans contrôle à l\'envoi (mode strict)'],
  ['Stale', 'warning', 'poste sans nouvelles depuis plus de {h} h', 'postes sans nouvelles depuis plus de {h} h'],
  ['Outdated', 'warning', 'poste en retard sur la dernière version', 'postes en retard sur la dernière version'],
  ['UnknownAccount', 'warning', 'poste avec un compte Outlook absent de l\'annuaire', 'postes avec un compte Outlook absent de l\'annuaire'],
  ['NoOutlook', 'info', 'poste sans Outlook classique', 'postes sans Outlook classique'],
];

function actionItems(review, assignments, fleet) {
  const items = [];
  if (review && review.addresses && review.addresses.losingCount && review.lastPublishedVersion) {
    const n = review.addresses.losingCount;
    items.push({ tone: 'danger', n, text: n > 1 ? 'adresses vont perdre leur signature à la prochaine publication' : 'adresse va perdre sa signature à la prochaine publication', onClick: () => publishNow({ focus: 'review-losing' }) });
  }
  const users = new Set(state.directory.filter((p) => p.enabled !== false && (p.kind || 'User') === 'User').map((p) => p.id));
  const rows = (assignments && assignments.rows) || [];
  const without = rows.filter((r) => r.action === 'NoSignature' && users.has(r.personId));
  if (without.length) items.push({ tone: 'warning', n: without.length, text: without.length > 1 ? 'adresses de collaborateurs n\'auront aucune signature' : 'adresse de collaborateur n\'aura aucune signature', href: '#/result/template:none' });
  const warnings = ((assignments && assignments.warnings) || []);
  if (warnings.length) items.push({ tone: 'warning', n: warnings.length, text: warnings.length > 1 ? 'points d\'attention dans les affectations' : 'point d\'attention dans les affectations', href: '#/result' });
  if (fleet.ok) {
    const byKind = (fleet.summary && fleet.summary.byKind) || {};
    for (const [kind, tone, one, many] of AGENT_ITEMS) {
      const n = byKind[kind] || 0;
      if (n) items.push({ tone, n, text: (n > 1 ? many : one).replace('{h}', String(fleet.staleHours)), href: '#/agents?filtre=' + kind });
    }
  }
  return items;
}

function actionsCard(review, assignments, fleet) {
  const box = h('section', { class: 'card home-question home-actions', id: 'home-alerts', 'aria-labelledby': 'home-actions-title' }, h('h2', { id: 'home-actions-title', text: 'À traiter' }));
  const items = actionItems(review, assignments, fleet);
  if (!fleet.ok) box.append(unavailable({ text: 'l\'état des postes n\'a pas pu être lu : les anomalies des postes ne sont pas affichées.', onRetry: () => navigate() }));
  if (!items.length) {
    box.append(h('p', { class: 'all-good' }, icon('ok'), h('span', { text: fleet.ok ? 'Tout va bien : rien ne demande votre intervention.' : 'Rien à signaler côté signatures et affectations.' })));
    return box;
  }
  const row = (it) => {
    const content = [h('strong', { class: 'home-action-count', text: String(it.n) }), h('span', { text: it.text }), icon('chevron')];
    return h('li', { class: 'home-action ' + it.tone },
      it.href ? contextLink({ href: it.href, className: 'home-action-link', children: content })
        : h('button', { type: 'button', class: 'home-action-link', onclick: it.onClick }, content));
  };
  // Les trois points les plus importants d'abord ; les autres sur demande.
  box.append(h('ul', { class: 'home-action-list' }, items.slice(0, 3).map(row)));
  if (items.length > 3) {
    box.append(h('details', { class: 'home-more' }, h('summary', { text: plural(items.length - 3, 'autre point', 'autres points') }), h('ul', { class: 'home-action-list' }, items.slice(3).map(row))));
  }
  return box;
}

// --- campagnes en cours et à venir ---

function campaignsCard() {
  const today = isoToday();
  const list = state.rules
    .filter((r) => (r.validFrom || r.validUntil) && (!r.validUntil || r.validUntil >= today))
    .sort((a, b) => String(a.validFrom || '').localeCompare(String(b.validFrom || '')));
  const templates = Object.fromEntries(state.templates.map((t) => [t.id, t.name]));
  const body = list.length
    ? h('ul', { class: 'timeline' }, list.slice(0, 6).map((r) => {
      const started = !r.validFrom || r.validFrom <= today;
      let status;
      if (r.enabled === false) status = badge('Désactivée', 'neutral');
      else if (started) status = badge('En cours', 'ok');
      else {
        const days = daysBetween(today, r.validFrom);
        status = badge(days === 1 ? 'Demain' : 'Dans ' + days + ' jours', 'info');
      }
      const period = r.validFrom && r.validUntil ? 'du ' + frDate(r.validFrom) + ' au ' + frDate(r.validUntil) + ' inclus'
        : r.validFrom ? 'à partir du ' + frDate(r.validFrom) : 'jusqu\'au ' + frDate(r.validUntil) + ' inclus';
      const what = r.action === 'NoSignature' ? 'aucune signature' : (templates[r.templateId] || 'modèle inconnu');
      return h('li', { class: 'timeline-item' },
        h('div', { class: 'timeline-icon' }, icon('calendar')),
        h('div', { class: 'timeline-text' },
          h('div', { class: 'row' }, contextLink({ href: '#/rules?regle=' + encodeURIComponent(r.id), text: r.name || 'Affectation sans nom', className: 'timeline-link' }), status),
          h('p', { class: 'muted small-text', text: targetText(r).replace(/^./, (c) => c.toUpperCase()) + ' reçoit ' + what + ' ' + period + '.' })));
    }))
    : null;
  if (!body) return null; // pas de carte vide : les campagnes se créent dans « Affectations »
  return card({ title: 'Campagnes en cours et à venir', id: 'home-temporary', actions: [contextLink({ href: '#/rules', text: 'Affectations', className: 'button-link' })], body: [body] });
}

// --- premiers pas (tant que tout n'est pas en place) ---

function firstStepsCard(s, fleet, redraw) {
  const demo = new Set(s.stillDemo || []);
  const agents = fleet.ok ? fleet.agents : [];
  const steps = [
    { done: Boolean(s.organizationName), title: 'Indiquer le nom de votre organisation', text: 'Et les informations communes (adresse, site web…).', href: '#/settings' },
    { done: !demo.has('directory'), title: 'Ajouter vos collaborateurs', text: 'Importez un fichier Excel/CSV ou branchez l\'Active Directory.', href: '#/directory' },
    { done: !demo.has('templates'), title: 'Créer votre signature', text: 'Logo, couleurs, informations affichées.', href: '#/templates' },
    { done: !demo.has('rules'), title: 'Choisir qui la reçoit', text: 'Tout le monde, un groupe, une personne, avec ou sans période.', href: '#/rules' },
    { done: (s.lastPublishedVersion || 0) > 0, title: 'Publier', text: 'Les postes reçoivent la nouvelle version automatiquement.', href: '#/publications' },
    { done: agents.some((ag) => ag.appliedVersion > 0), title: 'Installer sur un poste Outlook', text: 'Commencez par votre propre PC.', href: '#/agents' },
  ];
  const doneCount = steps.filter((st) => st.done).length;
  // Guide de démarrage : seulement tant que rien n'est publié.
  if (doneCount === steps.length || (s.lastPublishedVersion || 0) > 0) return null;
  if (storedFlag(HIDE_STEPS_KEY)) {
    return h('p', { class: 'small-text' }, h('button', { type: 'button', class: 'ghost small', onclick: () => { storeFlag(HIDE_STEPS_KEY, false); redraw(); }, text: 'Afficher les premiers pas (' + doneCount + '/' + steps.length + ')' }));
  }
  return card({
    title: 'Premiers pas', id: 'home-first-steps',
    description: doneCount + ' sur ' + steps.length + ' terminés',
    actions: [h('button', { type: 'button', class: 'ghost small', onclick: () => { storeFlag(HIDE_STEPS_KEY, true); redraw(); }, text: 'Masquer' })],
    body: [
      h('div', { class: 'meter', role: 'img', 'aria-label': doneCount + ' étapes terminées sur ' + steps.length }, h('div', { class: 'meter-bar', style: 'width:' + Math.round((doneCount / steps.length) * 100) + '%' })),
      h('ol', { class: 'checklist' }, steps.map((st, i) => h('li', { class: st.done ? 'done' : '' },
        h('span', { class: 'check-mark', 'aria-hidden': 'true' }, st.done ? icon('check') : String(i + 1)),
        h('a', { href: st.href },
          h('span', { class: 'checklist-title', text: st.title }),
          h('span', { class: 'visually-hidden', text: st.done ? ' (terminé)' : ' (à faire)' }),
          h('span', { class: 'muted small-text checklist-text', text: st.text }))))),
    ],
  });
}

export async function renderHome(main) {
  const [, reviewRes, agentsRes, assignmentsRes, publicationsRes] = await Promise.all([
    refreshStatus(), api('GET', '/api/publications/review'), api('GET', '/api/agents'), api('GET', '/api/assignments'), api('GET', '/api/publications'),
  ]);
  const review = reviewRes.ok ? reviewRes.data : null;
  const fleet = agentsRes.ok && agentsRes.data && Array.isArray(agentsRes.data.agents)
    ? { ok: true, agents: agentsRes.data.agents, summary: agentsRes.data.summary, staleHours: (agentsRes.data.settings && agentsRes.data.settings.staleHours) || 24 }
    : { ok: false };
  const assignments = assignmentsRes.ok ? assignmentsRes.data : null;
  const publications = publicationsRes.ok && Array.isArray(publicationsRes.data) ? publicationsRes.data : null;
  const draw = () => {
    const s = state.status || {};
    const extras = [campaignsCard(), firstStepsCard(s, fleet, draw)].filter(Boolean);
    main.replaceChildren(...[
      pageHeader({ title: 'Tableau de bord' }),
      h('div', { class: 'home-questions' }, pendingCard(review, s), lastDiffusionCard(publications, fleet), actionsCard(review, assignments, fleet)),
      extras.length ? h('div', { class: extras.length > 1 ? 'home-grid' : 'stack' }, extras) : null].filter(Boolean));
  };
  draw();
}
