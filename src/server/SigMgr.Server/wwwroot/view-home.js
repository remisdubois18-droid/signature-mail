import {
  state, h, api, refreshStatus, isoToday, frDate, personName,
  icon, badge, pageHeader, card, stat, linkButton, emptyState, relativeTime, frDateTime, partsText, publishNow,
} from './core.js';

// ---------- vue : tableau de bord (écran d'accueil) ----------

const STALE_HOURS = 24; // poste « non vu » au-delà (le chantier Postes rendra ce seuil réglable)
const HIDE_STEPS_KEY = 'sigmgr.accueil.premiersPasMasques';

function storedFlag(key) {
  try { return window.localStorage.getItem(key) === '1'; } catch { return false; }
}

function storeFlag(key, value) {
  try { if (value) window.localStorage.setItem(key, '1'); else window.localStorage.removeItem(key); } catch { /* stockage indisponible : sans conséquence */ }
}

function daysBetween(fromIso, toIso) {
  return Math.round((new Date(toIso + 'T00:00:00') - new Date(fromIso + 'T00:00:00')) / 86400000);
}

function plural(n, one, many) {
  return n + ' ' + (n > 1 ? many : one);
}

function targetText(rule) {
  const t = rule.target || {};
  if (t.kind === 'All') return 'Tout le monde';
  if (t.kind === 'Group') return 'Groupe « ' + (t.value || '?') + ' »';
  const person = state.directory.find((p) => p.email.toLowerCase() === String(t.value || '').toLowerCase());
  return person ? personName(person) : (t.value || 'Une personne');
}

// --- carte « publication » ---

function publicationCard(s) {
  const version = s.lastPublishedVersion || 0;
  let tone; let title; let text;
  if (version === 0) {
    tone = 'warning'; title = 'Rien n\'est encore publié';
    text = 'Vos signatures sont prêtes à être vérifiées. Quand elles vous conviennent, publiez-les : les postes Outlook les recevront automatiquement.';
  } else if (s.hasUnpublishedChanges === true) {
    tone = 'warning'; title = 'Modifications non publiées';
    text = 'Vous avez modifié ' + partsText(s.unpublishedParts) + ' depuis la version ' + version + '. Les postes utilisent encore la version ' + version + ' : publiez pour leur envoyer les changements.';
  } else {
    tone = 'ok'; title = s.hasUnpublishedChanges === false ? 'Tout est publié' : 'Version ' + version + ' publiée';
    text = 'Version ' + version + ' publiée le ' + frDateTime(s.lastPublishedAtUtc) + '. Les postes Outlook reçoivent les signatures automatiquement.';
  }
  return h('section', { class: 'card publish-card ' + tone, 'aria-labelledby': 'home-publish-title' },
    h('div', { class: 'publish-card-icon' }, icon(tone === 'ok' ? 'ok' : 'alert')),
    h('div', { class: 'publish-card-text' },
      h('h2', { id: 'home-publish-title', text: title }),
      h('p', { text })),
    h('div', { class: 'row publish-card-actions' },
      version > 0 ? linkButton({ label: 'Historique', href: '#/publications' }) : linkButton({ label: 'Vérifier qui reçoit quoi', href: '#/result' }),
      h('button', { type: 'button', class: tone === 'ok' ? '' : 'primary', 'data-publish': '', onclick: () => publishNow() }, icon('publish'), h('span', { text: version === 0 ? 'Publier pour la première fois' : 'Publier' }))));
}

// --- alertes ---

