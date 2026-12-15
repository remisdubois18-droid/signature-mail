// Écran « Administration » de la console partagée (mode serveur) : installation de l'agent sur les postes,
// administrateurs, mot de passe, certificat, sauvegardes, journal de sécurité.
// Chaque partie est une fonction exportée : elle peut être reprise telle quelle dans l'écran Paramètres.
import { h, api, toast, session } from './core.js';

const EVENTS = {
  'connexion': 'Connexion',
  'connexion-refusee': 'Connexion refusée',
  'compte-bloque': 'Compte bloqué',
  'compte-debloque': 'Compte débloqué',
  'deconnexion': 'Déconnexion',
  'premier-compte': 'Premier compte créé',
  'premier-compte-refuse': 'Premier compte refusé',
  'administrateur-ajoute': 'Administrateur ajouté',
  'administrateur-supprime': 'Administrateur supprimé',
  'mot-de-passe': 'Mot de passe changé',
  'mot-de-passe-reinitialise': 'Mot de passe réinitialisé',
  'cle-enrolement': 'Clé d\'enrôlement changée',
  'poste-enrole': 'PC enregistré',
  'enrolement-refuse': 'PC refusé',
  'sauvegarde': 'Sauvegarde',
  'sauvegarde-telechargee': 'Sauvegarde téléchargée',
  'sauvegarde-erreur': 'Erreur de sauvegarde',
};

const when = (iso) => (iso ? new Date(iso).toLocaleString('fr-FR', { dateStyle: 'short', timeStyle: 'short' }) : '—');
const size = (bytes) => (bytes > 1048576 ? (bytes / 1048576).toFixed(1) + ' Mo' : Math.max(1, Math.round(bytes / 1024)) + ' Ko');

// Bouton à double clic : le premier affiche « Confirmer… », le second agit (pas de fenêtre système).
function confirmButton(label, confirmLabel, action, extraClass = '') {
  const button = h('button', { type: 'button', class: 'small ' + extraClass, text: label });
  let armed = false;
  let timer;
  button.addEventListener('click', async () => {
    if (!armed) {
      armed = true;
      button.textContent = confirmLabel;
      button.classList.add('danger');
      timer = setTimeout(() => { armed = false; button.textContent = label; button.classList.remove('danger'); }, 5000);
      return;
    }
    clearTimeout(timer);
    button.disabled = true;
    await action();
  });
  return button;
}

function passwordInput(id, label, autocomplete = 'new-password') {
  return h('label', { class: 'admin-field' }, label, h('input', { type: 'password', id, autocomplete, required: true }));
}

// ---------- installation de l'agent sur les postes ----------

export function enrollmentCard(security, refresh) {
  const defaultUrl = /^(localhost|127\.0\.0\.1|\[::1\])$/.test(location.hostname) ? security.consoleUrl : location.origin;
  const url = h('input', { type: 'text', id: 'enroll-url', value: defaultUrl, spellcheck: 'false' });
  const command = h('code', { id: 'enroll-command', class: 'command-text' });
  const update = () => {
    command.textContent = 'SignatureManagerAgent.exe --installer --console ' + url.value.trim().replace(/\/+$/, '')
      + ' --cle ' + security.enrollmentKey + ' --empreinte ' + security.thumbprint;
  };
  url.addEventListener('input', update);
  update();
  const copy = h('button', { type: 'button', class: 'primary', id: 'enroll-copy', text: 'Copier la commande' });
  copy.addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(command.textContent);
      toast('Commande copiée.');
    } catch {
      const range = document.createRange();
      range.selectNodeContents(command);
      const selection = window.getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
      toast('Sélectionnez la commande puis Ctrl+C pour la copier.');
    }
  });
  const days = h('select', { id: 'enroll-days' },
    ...[[1, '1 jour'], [7, '7 jours'], [14, '14 jours'], [30, '30 jours'], [90, '90 jours']]
      .map(([value, label]) => h('option', { value: String(value), text: label, selected: value === 14 })));
  const regenerate = confirmButton('Changer la clé', 'Confirmer : nouvelle clé', async () => {
    const r = await api('POST', '/api/security/enrollment-key', { days: Number(days.value) });
    if (r.ok) { toast('Nouvelle clé : les PC déjà équipés continuent de fonctionner.'); refresh(); } else toast('Changement impossible.', true);
  });
  const expires = security.enrollmentKeyExpiresUtc ? new Date(security.enrollmentKeyExpiresUtc) : null;
  const validity = h('p', {
    id: 'enroll-validity',
    class: security.enrollmentKeyExpired || !expires ? 'warning-text' : 'muted small-text',
    role: security.enrollmentKeyExpired ? 'alert' : null,
    text: security.enrollmentKeyExpired
      ? 'Cette clé a expiré le ' + expires.toLocaleString('fr-FR') + ' : elle ne permet plus d\'équiper de PC. Créez une nouvelle clé pour la prochaine vague.'
      : expires
        ? 'Clé valable jusqu\'au ' + expires.toLocaleString('fr-FR') + '. Après cette date, elle ne permet plus d\'équiper de PC (ceux déjà équipés continuent de fonctionner).'
        : 'Cette clé n\'a pas de date limite (créée par une version précédente) : créez une nouvelle clé, valable le temps de la vague d\'installation.',
  });

  return h('section', { class: 'card stack', id: 'admin-enrollment' },
    h('h2', { text: 'Équiper les PC (installer l\'agent)' }),
    h('p', { text: 'Sur chaque PC, dans la session de l\'utilisateur (aucun droit d\'administrateur nécessaire), lancez cette commande depuis le dossier qui contient SignatureManagerAgent.exe. L\'agent s\'enregistre auprès de la console, vérifie son certificat, puis démarre tout seul à chaque ouverture de session.' }),
    h('label', { class: 'admin-field' }, 'Adresse de la console vue par les PC', url),
    h('pre', { class: 'command-box' }, command),
    validity,
    h('div', { class: 'row' }, copy, h('label', { class: 'admin-field inline' }, 'Validité de la nouvelle clé', days), regenerate),
    h('p', { class: 'muted small-text', text: 'Pour un grand nombre de PC, le service informatique peut placer cette commande dans un script d\'ouverture de session (stratégie de groupe), le temps d\'une vague d\'installation. Changer la clé ou la laisser expirer n\'affecte pas les PC déjà enregistrés ; l\'ancienne clé ne permet plus d\'en ajouter.' }),
    h('p', { class: 'muted small-text', id: 'enrolled-count', text: 'PC enregistrés : ' + security.enrolledAgents }));
}

