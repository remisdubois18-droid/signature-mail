import { state, h, api, toast, personName, refreshStatus, loadAll } from './core.js';

// ---------- vue : postes (agent Outlook) ----------

const ACCOUNT_STATES = {
  Installed: { label: 'Signature installée', kind: 'ok' },
  NoSignature: { label: 'Aucune signature (règle)', kind: 'neutral' },
  Unknown: { label: 'Inconnu de l\'annuaire', kind: 'warning' },
  Error: { label: 'Erreur', kind: 'warning' },
};

function since(iso) {
  const seconds = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 1000));
  if (seconds < 60) return 'il y a ' + seconds + ' s';
  if (seconds < 3600) return 'il y a ' + Math.round(seconds / 60) + ' min';
  if (seconds < 86400) return 'il y a ' + Math.round(seconds / 3600) + ' h';
  return new Date(iso).toLocaleString('fr-FR');
}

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

export async function renderAgents(main) {
  const head = h('div', { class: 'page-head' }, h('div', {},
    h('h1', { text: 'Postes (Outlook)' }),
    h('p', { class: 'muted', text: 'L\'agent installe la signature directement dans Outlook classique pour Windows, la choisit pour les nouveaux messages et les réponses, et la remet en place si quelqu\'un la modifie.' })));
  const trial = h('div');
  const body = h('div', { class: 'stack' });
  main.replaceChildren(head, trial, body);

  const draw = async (force = false) => {
    // Pas de rafraîchissement pendant une saisie ou un choix dans une liste.
    const active = document.activeElement;
    if (!force && active && ['SELECT', 'INPUT'].includes(active.tagName) && main.contains(active)) return;
    const res = await api('GET', '/api/agents');
    if (!res.ok) return;
    const { latestVersion, agents, mappings } = res.data;
    const people = state.directory.filter((p) => p.enabled !== false);
    trial.replaceChildren(trialCard(res.data, draw));
    if (!agents.length) {
      body.replaceChildren();
      return;
    }
    body.replaceChildren(h('h2', { text: 'Détail des postes' }), ...agents.map((agent) => {
      const upToDate = latestVersion > 0 && agent.appliedVersion === latestVersion;
      const versionPill = latestVersion === 0
        ? h('span', { class: 'pill warning', text: 'Rien de publié' })
        : h('span', { class: 'pill ' + (upToDate ? 'ok' : 'warning'), text: upToDate ? 'À jour (version ' + latestVersion + ')' : 'Version ' + agent.appliedVersion + ' → ' + latestVersion + ' en attente' });
      const statuses = agent.statuses || [];
      const accounts = agent.accounts.length ? agent.accounts : [];
      const rows = accounts.map((account) => {
        const status = statuses.find((s) => s.account === account);
        const info = status ? (ACCOUNT_STATES[status.status] || { label: status.status, kind: 'neutral' }) : { label: 'En attente du prochain passage', kind: 'neutral' };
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
          h('td', {}, h('span', { class: 'pill ' + info.kind, text: info.label }), status && status.signatureName ? h('div', { class: 'muted small-text', text: '« ' + status.signatureName + ' »' }) : ''),
          h('td', {}, select));
      });
      return h('div', { class: 'card stack' },
        h('div', { class: 'detail-head' },
          h('div', {}, h('h2', { text: agent.machine + ' — ' + agent.user }),
            h('p', { class: 'muted small-text', text: 'Outlook ' + (agent.officeVersion ? '(registre ' + agent.officeVersion + ')' : 'classique introuvable') + ' · dernier contact ' + since(agent.lastSeenUtc) + (agent.corrections ? ' · signature remise en place ' + agent.corrections + ' fois' : '') })),
          versionPill),
        rows.length
          ? h('div', { class: 'table-wrap' }, h('table', {},
            h('thead', {}, h('tr', {}, ['Compte Outlook', 'État', 'Signature à utiliser'].map((t) => h('th', { text: t })))),
            h('tbody', {}, rows)))
          : h('p', { class: 'muted', text: 'Aucun compte de messagerie trouvé dans Outlook sur ce poste.' }));
    }));
  };
  await draw();
  state.viewTimer = setInterval(draw, 4000);
}