function collectAlerts(s, assignments, rulesCheck, agentsData) {
  const alerts = [];
  const a = assignments || {};
  if (a.ok === false) {
    const errors = (a.issues || []).filter((i) => String(i.severity).toLowerCase() === 'error');
    alerts.push({ kind: 'danger', text: plural(errors.length || 1, 'erreur empêche', 'erreurs empêchent') + ' de publier : ' + ((errors[0] && errors[0].message) || 'voir le détail') + '.', href: '#/result', link: 'Voir le détail' });
  }
  for (const w of (a.warnings || []).slice(0, 3)) {
    alerts.push({ kind: 'warning', text: (w.location || w.subject ? (w.location || w.subject) + ' : ' : '') + w.message, href: '#/result', link: 'Qui reçoit quoi' });
  }
  if ((a.warnings || []).length > 3) alerts.push({ kind: 'warning', text: 'Et ' + plural(a.warnings.length - 3, 'autre point d\'attention', 'autres points d\'attention') + '.', href: '#/result', link: 'Tout voir' });
  if (a.ok !== false) {
    const ruleWarnings = ((rulesCheck && rulesCheck.issues) || []).filter((i) => String(i.severity).toLowerCase() !== 'error');
    for (const w of ruleWarnings.slice(0, 2)) alerts.push({ kind: 'warning', text: 'Règles : ' + w.message, href: '#/rules', link: 'Voir les règles' });
  }

  const users = new Set(state.directory.filter((p) => p.enabled !== false && (p.kind || 'User') === 'User').map((p) => p.id));
  const without = (a.rows || []).filter((r) => r.action === 'NoSignature' && users.has(r.personId));
  if (without.length) {
    alerts.push({ kind: 'info', text: plural(without.length, 'adresse de collaborateur n\'aura', 'adresses de collaborateurs n\'auront') + ' aucune signature (' + [...new Set(without.map((r) => r.displayName))].slice(0, 3).join(', ') + (without.length > 3 ? '…' : '') + ').', href: '#/result', link: 'Vérifier' });
  }

  const agents = (agentsData && agentsData.agents) || [];
  const latest = (agentsData && agentsData.latestVersion) || 0;
  // Alertes des postes calculées par la console (écran Postes) : mêmes messages ici et là-bas.
  if (agentsData && agentsData.summary) {
    const flagged = (kind) => agents.filter((ag) => ag.health === kind);
    const describe = (list) => list.slice(0, 3).map((ag) => ag.machine + ' : ' + ((ag.alerts && ag.alerts[0] && ag.alerts[0].message) || 'à vérifier')).join(' ; ') + (list.length > 3 ? '…' : '');
    const failing = flagged('error');
    const watching = agents.filter((ag) => ag.health && ag.health !== 'ok' && ag.health !== 'error');
    if (failing.length) alerts.push({ kind: 'danger', text: plural(failing.length, 'poste en alerte', 'postes en alerte') + ' — ' + describe(failing) + '.', href: '#/agents', link: 'Voir les postes' });
    if (watching.length) alerts.push({ kind: 'warning', text: plural(watching.length, 'poste à surveiller', 'postes à surveiller') + ' — ' + describe(watching) + '.', href: '#/agents', link: 'Voir les postes' });
    return alerts;
  }
  const now = Date.now();
  const stale = agents.filter((ag) => now - new Date(ag.lastSeenUtc).getTime() > STALE_HOURS * 3600000);
  const errors = agents.filter((ag) => (ag.statuses || []).some((st) => st.status === 'Error'));
  const late = agents.filter((ag) => latest > 0 && ag.appliedVersion !== latest && !stale.includes(ag));
  const noOutlook = agents.filter((ag) => !ag.officeVersion);
  if (errors.length) alerts.push({ kind: 'danger', text: plural(errors.length, 'poste signale', 'postes signalent') + ' une erreur d\'installation de la signature.', href: '#/agents', link: 'Voir les postes' });
  if (stale.length) alerts.push({ kind: 'warning', text: plural(stale.length, 'poste ne s\'est pas manifesté', 'postes ne se sont pas manifestés') + ' depuis plus de ' + STALE_HOURS + ' h (' + stale.slice(0, 3).map((ag) => ag.machine).join(', ') + ').', href: '#/agents', link: 'Voir les postes' });
  if (noOutlook.length) alerts.push({ kind: 'warning', text: plural(noOutlook.length, 'poste n\'a', 'postes n\'ont') + ' pas Outlook classique : la signature ne peut pas y être installée.', href: '#/agents', link: 'Voir les postes' });
  if (late.length) alerts.push({ kind: 'info', text: plural(late.length, 'poste n\'a', 'postes n\'ont') + ' pas encore reçu la version ' + latest + ' (cela prend moins d\'une minute quand le poste est allumé).', href: '#/agents', link: 'Voir les postes' });
  return alerts;
}

function alertsCard(alerts) {
  const icons = { danger: 'error', warning: 'alert', info: 'info' };
  const body = alerts.length
    ? h('ul', { class: 'alert-list' }, alerts.map((al) => h('li', { class: 'alert-item ' + al.kind },
      icon(icons[al.kind]),
      h('p', { text: al.text }),
      al.href ? h('a', { href: al.href, class: 'alert-link' }, al.link || 'Voir', icon('chevron')) : null)))
    : h('div', { class: 'all-good' }, icon('ok'), h('div', {}, h('strong', { text: 'Aucune alerte' }), h('p', { class: 'muted', text: 'Signatures, règles et postes : tout fonctionne.' })));
  const dangerCount = alerts.filter((al) => al.kind === 'danger').length;
  return card({
    title: 'Alertes',
    id: 'home-alerts',
    actions: alerts.length ? [badge(plural(alerts.length, 'point', 'points'), dangerCount ? 'danger' : 'warning')] : [],
    body: [body],
  });
}

// --- signatures temporaires ---