// ---------- certificat ----------

export function certificateCard(security) {
  const cert = security.certificate;
  return h('section', { class: 'card stack', id: 'admin-certificate' },
    h('h2', { text: 'Certificat de sécurité (HTTPS)' }),
    h('dl', { class: 'admin-facts' },
      h('dt', { text: 'Empreinte (SHA-256)' }), h('dd', {}, h('code', { id: 'cert-thumbprint', class: 'command-text', text: security.thumbprint })),
      h('dt', { text: 'Émis pour' }), h('dd', { text: cert.subject }),
      h('dt', { text: 'Valable jusqu\'au' }), h('dd', { text: new Date(cert.notAfter).toLocaleDateString('fr-FR') }),
      h('dt', { text: 'Type' }), h('dd', { text: cert.selfSigned ? 'Créé à l\'installation (auto-signé)' : 'Certificat importé' }),
      h('dt', { text: 'Adresses acceptées' }), h('dd', { text: (security.names || []).join(', ') })),
    cert.selfSigned
      ? h('p', { class: 'warning-box', text: 'Les navigateurs affichent un avertissement tant que ce certificat n\'est pas reconnu. Le service informatique peut l\'installer sur les PC comme « autorité de certification racine de confiance » (stratégie de groupe), ou importer un certificat de l\'entreprise sur le serveur (SignatureManager.exe --importer-certificat). Vérifiez que l\'empreinte affichée par le navigateur est bien celle-ci.' })
      : null,
    h('div', { class: 'row' }, h('a', { class: 'button-link', href: '/certificat.cer', download: 'console-signature-manager.cer', text: 'Télécharger le certificat (.cer)' })));
}

// ---------- administrateurs ----------

