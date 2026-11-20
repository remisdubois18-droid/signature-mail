import { state, h, api, toast, personName, refreshStatus, loadAll, groupsFromDirectory, confirmDialog, session, lastContactText, momentText, unavailable, routeHref, contextLink } from './core.js';

// ---------- vue : postes (agent Outlook) ----------

const ACCOUNT_STATES = {
  Installed: { label: 'Signature installée', kind: 'ok' },
  NoSignature: { label: 'Aucune signature (règle)', kind: 'neutral' },
  Unknown: { label: 'Inconnu de l\'annuaire', kind: 'warning' },
  Error: { label: 'Erreur', kind: 'warning' },
};

// « Essayer dans votre Outlook » : parcours guidé en 3 étapes (agent détecté, signature choisie, Outlook rouvert).
const trialForm = { mode: null, name: '', title: '', company: '', phone: '', person: '', busy: false, submittedAt: 0, account: null };

function knownAddress(address) {
  const a = (address || '').toLowerCase();
  return state.directory.some((p) => p.email.toLowerCase() === a || (p.aliases || []).some((x) => x.toLowerCase() === a));
}

function trialCard(data, redraw) {
  const { latestVersion, agents, mappings } = data;
  const settings = data.settings || { hideOtherSignatures: false };
  const people = state.directory.filter((p) => p.enabled !== false && (p.kind || 'User') === 'User');
  const agent = agents.slice().sort((a, b) => new Date(b.lastSeenUtc) - new Date(a.lastSeenUtc))[0];
  const connected = Boolean(agent) && (Date.now() - new Date(agent.lastSeenUtc).getTime()) < 150000;
  const account = agent && agent.accounts.length ? agent.accounts[0] : null;
  const status = agent && account ? (agent.statuses || []).find((s) => s.account === account) : null;
  const installed = Boolean(agent) && latestVersion > 0 && agent.appliedVersion === latestVersion && Boolean(status) && status.status === 'Installed';
  const pending = !installed && trialForm.submittedAt > 0 && Date.now() - trialForm.submittedAt < 180000;

  // Valeurs proposées : la fiche existante de cette adresse, ou la personne déjà associée.
  if (account && trialForm.account !== account) {
    trialForm.account = account;
    const mine = state.directory.find((p) => p.email.toLowerCase() === account.toLowerCase());
    const mapped = mappings[account] || mappings[account.toLowerCase()];
    trialForm.mode = mapped ? 'example' : 'me';
    trialForm.person = mapped || (people[0] && people[0].email) || '';
    if (mine && mine.fields) {
      trialForm.name = mine.fields.displayName || '';
      trialForm.title = mine.fields.jobTitle || '';
      trialForm.company = mine.fields.company || '';
      trialForm.phone = mine.fields.telephone || '';
    }
  }

  const step = (n, title, done, current, ...content) => h('li', { class: 'trial-step' + (done ? ' done' : '') + (current ? ' current' : '') },
    h('div', { class: 'trial-num', text: done ? '✓' : String(n) }),
    h('div', { class: 'stack trial-body' }, h('h3', { text: title }), ...content));

  const input = (key, label, placeholder, required) => {
    const el = h('input', { type: 'text', value: trialForm[key], placeholder, id: 'trial-' + key, required: required || undefined });
    el.addEventListener('input', () => { trialForm[key] = el.value; });
    return h('div', {}, h('label', { for: 'trial-' + key, text: label }), el);
  };

  async function install() {
    if (trialForm.mode === 'me' && !trialForm.name.trim()) { toast('Indiquez votre nom et prénom.', true); return; }
    trialForm.busy = true;
    redraw(true);
    const others = agent.accounts.filter((a) => a !== account);
    let r;
    if (trialForm.mode === 'me') {
      r = await api('POST', '/api/directory/person', { email: account, displayName: trialForm.name, jobTitle: trialForm.title, company: trialForm.company, telephone: trialForm.phone });
      for (const other of others.filter((a) => !knownAddress(a))) {
        if (r.ok) r = await api('PUT', '/api/agents/mappings', { account: other, address: account });
      }
    } else {
      r = { ok: true };
      for (const a of agent.accounts) {
        if (r.ok) r = await api('PUT', '/api/agents/mappings', { account: a, address: trialForm.person });
      }
    }
    if (r.ok) r = await api('POST', '/api/publish');
    trialForm.busy = false;
    if (!r.ok) {
      const issues = (r.data && r.data.issues) || [];
      toast(((r.data && r.data.message) || 'Installation impossible.') + (issues.length ? ' ' + issues[0].message : ''), true);
      redraw(true);
      return;
    }
    trialForm.submittedAt = Date.now();
    await loadAll();
    await refreshStatus();
    toast('C\'est parti : la signature arrive dans votre Outlook dans une dizaine de secondes.');
    redraw(true);
  }

  let chooser;
  if (!connected) {
    chooser = [];
  } else if (!agent.officeVersion) {
    chooser = [h('p', { class: 'warning-box', text: 'Outlook classique est introuvable sur ce PC : l\'agent ne peut rien installer. (Le nouvel Outlook et Outlook sur le web ne sont pas encore pris en charge.)' })];
  } else if (!account) {
    chooser = [h('p', { class: 'warning-box', text: 'Aucun compte de messagerie trouvé dans Outlook. Ouvrez Outlook une fois avec votre compte, puis fermez et relancez l\'agent.' })];
  } else {
    const modeChoice = (value, label) => {
      const radio = h('input', { type: 'radio', name: 'trial-mode', value, checked: trialForm.mode === value });
      radio.addEventListener('change', () => { trialForm.mode = value; redraw(true); });
      return h('label', { class: 'check' }, radio, label);
    };
    const select = h('select', { 'aria-label': 'Personne de l\'exemple' }, people.map((p) => h('option', { value: p.email, text: personName(p) })));
    select.value = trialForm.person;
    select.addEventListener('change', () => { trialForm.person = select.value; });
    chooser = [
      h('p', {}, 'Adresse trouvée dans votre Outlook : ', h('strong', { text: account }), ' — vous n\'avez rien à taper.'),
      h('div', { class: 'row' }, modeChoice('me', 'Avec mon nom'), modeChoice('example', 'Avec la signature d\'une personne de l\'exemple')),
      trialForm.mode === 'me'
        ? h('div', { class: 'grid-fields' }, input('name', 'Nom et prénom', 'Marie Durand', true), input('title', 'Fonction (facultatif)', 'Directrice commerciale'),
          input('company', 'Société (facultatif)', 'Ma Société'), input('phone', 'Téléphone (facultatif)', '06 12 34 56 78'))
        : h('div', {}, h('label', { text: 'Personne' }), select),
      h('div', { class: 'row' },
        h('button', { type: 'button', class: 'primary', id: 'trial-install', disabled: trialForm.busy || undefined, onclick: install, text: trialForm.busy ? 'Installation…' : 'Installer dans mon Outlook' }),
        h('span', { class: 'muted small-text', text: 'Utilise le modèle « Signature classique » (avec votre logo si vous l\'avez ajouté). Après une modification de modèle, cliquez de nouveau ici.' })),
    ];
  }

  return h('div', { class: 'card stack' },
    h('h2', { text: 'Essayer dans votre Outlook' }),
    h('p', { class: 'muted', text: 'Trois étapes ; cette page se met à jour toute seule. Votre signature actuelle n\'est pas effacée.' }),
    h('ol', { class: 'trial-steps' },
      step(1, 'Lancer l\'agent', connected, !connected,
        connected
          ? h('p', { class: 'ok-text', text: 'Agent connecté (' + agent.machine + ').' })
          : h('div', { class: 'stack' },
            h('p', { text: 'Dans le dossier où se trouve SignatureManager.exe, double-cliquez sur SignatureManagerAgent.exe. Si Windows affiche un avertissement : « Informations complémentaires » puis « Exécuter quand même ». Une fenêtre noire s\'ouvre : laissez-la ouverte.' }),
            h('p', { class: 'muted', text: 'En attente de l\'agent…' }))),
      step(2, 'Choisir la signature', installed, connected && !installed && !pending, ...chooser),
      step(3, 'Rouvrir Outlook', false, installed || pending,
        installed
          ? h('div', { class: 'stack' },
            h('p', { class: 'ok-box', text: 'Signature installée dans votre Outlook. Fermez complètement Outlook, rouvrez-le, puis cliquez sur « Nouveau message » : la signature est en bas. Elle est aussi utilisée pour les réponses.' }),
            h('ul', { class: 'steps muted' },
              h('li', { text: 'Essayez de la modifier (Fichier → Options → Courrier → Signatures, « Signature Manager ») : quelques secondes après, elle est remise en place.' }),
              h('li', { text: 'Pour que l\'agent démarre tout seul avec Windows, sans fenêtre noire : double-cliquez sur « Installer l\'agent » dans le dossier. Vous pourrez ensuite fermer la fenêtre noire de l\'agent.' }),
              h('li', { text: 'Pour tout retirer : double-cliquez sur « Retirer la signature Outlook » dans le dossier (il arrête l\'agent), puis rouvrez Outlook.' })),
            strictToggle(settings, redraw))
          : pending
            ? h('p', { text: 'Installation en cours : l\'agent récupère la signature (une dizaine de secondes)…' })
            : h('p', { class: 'muted', text: 'Après l\'étape 2.' }))));
}