function temporaryCard() {
  const today = isoToday();
  const list = state.rules
    .filter((r) => (r.validFrom || r.validUntil) && (!r.validUntil || r.validUntil >= today))
    .sort((a, b) => String(a.validFrom || '').localeCompare(String(b.validFrom || '')));
  const templates = Object.fromEntries(state.templates.map((t) => [t.id, t.name]));
  const body = list.length
    ? h('ul', { class: 'timeline' }, list.map((r) => {
      const started = !r.validFrom || r.validFrom <= today;
      let status;
      if (r.enabled === false) status = badge('Désactivée', 'neutral');
      else if (started) status = badge('En cours', 'ok');
      else {
        const days = daysBetween(today, r.validFrom);
        status = badge(days === 1 ? 'Demain' : 'Dans ' + days + ' jours', 'info');
      }
      const period = r.validFrom && r.validUntil ? 'Du ' + frDate(r.validFrom) + ' au ' + frDate(r.validUntil)
        : r.validFrom ? 'À partir du ' + frDate(r.validFrom) : 'Jusqu\'au ' + frDate(r.validUntil);
      return h('li', { class: 'timeline-item' },
        h('div', { class: 'timeline-icon' }, icon('calendar')),
        h('div', { class: 'timeline-text' },
          h('div', { class: 'row' }, h('strong', { text: r.name || 'Règle sans nom' }), status),
          h('p', { class: 'muted small-text', text: period + ' · ' + targetText(r) + ' · ' + (r.action === 'NoSignature' ? 'aucune signature' : (templates[r.templateId] || 'modèle inconnu')) })));
    }))
    : emptyState({ icon: 'calendar', title: 'Aucune signature temporaire prévue', text: 'Salon, congés, campagne : créez une règle avec une période, la signature habituelle revient toute seule ensuite.' });
  return card({ title: 'Signatures temporaires', description: 'En cours et à venir', id: 'home-temporary', actions: [linkButton({ label: 'Gérer', href: '#/rules' })], body: [body] });
}

// --- postes ---

function agentsCard(agentsData) {
  const agents = (agentsData && agentsData.agents) || [];
  const latest = (agentsData && agentsData.latestVersion) || 0;
  if (!agents.length) {
    return card({
      title: 'Postes Outlook', id: 'home-agents',
      body: [emptyState({ icon: 'computer', title: 'Aucun poste connecté', text: 'Installez l\'agent sur un PC pour que la signature arrive dans Outlook.', action: linkButton({ label: 'Essayer dans mon Outlook', href: '#/agents', kind: 'primary' }) })],
    });
  }
  const now = Date.now();
  const staleHours = (agentsData && agentsData.settings && agentsData.settings.staleHours) || STALE_HOURS;
  const stale = (ag) => now - new Date(ag.lastSeenUtc).getTime() > staleHours * 3600000;
  const upToDate = agents.filter((ag) => latest > 0 && ag.appliedVersion === latest).length;
  const recent = agents.slice().sort((x, y) => new Date(y.lastSeenUtc) - new Date(x.lastSeenUtc)).slice(0, 4);
  return card({
    title: 'Postes Outlook', id: 'home-agents',
    actions: [linkButton({ label: 'Tous les postes', href: '#/agents' })],
    body: [
      h('div', { class: 'meter', role: 'img', 'aria-label': upToDate + ' poste(s) à jour sur ' + agents.length },
        h('div', { class: 'meter-bar', style: 'width:' + Math.round((upToDate / agents.length) * 100) + '%' })),
      h('p', { class: 'small-text muted', text: upToDate + ' à jour sur ' + plural(agents.length, 'poste', 'postes') + (latest ? ' (version ' + latest + ')' : '') }),
      h('ul', { class: 'agent-list' }, recent.map((ag) => {
        const kind = stale(ag) ? badge('Non vu', 'warning') : latest > 0 && ag.appliedVersion === latest ? badge('À jour', 'ok') : badge(latest ? 'En attente' : 'Rien de publié', 'neutral');
        return h('li', {},
          h('div', { class: 'agent-name' }, icon('computer'), h('div', {}, h('strong', { text: ag.machine }), h('div', { class: 'muted small-text', text: (ag.user || '') + ' · ' + relativeTime(ag.lastSeenUtc) }))),
          kind);
      })),
    ],
  });
}

// --- premiers pas ---