export function adminsCard(admins, me, refresh) {
  const rows = admins.map((a) => {
    const self = a.id === me.id;
    const actions = h('div', { class: 'row' });
    if (a.locked) {
      actions.append(h('button', { type: 'button', class: 'small', text: 'Débloquer', onclick: async () => {
        const r = await api('POST', '/api/admins/' + encodeURIComponent(a.id) + '/unlock');
        if (r.ok) { toast('Compte débloqué.'); refresh(); } else toast('Déblocage impossible.', true);
      } }));
    }
    if (!self) {
      const reset = h('form', { class: 'row reset-form', hidden: true },
        h('input', { type: 'password', autocomplete: 'new-password', placeholder: 'Nouveau mot de passe', 'aria-label': 'Nouveau mot de passe pour ' + a.login }),
        h('button', { type: 'submit', class: 'small primary', text: 'Valider' }));
      reset.addEventListener('submit', async (event) => {
        event.preventDefault();
        const r = await api('POST', '/api/admins/' + encodeURIComponent(a.id) + '/password', { password: reset.querySelector('input').value });
        if (r.ok) { toast('Nouveau mot de passe enregistré : communiquez-le à ' + (a.displayName || a.login) + '.'); refresh(); } else toast((r.data && r.data.message) || 'Refusé.', true);
      });
      actions.append(
        h('button', { type: 'button', class: 'small', text: 'Nouveau mot de passe', onclick: () => { reset.hidden = !reset.hidden; if (!reset.hidden) reset.querySelector('input').focus(); } }),
        confirmButton('Supprimer', 'Confirmer la suppression', async () => {
          const r = await api('DELETE', '/api/admins/' + encodeURIComponent(a.id));
          if (r.ok) { toast('Compte supprimé.'); refresh(); } else toast((r.data && r.data.message) || 'Suppression impossible.', true);
        }),
        reset);
    }
    return h('tr', { 'data-login': a.login },
      h('td', {}, h('strong', { text: a.displayName || a.login }), self ? h('span', { class: 'muted', text: ' (vous)' }) : null),
      h('td', { text: a.login }),
      h('td', { text: when(a.lastLoginUtc) }),
      h('td', {}, a.locked
        ? h('span', { class: 'pill warning', text: 'Bloqué jusqu\'à ' + new Date(a.lockedUntilUtc).toLocaleTimeString('fr-FR', { timeStyle: 'short' }) })
        : h('span', { class: 'pill ok', text: 'Actif' })),
      h('td', {}, actions));
  });

  const add = h('form', { class: 'stack', id: 'admin-add' },
    h('h3', { text: 'Ajouter un administrateur' }),
    h('div', { class: 'grid-fields' },
      h('label', { class: 'admin-field' }, 'Nom affiché', h('input', { type: 'text', id: 'new-admin-name', autocomplete: 'off' })),
      h('label', { class: 'admin-field' }, 'Identifiant', h('input', { type: 'text', id: 'new-admin-login', autocomplete: 'off', required: true })),
      passwordInput('new-admin-password', 'Mot de passe provisoire (12 caractères au moins)')),
    h('div', { class: 'row' }, h('button', { type: 'submit', class: 'primary', text: 'Ajouter' })));
  add.addEventListener('submit', async (event) => {
    event.preventDefault();
    const r = await api('POST', '/api/admins', {
      displayName: add.querySelector('#new-admin-name').value,
      login: add.querySelector('#new-admin-login').value,
      password: add.querySelector('#new-admin-password').value,
    });
    if (r.ok) { toast('Administrateur ajouté.'); refresh(); } else toast((r.data && r.data.message) || 'Ajout impossible.', true);
  });

  return h('section', { class: 'card stack', id: 'admin-accounts' },
    h('h2', { text: 'Administrateurs' }),
    h('p', { class: 'muted', text: 'Toutes les personnes ci-dessous peuvent modifier les signatures, envoyer aux PC et gérer les PC équipés. Après 5 mots de passe incorrects, un compte est bloqué 15 minutes (un autre administrateur peut le débloquer).' }),
    h('div', { class: 'table-wrap' }, h('table', {},
      h('thead', {}, h('tr', {}, ['Nom', 'Identifiant', 'Dernière connexion', 'État', ''].map((t) => h('th', { text: t })))),
      h('tbody', {}, rows))),
    add);
}

export function myPasswordCard() {
  const form = h('form', { class: 'stack', id: 'admin-password' },
    h('h2', { text: 'Mon mot de passe' }),
    h('div', { class: 'grid-fields' },
      passwordInput('my-current', 'Mot de passe actuel', 'current-password'),
      passwordInput('my-new', 'Nouveau mot de passe'),
      passwordInput('my-confirm', 'Confirmation')),
    h('div', { class: 'row' }, h('button', { type: 'submit', class: 'primary', text: 'Changer mon mot de passe' })));
  form.addEventListener('submit', async (event) => {
    event.preventDefault();
    const value = (id) => form.querySelector('#' + id).value;
    if (value('my-new') !== value('my-confirm')) { toast('Les deux nouveaux mots de passe sont différents.', true); return; }
    const r = await api('POST', '/api/session/password', { current: value('my-current'), password: value('my-new') });
    if (r.ok) { form.reset(); toast('Mot de passe changé. Vos autres sessions ont été fermées.'); } else toast((r.data && r.data.message) || 'Changement impossible.', true);
  });
  return h('section', { class: 'card' }, form);
}

// ---------- sauvegardes ----------