// Mode strict : l'agent retire de la liste d'Outlook les autres signatures (mises de côté, jamais effacées).
function strictToggle(settings, redraw) {
  const box = h('input', { type: 'checkbox', id: 'strict-mode', checked: Boolean(settings.hideOtherSignatures) });
  box.addEventListener('change', async () => {
    const r = await api('PUT', '/api/agents/settings', { hideOtherSignatures: box.checked });
    toast(!r.ok ? 'Réglage impossible.' : box.checked
      ? 'Mode strict activé : dans quelques secondes, vos autres signatures disparaissent de la liste d\'Outlook et la signature est contrôlée à chaque envoi (rouvrez Outlook).'
      : 'Mode strict désactivé : vos autres signatures reviennent dans Outlook dans quelques secondes (rouvrez Outlook).', !r.ok);
    redraw(true);
  });
  return h('div', { class: 'strict-box stack' },
    h('label', { class: 'check', for: 'strict-mode' }, box, h('strong', { text: 'Mode strict : signature imposée dans Outlook' })),
    h('ul', { class: 'steps muted small-text' },
      h('li', { text: 'On ne peut plus choisir une autre signature : vos autres signatures sont retirées de la liste d\'Outlook. Elles ne sont pas effacées : elles sont mises de côté et reviennent quand vous décochez cette case ou retirez l\'agent.' }),
      h('li', { text: 'Si quelqu\'un efface la signature dans un message (ou la remplace), elle est remise au moment de l\'envoi. Il faut que l\'agent tourne : fenêtre noire ouverte, ou agent installé (« Installer l\'agent »).' })));
}

// ---------- parc de postes : alertes, tableau (recherche, filtres, tri), fiche d'un poste, réglages ----------

const HEALTH_RANK = { error: 2, warning: 1, ok: 0 };

const ALERT_KINDS = {
  Refused: { one: 'poste qui refuse les publications de la console (à réinstaller)', many: 'postes qui refusent les publications de la console (à réinstaller)' },
  Stale: { one: 'poste sans nouvelles depuis plus de {h} h', many: 'postes sans nouvelles depuis plus de {h} h' },
  SendCheck: { one: 'poste où le contrôle à l\'envoi est indisponible', many: 'postes où le contrôle à l\'envoi est indisponible' },
  Error: { one: 'poste en erreur', many: 'postes en erreur' },
  Outdated: { one: 'poste en retard sur la dernière publication', many: 'postes en retard sur la dernière publication' },
  UnknownAccount: { one: 'poste avec un compte absent de l\'annuaire (sans signature)', many: 'postes avec un compte absent de l\'annuaire (sans signature)' },
  NoOutlook: { one: 'poste sans Outlook classique', many: 'postes sans Outlook classique' },
  NoAccount: { one: 'poste sans compte de messagerie dans Outlook', many: 'postes sans compte de messagerie dans Outlook' },
};

const FILTERS = [
  ['all', 'Tous les postes'],
  ['alerts', 'Avec une alerte'],
  ['ok', 'Sans alerte'],
  ['Stale', 'Sans nouvelles'],
  ['Outdated', 'En retard de version'],
  ['Refused', 'Publications refusées'],
  ['Error', 'En erreur'],
  ['SendCheck', 'Contrôle à l\'envoi indisponible'],
  ['UnknownAccount', 'Compte absent de l\'annuaire'],
  ['NoOutlook', 'Sans Outlook classique'],
  ['NoAccount', 'Sans compte de messagerie'],
  ['strict', 'Mode strict'],
];