function firstStepsCard(s, agentsData, redraw) {
  const demo = new Set(s.stillDemo || []);
  const agents = (agentsData && agentsData.agents) || [];
  const steps = [
    { done: Boolean(s.organizationName), title: 'Indiquer le nom de votre organisation', text: 'Et les informations communes (adresse, site web…).', href: '#/settings' },
    { done: !demo.has('directory'), title: 'Ajouter vos collaborateurs', text: 'Importez un fichier Excel/CSV dans l\'annuaire.', href: '#/directory' },
    { done: !demo.has('templates'), title: 'Personnaliser votre signature', text: 'Logo, couleurs, informations affichées.', href: '#/templates' },
    { done: !demo.has('rules'), title: 'Choisir qui reçoit quelle signature', text: 'Par groupe, par personne, avec ou sans période.', href: '#/rules' },
    { done: (s.lastPublishedVersion || 0) > 0, title: 'Publier', text: 'Les postes reçoivent la nouvelle version automatiquement.', href: '#/publications' },
    { done: agents.some((ag) => ag.appliedVersion > 0), title: 'Installer sur un poste Outlook', text: 'Commencez par votre propre PC.', href: '#/agents' },
  ];
  const doneCount = steps.filter((st) => st.done).length;
  if (storedFlag(HIDE_STEPS_KEY)) {
    return h('p', { class: 'small-text' }, h('button', { type: 'button', class: 'ghost small', onclick: () => { storeFlag(HIDE_STEPS_KEY, false); redraw(); }, text: 'Afficher les premiers pas (' + doneCount + '/' + steps.length + ')' }));
  }
  return card({
    title: 'Premiers pas', id: 'home-first-steps',
    description: doneCount === steps.length ? 'Tout est en place. Bravo !' : doneCount + ' sur ' + steps.length + ' terminés',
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

function quickActions() {
  const actions = [
    ['template', 'Modifier une signature', '#/templates'],
    ['rules', 'Ajouter une règle', '#/rules'],
    ['people', 'Mettre à jour l\'annuaire', '#/directory'],
    ['result', 'Voir qui reçoit quoi', '#/result'],
    ['computer', 'Installer dans mon Outlook', '#/agents'],
    ['settings', 'Paramètres', '#/settings'],
  ];
  return card({
    title: 'Actions rapides', id: 'home-actions',
    body: [h('div', { class: 'quick-actions' }, actions.map(([ic, label, href]) => h('a', { class: 'quick-action', href }, h('span', { class: 'quick-icon' }, icon(ic)), h('span', { text: label }))))],
  });
}

export async function renderHome(main) {
  const [, agents, assignments, rulesCheck] = await Promise.all([
    refreshStatus(), api('GET', '/api/agents'), api('GET', '/api/assignments'), api('GET', '/api/rules'),
  ]);
  const agentsData = agents.ok ? agents.data : null;
  const draw = () => {
    const s = state.status || {};
    const people = state.directory.filter((p) => p.enabled !== false);
    const users = people.filter((p) => (p.kind || 'User') === 'User');
    const activeRules = state.rules.filter((r) => r.enabled !== false);
    const agentList = (agentsData && agentsData.agents) || [];
    const latest = (agentsData && agentsData.latestVersion) || 0;
    const upToDate = agentList.filter((ag) => latest > 0 && ag.appliedVersion === latest).length;
    const alerts = collectAlerts(s, assignments.data, rulesCheck.data, agentsData);

    main.replaceChildren(
      pageHeader({
        title: s.organizationName ? 'Tableau de bord — ' + s.organizationName : 'Tableau de bord',
        description: 'L\'essentiel en un coup d\'œil : ce qui est publié, ce qui demande votre attention et les prochaines étapes.',
      }),
      publicationCard(s),
      h('div', { class: 'stats home-stats' },
        stat({ label: 'Personnes', value: users.length, hint: plural(people.length - users.length, 'boîte partagée ou compte technique', 'boîtes partagées ou comptes techniques'), href: '#/directory', icon: 'people' }),
        stat({ label: 'Modèles de signature', value: state.templates.length, hint: 'Mise en page des signatures', href: '#/templates', icon: 'template' }),
        stat({ label: 'Règles actives', value: activeRules.length, hint: state.rules.length > activeRules.length ? plural(state.rules.length - activeRules.length, 'règle désactivée', 'règles désactivées') : 'Qui reçoit quelle signature', href: '#/rules', icon: 'rules' }),
        stat({ label: 'Postes à jour', value: agentList.length ? upToDate + ' / ' + agentList.length : '0', hint: agentList.length ? 'Version ' + (latest || '—') : 'Aucun poste connecté', href: '#/agents', icon: 'computer', tone: agentList.length && upToDate === agentList.length ? 'ok' : agentList.length ? 'warning' : '' })),
      h('div', { class: 'home-grid' },
        h('div', { class: 'home-main stack' }, alertsCard(alerts), temporaryCard(), quickActions()),
        h('div', { class: 'home-side stack' }, firstStepsCard(s, agentsData, draw), agentsCard(agentsData))));
  };
  draw();
}