export function backupsCard(security, refresh) {
  const backups = security.backups;
  const now = h('button', { type: 'button', class: 'primary', id: 'backup-now', text: 'Faire une sauvegarde maintenant' });
  now.addEventListener('click', async () => {
    now.disabled = true;
    const r = await api('POST', '/api/backups');
    if (r.ok) { toast('Sauvegarde faite : ' + r.data.name); refresh(); } else { toast('Sauvegarde impossible.', true); now.disabled = false; }
  });
  const list = (backups.list || []).slice(0, 30);
  return h('section', { class: 'card stack', id: 'admin-backups' },
    h('h2', { text: 'Sauvegardes' }),
    h('p', { text: 'Une sauvegarde complète (signatures, destinataires, personnes, envois, PC, comptes) est faite automatiquement chaque jour ; les '
      + backups.kept + ' dernières sont conservées sur le serveur, dans ' + backups.directory + '. Dernière sauvegarde automatique : ' + when(backups.lastAutomatic) + '.' }),
    h('p', { class: 'muted small-text', text: 'Conseil : copiez régulièrement une sauvegarde ailleurs que sur le serveur (partage réseau, support externe).' }),
    h('div', { class: 'row' }, now),
    list.length === 0 ? h('p', { class: 'muted', text: 'Aucune sauvegarde pour l\'instant.' }) : h('div', { class: 'table-wrap' }, h('table', {},
      h('thead', {}, h('tr', {}, ['Date', 'Type', 'Taille', ''].map((t) => h('th', { text: t })))),
      h('tbody', {}, list.map((b) => h('tr', {},
        h('td', { text: when(b.createdUtc) }),
        h('td', { text: b.automatic ? 'Automatique' : 'Manuelle' }),
        h('td', { text: size(b.size) }),
        h('td', {}, h('a', { href: '/api/backups/' + encodeURIComponent(b.name), download: b.name, text: 'Télécharger' }))))))),
    h('details', {},
      h('summary', { text: 'Restaurer une sauvegarde' }),
      h('ol', { class: 'stack' },
        h('li', { text: 'Sur le serveur, ouvrez l\'invite de commandes en tant qu\'administrateur.' }),
        h('li', {}, 'Tapez : ', h('code', { class: 'command-text', text: '"C:\\Program Files\\SignatureManager\\SignatureManager.exe" --restaurer "chemin\\vers\\la\\sauvegarde.zip"' })),
        h('li', { text: 'La console s\'arrête, les données actuelles sont mises de côté (jamais effacées), la sauvegarde est remise en place, puis la console redémarre. Rechargez cette page.' }))));
}

// ---------- journal ----------

export function journalCard(events) {
  return h('section', { class: 'card stack', id: 'admin-journal' },
    h('h2', { text: 'Journal de sécurité' }),
    h('p', { class: 'muted', text: 'Connexions, comptes, PC enregistrés et sauvegardes (50 derniers événements).' }),
    events.length === 0 ? h('p', { class: 'muted', text: 'Aucun événement.' }) : h('div', { class: 'table-wrap' }, h('table', {},
      h('thead', {}, h('tr', {}, ['Date', 'Événement', 'Qui', 'Détail', 'Adresse'].map((t) => h('th', { text: t })))),
      h('tbody', {}, events.slice(0, 50).map((e) => h('tr', {},
        h('td', { text: when(e.atUtc) }),
        h('td', { text: EVENTS[e.kind] || e.kind }),
        h('td', { text: e.who }),
        h('td', { text: e.detail }),
        h('td', { class: 'muted', text: e.address || '' })))))));
}

// ---------- écran ----------

export async function renderAdmins(main) {
  const s = await session();
  if (s.mode !== 'serveur') {
    main.replaceChildren(h('div', { class: 'page-head' }, h('div', {}, h('h1', { text: 'Comptes et sécurité' }))),
      h('div', { class: 'card stack' },
        h('p', { text: 'Cette console fonctionne en mode poste (démonstration sur ce PC) : pas de compte ni de mot de passe.' }),
        h('p', { class: 'muted', text: 'Pour partager la console avec toute l\'équipe et les PC du réseau, installez-la sur un serveur en mode serveur (guide d\'installation de la console).' })));
    return;
  }
  const refresh = () => renderAdmins(main);
  const [admins, security, journal] = await Promise.all([api('GET', '/api/admins'), api('GET', '/api/security'), api('GET', '/api/security/journal')]);
  if (!admins.ok || !security.ok) {
    main.replaceChildren(h('p', { class: 'muted', text: 'Chargement impossible.' }));
    return;
  }
  main.replaceChildren(
    h('div', { class: 'page-head' }, h('div', {},
      h('h1', { text: 'Comptes et sécurité' }),
      h('p', { class: 'muted', text: 'Console partagée : équipement des PC, administrateurs, certificat, sauvegardes.' }))),
    h('div', { class: 'stack admin-page' },
      enrollmentCard(security.data, refresh),
      adminsCard(admins.data, s.user, refresh),
      myPasswordCard(),
      certificateCard(security.data),
      backupsCard(security.data, refresh),
      journalCard(journal.ok ? journal.data : [])));
}