const SEND_CHECK = {
  Active: { label: 'Actif', kind: 'ok' },
  Waiting: { label: 'En attente d\'Outlook', kind: 'neutral' },
  Unavailable: { label: 'Indisponible', kind: 'error' },
  Inactive: { label: 'Non demandé', kind: 'neutral' },
};

// Réglages d'affichage conservés pendant la session (retour depuis une fiche).
const fleet = { query: '', filter: 'all', sort: 'health', dir: -1, showAll: false };
const PAGE = 200;

// Versions de registre d'Outlook (Office 2016, 2019, 2021, 2024 et Microsoft 365 partagent « 16.0 »).
function officeLabel(version) {
  if (!version) return { short: 'Introuvable', long: 'Outlook classique introuvable sur ce poste' };
  const known = { '16.0': '2016 ou plus récent', '15.0': '2013', '14.0': '2010', '12.0': '2007' };
  const name = known[version];
  return name
    ? { short: version === '16.0' ? '2016 et +' : name, long: 'Outlook ' + name + ' (registre ' + version + ')' + (version === '16.0' ? ' : 2016, 2019, 2021, 2024 ou Microsoft 365' : '') }
    : { short: 'registre ' + version, long: 'Outlook (registre ' + version + ')' };
}

function ago(iso, skew) {
  const seconds = Math.max(0, Math.round((Date.now() - skew - new Date(iso).getTime()) / 1000));
  if (seconds < 60) return 'il y a ' + seconds + ' s';
  if (seconds < 3600) return 'il y a ' + Math.round(seconds / 60) + ' min';
  if (seconds < 172800) return 'il y a ' + Math.round(seconds / 3600) + ' h';
  return 'il y a ' + Math.round(seconds / 86400) + ' jours';
}

function frDateTime(iso) {
  return new Date(iso).toLocaleString('fr-FR', { dateStyle: 'short', timeStyle: 'short' });
}

function signatureState(agent) {
  const statuses = agent.statuses || [];
  if (!agent.officeVersion) return { label: 'Outlook absent', kind: 'warning', rank: 1 };
  if (!agent.accounts.length) return { label: 'Aucun compte', kind: 'warning', rank: 1 };
  if (!statuses.length) return { label: 'En attente', kind: 'neutral', rank: 2 };
  const count = (s) => statuses.filter((x) => x.status === s).length;
  if (count('Error')) return { label: 'Erreur', kind: 'error', rank: 0 };
  if (count('Unknown')) return { label: count('Unknown') + ' sans signature', kind: 'warning', rank: 1 };
  if (count('Installed')) return { label: 'Installée', kind: 'ok', rank: 4 };
  return { label: 'Aucune (règle)', kind: 'neutral', rank: 3 };
}

function versionState(agent, latest) {
  if (latest === 0) return { label: 'Rien de publié', kind: 'neutral', title: 'Aucune version n\'a encore été publiée : aucun poste ne peut être à jour.' };
  if (agent.appliedVersion > 0 && agent.appliedVersion >= latest) return { label: 'À jour (' + agent.appliedVersion + ')', kind: 'ok', title: 'Le poste déclare avoir appliqué la version ' + agent.appliedVersion + ' (dernière publiée : ' + latest + ')' };
  const late = (agent.alerts || []).some((a) => a.kind === 'Outdated');
  return { label: (agent.appliedVersion || 'aucune') + ' → ' + latest, kind: late ? 'warning' : 'neutral',
    title: (agent.appliedVersion ? 'Version ' + agent.appliedVersion + ' appliquée' : 'Aucune version appliquée') + ', version ' + latest + ' publiée' + (late ? '' : ' : en cours de récupération') };
}

function sendCheckState(agent) {
  if (!agent.sendCheck) return { label: 'Inconnu', kind: 'neutral', detail: agent.agentVersion ? 'pas encore de compte rendu' : 'agent trop ancien pour l\'indiquer' };
  const info = SEND_CHECK[agent.sendCheck.state] || { label: agent.sendCheck.state, kind: 'neutral' };
  return { ...info, detail: agent.sendCheck.detail };
}

function strictText(agent) {
  const pending = agent.strictMode !== null && agent.strictMode !== undefined && agent.strictMode !== agent.strictExpected;
  return { label: agent.strictExpected ? 'Oui' : 'Non', detail: agent.strictReason + (pending ? ' — en cours d\'application' : '') };
}

const pill = (info, extra) => h('span', { class: 'pill ' + info.kind, text: info.label, title: extra || undefined });

const COLUMNS = [
  { key: 'health', label: 'État', value: (a) => HEALTH_RANK[a.health] || 0 },
  { key: 'machine', label: 'Poste', value: (a) => (a.machine + ' ' + a.user).toLowerCase() },
  { key: 'accounts', label: 'Comptes', value: (a) => (a.accounts[0] || '').toLowerCase() },
  { key: 'outlook', label: 'Outlook', value: (a) => a.officeVersion || '' },
  { key: 'signature', label: 'Signature', value: (a) => signatureState(a).rank },
  { key: 'version', label: 'Version', value: (a) => a.appliedVersion },
  { key: 'strict', label: 'Mode strict', value: (a) => (a.strictExpected ? 1 : 0) },
  { key: 'sendcheck', label: 'Contrôle à l\'envoi', value: (a) => (a.sendCheck ? a.sendCheck.state : '') },
  { key: 'agent', label: 'Agent', value: (a) => a.agentVersion || '' },
  { key: 'seen', label: 'Dernier contact', value: (a) => new Date(a.lastSeenUtc).getTime() },
];

function matches(agent, query, filter) {
  const kinds = (agent.alerts || []).map((a) => a.kind);
  if (filter === 'alerts' && agent.health === 'ok') return false;
  if (filter === 'ok' && agent.health !== 'ok') return false;
  if (filter === 'strict' && !agent.strictExpected) return false;
  if (ALERT_KINDS[filter] && !kinds.includes(filter)) return false;
  if (!query) return true;
  const haystack = [agent.machine, agent.user, agent.agentVersion || '', ...agent.accounts, ...(agent.persons || [])].join(' ').toLowerCase();
  return query.toLowerCase().split(/\s+/).filter(Boolean).every((word) => haystack.includes(word));
}

