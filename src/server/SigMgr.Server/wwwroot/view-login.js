// Console partagée (mode serveur) : connexion, création du premier compte, déconnexion.
// En mode poste (démonstration sur le PC), rien ne change : pas d'identifiant, aucun élément ajouté.
import { h, api, session, icon, registerSettingsSection } from './core.js';

// Prépare la console selon le mode. Renvoie vrai si l'on peut afficher les écrans (mode poste, ou administrateur connecté).
export async function initSession() {
  const s = await session();
  if (s.mode !== 'serveur') return true;
  decorateShell(s);
  if (!s.authenticated) {
    showLogin(s);
    return false;
  }
  return true;
}

// En-tête et menu : « Console partagée », nom de l'administrateur, déconnexion, écran Administration.
function decorateShell(s) {
  document.title = 'Signature Manager — console partagée';
  const badge = document.getElementById('mode-badge');
  if (badge) {
    badge.textContent = 'Console partagée';
    badge.title = 'Console installée sur le serveur, en HTTPS, avec comptes administrateur';
    badge.classList.add('badge-server');
  }
  // Menu « Administration » (groupe de la coque) : comptes, postes à enrôler, sauvegardes.
  const group = document.querySelector('.sidenav [aria-labelledby="nav-admin"]') || document.querySelector('.sidenav');
  if (group && s.authenticated && !document.querySelector('.sidenav [data-view="admins"]')) {
    const settings = group.querySelector('[data-view="settings"]');
    const link = h('a', { class: 'nav-item', 'data-view': 'admins', href: '#/admins' },
      icon('people'), h('span', { text: 'Comptes et sécurité' }));
    if (settings) settings.after(link); else group.append(link);
  }
  if (s.authenticated) {
    // Paramètres › Administrateurs : la vraie section remplace l'emplacement réservé du mode poste.
    registerSettingsSection({
      id: 'admins', order: 50, title: 'Administrateurs', icon: 'people', standalone: true,
      description: 'Les personnes qui peuvent se connecter à la console partagée.',
      render(box) {
        box.append(h('p', { text: 'Comptes administrateur, clé d\'enrôlement des postes et sauvegardes se gèrent dans l\'écran « Comptes et sécurité ».' }),
          h('a', { class: 'button-link', href: '#/admins', text: 'Ouvrir « Comptes et sécurité »' }));
      },
    });
  }
  const actions = document.querySelector('.topbar-actions');
  if (actions && s.authenticated && s.user && !actions.querySelector('.user-chip')) {
    actions.prepend(h('span', { class: 'user-chip', title: 'Identifiant : ' + s.user.login }, s.user.displayName || s.user.login),
      h('button', { type: 'button', class: 'small', id: 'logout-button', text: 'Se déconnecter', onclick: logout }));
  }
}

async function logout() {
  await api('POST', '/api/session/logout');
  location.hash = '';
  location.reload();
}

// Écran de connexion (ou de création du premier compte) par-dessus la console. Appelé aussi quand la session expire.
export async function showLogin(known) {
  if (document.querySelector('.login-screen')) return;
  const s = known || await session();
  const message = h('p', { class: 'login-error', role: 'alert', hidden: true });
  const fail = (text) => { message.textContent = text; message.hidden = false; };
  const field = (id, label, attrs) => h('div', { class: 'login-field' }, h('label', { for: id, text: label }), h('input', { id, name: id, ...attrs }));

  let form;
  if (s.setupRequired) {
    form = h('form', { class: 'stack', novalidate: true },
      h('h1', { text: 'Créer le premier compte administrateur' }),
      h('p', { class: 'muted', text: 'Première ouverture de la console. Le code d\'installation a été affiché lors de l\'installation ; il se trouve aussi dans le fichier « code-premier-compte.txt » du dossier des données, sur le serveur.' }),
      field('setup-code', 'Code d\'installation', { type: 'text', autocomplete: 'off', required: true, placeholder: 'XXXX-XXXX-XXXX' }),
      field('setup-name', 'Votre nom (affiché dans la console)', { type: 'text', autocomplete: 'name' }),
      field('setup-login', 'Identifiant', { type: 'text', autocomplete: 'username', required: true }),
      field('setup-password', 'Mot de passe (12 caractères au moins)', { type: 'password', autocomplete: 'new-password', required: true }),
      field('setup-confirm', 'Mot de passe (confirmation)', { type: 'password', autocomplete: 'new-password', required: true }),
      message,
      h('button', { type: 'submit', class: 'primary', text: 'Créer le compte et entrer' }));
    form.addEventListener('submit', async (event) => {
      event.preventDefault();
      const value = (id) => form.querySelector('#' + id).value;
      if (value('setup-password') !== value('setup-confirm')) { fail('Les deux mots de passe sont différents.'); return; }
      const r = await api('POST', '/api/session/setup', { code: value('setup-code'), displayName: value('setup-name'), login: value('setup-login'), password: value('setup-password') });
      if (r.ok) location.reload(); else fail((r.data && r.data.message) || 'Création impossible.');
    });
  } else {
    form = h('form', { class: 'stack', novalidate: true },
      h('h1', { text: 'Connexion' }),
      h('p', { class: 'muted', text: known && known.expired ? 'Votre session a expiré : reconnectez-vous.' : 'Console partagée Signature Manager : connectez-vous avec votre compte administrateur.' }),
      field('login-user', 'Identifiant', { type: 'text', autocomplete: 'username', required: true }),
      field('login-password', 'Mot de passe', { type: 'password', autocomplete: 'current-password', required: true }),
      message,
      h('button', { type: 'submit', class: 'primary', text: 'Se connecter' }),
      h('p', { class: 'muted small-text', text: 'Mot de passe oublié : un autre administrateur peut vous en donner un nouveau (écran Administration).' }));
    form.addEventListener('submit', async (event) => {
      event.preventDefault();
      const button = form.querySelector('button[type="submit"]');
      button.disabled = true;
      try {
        const r = await api('POST', '/api/session/login', { login: form.querySelector('#login-user').value, password: form.querySelector('#login-password').value });
        if (r.ok) location.reload(); else fail((r.data && r.data.message) || 'Connexion impossible.');
      } finally {
        button.disabled = false;
      }
    });
  }

  const screen = h('div', { class: 'login-screen', role: 'dialog', 'aria-modal': 'true', 'aria-label': 'Connexion à la console' },
    h('div', { class: 'card login-card' },
      h('div', { class: 'login-brand' }, h('span', { class: 'logo', 'aria-hidden': 'true', text: '✉' }), h('span', { class: 'brand-name', text: 'Signature Manager' })),
      form));
  document.body.append(screen);
  const first = form.querySelector('input');
  if (first) first.focus();
}