function sortAgents(agents) {
  const column = COLUMNS.find((c) => c.key === fleet.sort) || COLUMNS[0];
  const byName = (a, b) => (a.machine + a.user).localeCompare(b.machine + b.user, 'fr');
  return agents.slice().sort((a, b) => {
    const x = column.value(a);
    const y = column.value(b);
    const order = typeof x === 'string' ? x.localeCompare(y, 'fr') : x - y;
    return order !== 0 ? order * fleet.dir : byName(a, b);
  });
}

// Alertes en tête : un bouton par type d'alerte, qui filtre le tableau.
function alertsCard(data, apply) {
  const byKind = data.summary.byKind || {};
  const kinds = Object.keys(ALERT_KINDS).filter((k) => byKind[k]);
  if (!kinds.length) {
    return h('div', { class: 'ok-box', id: 'fleet-alerts', text: data.agents.length ? 'Aucune alerte : tous les postes vont bien.' : 'Aucun poste pour l\'instant.' });
  }
  return h('div', { class: 'card stack fleet-alerts', id: 'fleet-alerts', role: 'region', 'aria-label': 'Alertes' },
    h('h2', { text: 'À traiter (' + data.summary.withAlerts + (data.summary.withAlerts > 1 ? ' postes)' : ' poste)') }),
    h('ul', { class: 'fleet-alert-list' }, kinds.map((kind) => {
      const n = byKind[kind];
      const text = (n > 1 ? ALERT_KINDS[kind].many : ALERT_KINDS[kind].one).replace('{h}', String(data.settings.staleHours));
      const severe = ['Refused', 'Stale', 'SendCheck', 'Error'].includes(kind);
      return h('li', { class: severe ? 'error' : 'warning' },
        h('button', { type: 'button', class: 'link-button', 'data-kind': kind, onclick: () => apply(kind), text: n + ' ' + text }));
    })));
}

function tiles(data) {
  const s = data.summary;
  const tile = (value, label, kind) => h('div', { class: 'fleet-tile' + (kind ? ' ' + kind : '') }, h('strong', { text: String(value) }), h('span', { text: label }));
  const latest = data.latestVersion || 0;
  return h('div', { class: 'fleet-tiles' },
    tile(s.total, s.total > 1 ? 'postes connus' : 'poste connu'),
    latest ? tile((s.upToDate || 0) + ' / ' + s.total, 'ont signalé la version ' + latest, s.upToDate === s.total ? 'ok' : 'warning') : tile('—', 'rien de publié : aucun poste à jour'),
    tile(s.ok, 'sans alerte', s.ok === s.total ? 'ok' : ''),
    tile(s.withAlerts, 'avec une alerte', s.errors ? 'error' : s.withAlerts ? 'warning' : ''),
    tile(s.strict, 'en mode strict'),
    tile(s.sendCheckActive, 'contrôle à l\'envoi actif'));
}

function fleetTable(data, skew, onSort) {
  const latest = data.latestVersion;
  const shown = sortAgents(data.agents.filter((a) => matches(a, fleet.query, fleet.filter)));
  const rows = (fleet.showAll ? shown : shown.slice(0, PAGE)).map((agent) => {
    const office = officeLabel(agent.officeVersion);
    const strict = strictText(agent);
    const check = sendCheckState(agent);
    const alerts = agent.alerts || [];
    const link = h('a', { href: '#/agents/' + agent.agentId, class: 'fleet-link', text: agent.machine + ' — ' + agent.user });
    return h('tr', { class: 'health-' + agent.health, 'data-agent': agent.agentId },
      h('td', {}, pill(agent.health === 'ok' ? { label: 'OK', kind: 'ok' } : { label: agent.health === 'error' ? 'Alerte' : 'Attention', kind: agent.health === 'error' ? 'error' : 'warning' }, alerts.map((a) => a.message).join('\n'))),
      h('td', {}, link, alerts.length ? h('div', { class: 'small-text fleet-alert-text', text: alerts[0].message + (alerts.length > 1 ? ' (+' + (alerts.length - 1) + ')' : '') }) : ''),
      h('td', {}, agent.accounts.length ? h('span', { text: agent.accounts[0] }) : h('span', { class: 'muted', text: 'aucun' }),
        agent.accounts.length > 1 ? h('div', { class: 'muted small-text', text: '+ ' + (agent.accounts.length - 1) + ' autre(s)' }) : ''),
      h('td', { title: office.long, text: office.short }),
      h('td', {}, pill(signatureState(agent))),
      h('td', {}, pill(versionState(agent, latest), versionState(agent, latest).title)),
      h('td', { title: strict.detail }, h('span', { text: strict.label }), agent.strictReason !== 'réglage par défaut' || strict.detail !== agent.strictReason ? h('div', { class: 'muted small-text', text: strict.detail }) : ''),
      h('td', { title: check.detail || '' }, pill(check)),
      h('td', { text: agent.agentVersion || '—', title: agent.agentVersion ? '' : 'agent ancien : version non transmise' }),
      h('td', { title: frDateTime(agent.lastSeenUtc), text: ago(agent.lastSeenUtc, skew) }));
  });
  const head = h('tr', {}, COLUMNS.map((c) => {
    const active = fleet.sort === c.key;
    return h('th', { 'aria-sort': active ? (fleet.dir > 0 ? 'ascending' : 'descending') : 'none' },
      h('button', { type: 'button', class: 'sort-button', 'data-sort': c.key, onclick: () => onSort(c.key), text: c.label + (active ? (fleet.dir > 0 ? ' ▲' : ' ▼') : '') }));
  }));
  const parts = [
    h('p', { class: 'muted small-text', id: 'fleet-count', 'aria-live': 'polite', text: shown.length + ' poste(s) affiché(s) sur ' + data.agents.length + '.' }),
    h('div', { class: 'table-wrap' }, h('table', { class: 'fleet-table', 'aria-label': 'Postes équipés de l\'agent' }, h('thead', {}, head),
      h('tbody', {}, rows.length ? rows : h('tr', {}, h('td', { colspan: COLUMNS.length, class: 'empty', text: 'Aucun poste ne correspond à la recherche.' }))))),
  ];
  if (!fleet.showAll && shown.length > PAGE) {
    parts.push(h('button', { type: 'button', onclick: () => { fleet.showAll = true; onSort(null); }, text: 'Afficher les ' + shown.length + ' postes' }));
  }
  return parts;
}

// Export du tableau (Excel) : séparateur « ; », BOM UTF-8 ; une cellule ne commence jamais par = + - @ (formule).
function exportCsv(data) {
  const cell = (value) => {
    let text = String(value === null || value === undefined ? '' : value).replace(/\r?\n/g, ' ');
    if (/^[=+\-@\t\r]/.test(text)) text = '\'' + text;
    return /[;"]/.test(text) ? '"' + text.replace(/"/g, '""') + '"' : text;
  };
  const header = ['Poste', 'Utilisateur', 'Comptes Outlook', 'Outlook', 'Signature', 'Version appliquée', 'Dernière version publiée', 'Mode strict', 'Raison', 'Contrôle à l\'envoi', 'Version de l\'agent', 'Dernier contact', 'Alertes'];
  const lines = [header.map(cell).join(';')];
  for (const a of sortAgents(data.agents.filter((x) => matches(x, fleet.query, fleet.filter)))) {
    lines.push([a.machine, a.user, a.accounts.join(', '), officeLabel(a.officeVersion).short, signatureState(a).label, a.appliedVersion, data.latestVersion,
      a.strictExpected ? 'oui' : 'non', a.strictReason, sendCheckState(a).label, a.agentVersion || '', frDateTime(a.lastSeenUtc),
      (a.alerts || []).map((x) => x.message).join(' | ')].map(cell).join(';'));
  }
  const blob = new Blob(['﻿' + lines.join('\r\n') + '\r\n'], { type: 'text/csv;charset=utf-8' });
  const link = h('a', { href: URL.createObjectURL(blob), download: 'postes.csv' });
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}

// Réglages des postes : délai d'alerte, mode strict par défaut et par groupe.
function settingsCard(settings, onSaved) {
  const draft = { staleHours: settings.staleHours, hideOtherSignatures: settings.hideOtherSignatures, groups: (settings.groups || []).map((g) => ({ ...g })) };
  const box = h('div', { class: 'stack' });
  const draw = () => {
    const hours = h('input', { type: 'number', id: 'stale-hours', min: '1', max: '720', step: '1', value: String(draft.staleHours), class: 'narrow-input' });
    hours.addEventListener('input', () => { draft.staleHours = Number(hours.value); });
    const def = h('input', { type: 'checkbox', id: 'strict-default', checked: draft.hideOtherSignatures });
    def.addEventListener('change', () => { draft.hideOtherSignatures = def.checked; });
    const modeSelect = (value, label, onChange) => {
      const select = h('select', { 'aria-label': label }, h('option', { value: 'on', text: 'Mode strict imposé' }), h('option', { value: 'off', text: 'Mode strict non imposé' }));
      select.value = value ? 'on' : 'off';
      select.addEventListener('change', () => onChange(select.value === 'on'));
      return select;
    };
    const rows = draft.groups.map((g, i) => h('tr', {},
      h('td', { text: g.group }),
      h('td', {}, modeSelect(g.strict, 'Mode strict pour le groupe ' + g.group, (v) => { g.strict = v; })),
      h('td', {}, h('button', { type: 'button', class: 'danger', 'aria-label': 'Retirer le groupe ' + g.group, onclick: () => { draft.groups.splice(i, 1); draw(); }, text: 'Retirer' }))));
    const available = groupsFromDirectory().filter((g) => !draft.groups.some((x) => x.group.toLowerCase() === g.toLowerCase()));
    const groupSelect = h('select', { id: 'strict-group-add', 'aria-label': 'Groupe à ajouter' }, available.map((g) => h('option', { value: g, text: g })));
    let newStrict = !draft.hideOtherSignatures;
    const newMode = modeSelect(newStrict, 'Mode strict du groupe à ajouter', (v) => { newStrict = v; });
    newMode.id = 'strict-group-mode';
    async function save() {
      const r = await api('PUT', '/api/agents/settings', draft);
      if (!r.ok) { toast((r.data && r.data.message) || 'Réglages impossibles à enregistrer.', true); return; }
      toast('Réglages enregistrés : chaque poste les reçoit à son prochain passage (moins d\'une minute).');
      onSaved();
    }
    box.replaceChildren(
      h('div', { class: 'row' }, h('label', { for: 'stale-hours', text: 'Signaler un poste sans nouvelles depuis' }), hours, h('span', { text: 'heures' })),
      h('p', { class: 'muted small-text', text: 'Un PC éteint (week-end, congés) ne contacte plus la console : 24 h convient à un bureau ouvert tous les jours ouvrés ; 72 h évite les alertes du lundi.' }),
      h('label', { class: 'check', for: 'strict-default' }, def, h('strong', { text: 'Mode strict pour tous les postes (réglage par défaut)' })),
      h('p', { class: 'muted small-text', text: 'Mode strict : les autres signatures sont retirées de la liste d\'Outlook (mises de côté, jamais effacées) et la signature est contrôlée à chaque envoi.' }),
      h('h3', { text: 'Exceptions par groupe' }),
      h('p', { class: 'muted small-text', text: 'Un poste suit les groupes des personnes de ses comptes Outlook. Si l\'une d\'elles est dans un groupe « imposé », le mode strict s\'applique ; sinon, un groupe « non imposé » l\'emporte sur le réglage par défaut.' }),
      rows.length
        ? h('div', { class: 'table-wrap' }, h('table', { 'aria-label': 'Mode strict par groupe' }, h('thead', {}, h('tr', {}, ['Groupe', 'Mode strict', ''].map((t) => h('th', { text: t })))), h('tbody', {}, rows)))
        : h('p', { class: 'muted', text: 'Aucune exception : le réglage par défaut s\'applique à tous les postes.' }),
      available.length
        ? h('div', { class: 'row' }, groupSelect, newMode, h('button', {
          type: 'button', id: 'strict-group-button', text: 'Ajouter ce groupe',
          onclick: () => { if (groupSelect.value) { draft.groups.push({ group: groupSelect.value, strict: newStrict }); draw(); } },
        }))
        : h('p', { class: 'muted small-text', text: 'Tous les groupes de l\'annuaire ont un réglage.' }),
      h('div', { class: 'row' }, h('button', { type: 'button', class: 'primary', id: 'save-agent-settings', onclick: save, text: 'Enregistrer les réglages' })));
  };
  draw();
  return h('details', { class: 'card stack fleet-settings', id: 'fleet-settings' }, h('summary', { text: 'Réglages des postes (alertes, mode strict par groupe)' }), box);
}

// Diagnostic d'un compte du poste : ce que la console prévoit (enregistré), ce qui est publié, ce que le poste a signalé.
// Calculé une fois à l'ouverture de la fiche (bouton « Actualiser ») : la compilation d'un grand annuaire prend du temps.
function diagnosticCard() {
  const box = h('section', { class: 'card stack', id: 'agent-diagnostic', 'aria-labelledby': 'agent-diag-title' });
  let agentNow = null;
  let latestNow = 0;
  const line = (label, ...value) => h('li', {}, h('span', { class: 'diag-label', text: label }), h('span', { class: 'diag-value' }, ...value));
  const sig = (side) => (side ? '« ' + (side.templateName || '?') + ' » — affectation « ' + (side.ruleName || '?') + ' »' : 'aucune signature');
  const run = async () => {
    const agent = agentNow;
    box.replaceChildren(h('h2', { id: 'agent-diag-title', text: 'Diagnostic : d\'où vient un écart ?' }), h('p', { class: 'muted small-text', text: 'Calcul en cours…' }));
    if (!agent || !agent.accounts.length) { box.replaceChildren(h('h2', { id: 'agent-diag-title', text: 'Diagnostic' }), h('p', { class: 'muted', text: 'Aucun compte Outlook sur ce poste : rien à comparer.' })); return; }
    const parts = [];
    for (const account of agent.accounts) {
      const status = (agent.statuses || []).find((x) => x.account === account);
      const address = (status && status.appliedAddress) || account;
      const r = await api('GET', '/api/publications/review/example?address=' + encodeURIComponent(address));
      const person = state.directory.find((p) => p.email.toLowerCase() === address.toLowerCase() || (p.aliases || []).some((a) => a.toLowerCase() === address.toLowerCase()));
      const who = person ? contextLink({ href: '#/directory?personne=' + encodeURIComponent(person.id), text: personName(person) }) : h('span', { text: 'adresse absente de l\'annuaire' });
      if (!r.ok && r.status !== 404) { parts.push(h('div', { class: 'diag-account' }, h('h3', { text: account }), unavailable({ title: 'Diagnostic indisponible', text: 'la console n\'a pas pu comparer.', onRetry: run }))); continue; }
      const ex = r.ok ? r.data : { before: null, after: null };
      const same = r.ok ? ex.same === true : true;
      let conclusion; let tone;
      if (latestNow === 0) { conclusion = 'Rien n\'est encore publié : aucun poste ne peut appliquer de signature.'; tone = 'warning'; }
      else if (agent.appliedVersion < latestNow) { conclusion = 'L\'écart vient du poste : il n\'a pas encore appliqué la version ' + latestNow + ' (' + lastContactText(agent.lastSeenUtc).replace(/^Aucun retour de ce poste/, 'aucun retour') .replace(/^Dernier retour/, 'dernier retour') + '). Il la recevra à son prochain contact avec la console.'; tone = 'warning'; }
      else if (!same) { conclusion = 'L\'écart vient de la publication : le poste est à jour, mais la signature prévue a changé depuis la version ' + latestNow + '. Publiez pour l\'envoyer.'; tone = 'warning'; }
      else if (!ex.after) { conclusion = 'L\'affectation prévoit « aucune signature » pour cette adresse (ou elle est absente de l\'annuaire).'; tone = 'neutral'; }
      else { conclusion = 'Tout concorde : Outlook doit afficher « ' + ex.after.templateName + ' ».'; tone = 'ok'; }
      parts.push(h('div', { class: 'diag-account' },
        h('h3', {}, account + ' · ', who),
        h('ul', { class: 'diag-lines' },
          line('Prévu par la console', sig(ex.after), !same && latestNow ? ' ' : null, !same && latestNow ? badge('pas encore publié', 'warning') : null),
          line('Version publiée' + (latestNow ? ' n° ' + latestNow : ''), latestNow ? sig(ex.before) : 'rien de publié'),
          line('Ce poste', agent.appliedVersion ? 'version ' + agent.appliedVersion + ' appliquée' : 'aucune version appliquée', ' · ' + lastContactText(agent.lastSeenUtc))),
        h('p', { class: 'diag-conclusion ' + tone, text: conclusion })));
    }
    box.replaceChildren(h('div', { class: 'card-head' }, h('h2', { id: 'agent-diag-title', text: 'Diagnostic : d\'où vient un écart ?' }), h('button', { type: 'button', class: 'small', text: 'Actualiser', onclick: run })), ...parts);
  };
  box.update = (agent, latest) => { const first = !agentNow; agentNow = agent; latestNow = latest; if (first) run(); };
  return box;
}

const badge = (text, kind) => h('span', { class: 'pill ' + kind, text });

// Fiche d'un poste : état détaillé, diagnostic, comptes et associations, derniers comptes rendus, retrait.
async function renderAgentDetail(main, id) {
  const diag = diagnosticCard();
  const back = h('a', { href: '#/agents', class: 'back-link', text: '← Tous les postes' });
  const body = h('div', { class: 'stack' });
  main.replaceChildren(back, body);
  const draw = async (force = false) => {
    const active = document.activeElement;
    if (!force && active && active.tagName === 'SELECT' && main.contains(active)) return;
    const [res, list] = await Promise.all([api('GET', '/api/agents/' + encodeURIComponent(id)), api('GET', '/api/agents')]);
    if (!res.ok && res.status !== 404) {
      // Lecture impossible : on garde ce qui est affiché et on le signale (jamais « poste introuvable »).
      if (!body.firstChild) body.replaceChildren(unavailable({ text: 'la fiche de ce poste n\'a pas pu être lue.', onRetry: () => draw(true) }));
      else if (!body.querySelector('.unavailable-box')) body.prepend(unavailable({ text: 'les informations ci-dessous datent de la dernière lecture réussie.', onRetry: () => draw(true) }));
      return;
    }
    if (!res.ok) {
      body.replaceChildren(h('div', { class: 'card stack' }, h('h1', { text: 'Poste introuvable' }),
        h('p', { class: 'muted', text: 'Ce poste a été retiré de la liste, ou n\'a jamais contacté la console. S\'il est toujours équipé de l\'agent, il réapparaîtra à son prochain contact.' })));
      clearInterval(state.viewTimer);
      return;
    }
    const agent = res.data;
    const latest = list.ok ? list.data.latestVersion : 0;
    diag.update(agent, latest);
    const mappings = list.ok ? list.data.mappings : {};
    const skew = list.ok ? Date.now() - new Date(list.data.serverTimeUtc).getTime() : 0;
    const people = state.directory.filter((p) => p.enabled !== false);
    const office = officeLabel(agent.officeVersion);
    const strict = strictText(agent);
    const check = sendCheckState(agent);
    const info = (label, ...value) => [h('dt', { text: label }), h('dd', {}, ...value)];
    const accounts = agent.accounts.map((account) => {
      const status = (agent.statuses || []).find((s) => s.account === account);
      const st = status ? (ACCOUNT_STATES[status.status] || { label: status.status, kind: 'neutral' }) : { label: 'En attente du prochain passage', kind: 'neutral' };
      const select = h('select', { 'aria-label': 'Signature à utiliser pour ' + account },
        h('option', { value: '', text: people.some((p) => p.email.toLowerCase() === account.toLowerCase()) ? '— Selon l\'annuaire —' : '— Aucune (compte hors annuaire) —' }),
        people.map((p) => h('option', { value: p.email, text: personName(p) + ' — ' + p.email })));
      select.value = mappings[account] || mappings[account.toLowerCase()] || '';
      select.addEventListener('change', async () => {
        const r = await api('PUT', '/api/agents/mappings', { account, address: select.value || null });
        toast(r.ok ? 'Association enregistrée : appliquée au prochain passage de l\'agent (moins d\'une minute).' : ((r.data && r.data.message) || 'Association impossible.'), !r.ok);
      });
      return h('tr', {},
        h('td', {}, h('strong', { text: account }), status && status.appliedAddress && status.appliedAddress.toLowerCase() !== account.toLowerCase() ? h('div', { class: 'muted small-text', text: 'signature de ' + status.appliedAddress }) : ''),
        h('td', {}, pill(st), status && status.detail && status.status !== 'Installed' ? h('div', { class: 'muted small-text', text: status.detail }) : '', status && status.signatureName ? h('div', { class: 'muted small-text', text: '« ' + status.signatureName + ' »' }) : ''),
        h('td', {}, select));
    });
    const history = (agent.history || []).map((e) => h('tr', {},
      h('td', { text: frDateTime(e.lastUtc) + (e.count > 1 ? ' (' + e.count + ' passages depuis ' + frDateTime(e.firstUtc) + ')' : '') }),
      h('td', { text: e.appliedVersion ? 'Version ' + e.appliedVersion : '—' }),
      h('td', { text: e.summary }),
      h('td', { text: e.message + (e.sendCheck ? ' · contrôle à l\'envoi : ' + ((SEND_CHECK[e.sendCheck] || { label: e.sendCheck }).label).toLowerCase() : '') })));
    async function remove() {
      const shared = (await session()).mode === 'serveur';
      const ok = await confirmDialog({
        title: 'Retirer « ' + agent.machine + ' » ?',
        message: shared
          ? ['Le poste disparaît de la liste et perd son autorisation : pour qu\'il revienne, il faudra réinstaller l\'agent sur ce PC avec la commande de l\'écran « Comptes et sécurité ».', 'Rien n\'est modifié sur le PC lui-même.']
          : ['Le poste disparaît de la liste. Rien n\'est modifié sur le PC : si l\'agent y est toujours installé, il réapparaîtra à son prochain contact.', 'Pour le retirer définitivement, désinstallez l\'agent du PC (« Retirer la signature Outlook »).'],
        confirmLabel: 'Retirer le poste',
        danger: true,
      });
      if (!ok) return;
      const r = await api('DELETE', '/api/agents/' + encodeURIComponent(agent.agentId));
      toast(r.ok ? 'Poste retiré de la liste.' : 'Retrait impossible.', !r.ok);
      if (r.ok) location.hash = '#/agents';
    }
    body.replaceChildren(
      h('div', { class: 'page-head detail-head' },
        h('div', {}, h('h1', { text: agent.machine + ' — ' + agent.user }), h('p', { class: 'muted', text: 'Fiche du poste : état de l\'agent, signatures de chaque compte Outlook et derniers comptes rendus.' })),
        pill(agent.health === 'ok' ? { label: 'Tout va bien', kind: 'ok' } : { label: agent.health === 'error' ? 'Alerte' : 'Attention', kind: agent.health === 'error' ? 'error' : 'warning' })),
      (agent.alerts || []).length
        ? h('ul', { class: 'issues', id: 'agent-alerts' }, agent.alerts.map((a) => h('li', { class: a.severity === 'error' ? 'error' : 'warning', text: a.message })))
        : h('div', { class: 'ok-box', text: 'Aucune alerte sur ce poste.' }),
      h('div', { class: 'card' }, h('dl', { class: 'agent-facts' },
        info('Outlook', office.long),
        info('Signature', pill(signatureState(agent))),
        info('Version appliquée', pill(versionState(agent, latest)), ' ' + (versionState(agent, latest).title || '')),
        info('Mode strict', strict.label + ' — ' + strict.detail),
        info('Contrôle à l\'envoi', pill(check), check.detail ? ' ' + check.detail : ''),
        info('Version de l\'agent', agent.agentVersion || 'non transmise (agent ancien)'),
        info('Dernier contact', lastContactText(agent.lastSeenUtc) + ' (' + frDateTime(agent.lastSeenUtc) + ')'),
        info('Vu pour la première fois', frDateTime(agent.firstSeenUtc)),
        info('Signature remise en place', agent.corrections ? agent.corrections + ' fois' : 'jamais'))),
      diag,
      h('div', { class: 'card stack' }, h('h2', { text: 'Comptes Outlook' }),
        accounts.length
          ? h('div', { class: 'table-wrap' }, h('table', {}, h('thead', {}, h('tr', {}, ['Compte Outlook', 'État', 'Signature à utiliser'].map((t) => h('th', { text: t })))), h('tbody', {}, accounts)))
          : h('p', { class: 'muted', text: 'Aucun compte de messagerie trouvé dans Outlook sur ce poste.' })),
      h('div', { class: 'card stack' }, h('h2', { text: 'Derniers comptes rendus' }),
        history.length
          ? h('div', { class: 'table-wrap' }, h('table', { id: 'agent-history' }, h('thead', {}, h('tr', {}, ['Date', 'Publication', 'Comptes', 'Message'].map((t) => h('th', { text: t })))), h('tbody', {}, history)))
          : h('p', { class: 'muted', text: 'Aucun compte rendu reçu pour l\'instant.' })),
      h('div', { class: 'card stack' }, h('h2', { text: 'Retirer ce poste' }),
        h('p', { class: 'muted', text: 'PC remplacé ou rendu : retirez-le de la liste. Rien n\'est modifié sur le PC lui-même.' }),
        h('div', { class: 'row' }, h('button', { type: 'button', class: 'danger', id: 'remove-agent', onclick: remove, text: 'Retirer de la liste' }))));
  };
  await draw(true);
  state.viewTimer = setInterval(draw, 5000);
}

export async function renderAgents(main, arg, params) {
  if (arg) {
    await renderAgentDetail(main, arg);
    return;
  }
  // Filtres repris de l'adresse (#/agents?filtre=Stale, #/agents?adresse=…) : liens du tableau de bord, d'une fiche personne.
  if (params && (params.has('filtre') || params.has('adresse') || params.has('q'))) {
    fleet.filter = params.get('filtre') || 'all';
    fleet.query = params.get('adresse') || params.get('q') || '';
  }
  const head = h('div', { class: 'page-head' }, h('div', {},
    h('h1', { text: 'Postes Outlook' }),
    h('p', { class: 'muted', text: 'L\'agent installe la signature directement dans Outlook classique pour Windows, la choisit pour les nouveaux messages et les réponses, et la remet en place si quelqu\'un la modifie.' })));
  const trial = h('div');
  const alerts = h('div');
  const summary = h('div');
  const tableArea = h('div', { class: 'stack' });
  const settingsArea = h('div');
  const search = h('input', { type: 'search', id: 'fleet-search', placeholder: 'Poste, utilisateur ou adresse…', value: fleet.query, 'aria-label': 'Rechercher un poste' });
  const filter = h('select', { id: 'fleet-filter', 'aria-label': 'Afficher' }, FILTERS.map(([value, label]) => h('option', { value, text: label })));
  filter.value = fleet.filter;
  const toolbar = h('div', { class: 'fleet-toolbar' },
    h('div', { class: 'fleet-search' }, search), filter,
    h('button', { type: 'button', id: 'fleet-export', onclick: () => data && exportCsv(data), text: 'Exporter (Excel)' }));
  const fleetSection = h('section', { class: 'stack', id: 'fleet', 'aria-label': 'Parc de postes' }, h('h2', { text: 'Tous les postes' }), alerts, summary, toolbar, tableArea);
  main.replaceChildren(head, trial, fleetSection, settingsArea);

  let data = null;
  let skew = 0;
  let trialOpen = false;
  let settingsShown = '';
  const drawTable = () => {
    if (data) tableArea.replaceChildren(...fleetTable(data, skew, (key) => {
      if (key) { fleet.dir = fleet.sort === key ? -fleet.dir : (key === 'seen' || key === 'health' ? -1 : 1); fleet.sort = key; }
      drawTable();
    }));
  };
  // Filtres gardés dans l'adresse : « Retour » depuis une fiche les retrouve.
  const keepInAddress = () => history.replaceState(null, '', routeHref('agents', null, { filtre: fleet.filter === 'all' ? '' : fleet.filter, q: fleet.query }));
  const applyFilter = (value) => { fleet.filter = value; filter.value = value; keepInAddress(); drawTable(); search.focus(); };
  search.addEventListener('input', () => { fleet.query = search.value.trim(); keepInAddress(); drawTable(); });
  filter.addEventListener('change', () => applyFilter(filter.value));
  const failure = h('div');
  let lastOk = null;
  fleetSection.before(failure);

  const draw = async (force = false) => {
    const res = await api('GET', '/api/agents');
    if (!res.ok || !res.data || !Array.isArray(res.data.agents)) {
      // Panne de lecture : jamais présentée comme « aucun poste ».
      failure.replaceChildren(unavailable({
        text: data && lastOk ? 'dernière lecture réussie ' + momentText(lastOk) + ' ; les informations affichées peuvent être dépassées.' : 'la liste des postes n\'a pas pu être lue.',
        onRetry: () => draw(true),
      }));
      if (!data) fleetSection.hidden = true;
      return;
    }
    failure.replaceChildren();
    lastOk = new Date().toISOString();
    data = res.data;
    skew = Date.now() - new Date(data.serverTimeUtc).getTime();
    // Pas de rafraîchissement de l'essai pendant une saisie ou un choix dans une liste.
    const active = document.activeElement;
    const typing = active && ['SELECT', 'INPUT'].includes(active.tagName) && trial.contains(active);
    // Console partagée (serveur) : l'essai « ce PC » n'a pas de sens (les postes s'installent avec la commande de
    // l'écran « Comptes et sécurité ») ; il reste pour la démonstration sur un PC (mode poste).
    if ((await session()).mode === 'serveur') {
      trial.replaceChildren();
    } else if (force || !typing) {
      const card = trialCard(data, draw);
      // Grand parc, essai terminé : l'encadré reste en haut mais replié.
      const done = data.agents.length > 1 && data.latestVersion > 0;
      if (done) {
        const fold = h('details', { class: 'card trial-fold', open: trialOpen || undefined }, h('summary', { text: 'Essayer dans votre Outlook (ce PC)' }), card);
        fold.addEventListener('toggle', () => { trialOpen = fold.open; });
        trial.replaceChildren(fold);
      } else {
        trial.replaceChildren(card);
      }
    }
    if (!data.agents.length) {
      fleetSection.hidden = true;
      settingsArea.replaceChildren();
      return;
    }
    fleetSection.hidden = false;
    alerts.replaceChildren(alertsCard(data, applyFilter));
    summary.replaceChildren(tiles(data));
    drawTable();
    // Réglages : reconstruits seulement s'ils ont changé ailleurs (case « mode strict » de l'essai), jamais pendant une saisie.
    const current = JSON.stringify(data.settings);
    const editing = active && settingsArea.contains(active);
    if (current !== settingsShown && !editing) {
      const wasOpen = Boolean(settingsArea.querySelector('details[open]'));
      settingsShown = current;
      const card = settingsCard(data.settings, () => { settingsShown = ''; draw(true); });
      if (wasOpen) card.open = true;
      settingsArea.replaceChildren(card);
    }
  };
  await draw(true);
  state.viewTimer = setInterval(draw, 5000);
}
