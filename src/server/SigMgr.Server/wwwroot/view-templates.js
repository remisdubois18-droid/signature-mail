import {
  h, api, icon, notify, refreshStatus, confirmDialog, alertDialog, promptDialog, contextLink, goWithReturn, routeHref,
  showAssets, emptyState,
} from './core.js';
import { renderTemplateEditor as openEditor } from './ui-modeles-editeur.js';
import { stateBadge, usageLine, rulesLine } from './ui-modeles-commun.js';

// Écran « Modèles de signature » : catalogue (miniature, état, utilisation réelle, menu d'actions) et création guidée à
// partir d'un point de départ ; l'éditeur est dans ui-modeles-editeur.js (#/templates/<id>, #/templates/nouveau?…).
// Règle de sécurité de la console : aucune donnée insérée par innerHTML ; le HTML des signatures (rendu et assaini
// par le serveur) n'est affiché que dans des iframes « sandbox » sans script.

export async function renderTemplates(main, id, params) {
  if (id) {
    await openEditor(main, id, params || new URLSearchParams());
    return;
  }

  const head = h('div', { class: 'page-head' },
    h('div', { class: 'page-head-text' },
      h('h1', { text: 'Modèles de signature' }),
      h('p', { class: 'muted', text: 'Un modèle décrit la mise en page ; les informations de chaque personne viennent de l\'annuaire. Les affectations décident qui reçoit quel modèle.' })),
    h('div', { class: 'row page-actions' },
      h('button', { type: 'button', class: 'primary', id: 'tpl-create', onclick: () => openCreateDialog() }, icon('plus'), h('span', { text: 'Créer un modèle' }))));

  const res = await api('GET', '/api/templates/overview');
  if (!res.ok || !Array.isArray(res.data)) {
    main.replaceChildren(head, h('div', { class: 'unavailable-box', role: 'alert' },
      icon('alert'), h('p', { text: 'Catalogue indisponible : la console n\'a pas pu calculer l\'utilisation des modèles.' }),
      h('button', { type: 'button', onclick: () => renderTemplates(main), text: 'Réessayer' })));
    return;
  }

  const templates = res.data;
  if (!templates.length) {
    main.replaceChildren(head, emptyState({
      icon: 'template', title: 'Aucun modèle pour l\'instant',
      text: 'Créez votre premier modèle à partir d\'une mise en page prête à l\'emploi.',
      action: h('button', { type: 'button', class: 'primary', onclick: () => openCreateDialog(), text: 'Créer un modèle' }),
    }));
    return;
  }

  const grid = h('div', { class: 'tpl-grid' });
  const count = h('p', { class: 'muted small-text', 'aria-live': 'polite' });
  const search = templates.length > 6
    ? h('input', { type: 'search', class: 'tpl-search', placeholder: 'Rechercher un modèle…', 'aria-label': 'Rechercher un modèle' })
    : null;
  const draw = () => {
    const q = search ? search.value.trim().toLocaleLowerCase('fr') : '';
    const shown = q ? templates.filter((t) => t.name.toLocaleLowerCase('fr').includes(q)) : templates;
    grid.replaceChildren(...shown.map((t) => templateCard(t, main)));
    count.textContent = q ? shown.length + ' modèle(s) sur ' + templates.length : templates.length + (templates.length > 1 ? ' modèles' : ' modèle');
  };
  if (search) search.addEventListener('input', draw);
  draw();
  main.replaceChildren(head, h('div', { class: 'row tpl-toolbar' }, search, count), grid);
}

export async function renderTemplateEditor(main, id, params) {
  await openEditor(main, id, params || new URLSearchParams());
}

// ---------- carte d'un modèle ----------

function thumbnail(t) {
  if (!t.thumbnail) {
    return h('div', { class: 'tpl-thumb tpl-thumb-empty' },
      h('span', { text: t.errors ? 'Aperçu indisponible : ' + t.errors + ' erreur(s) à corriger dans l\'éditeur' : 'Aperçu indisponible' }));
  }
  return h('div', { class: 'tpl-thumb', 'aria-hidden': 'true' }, thumbnailFrame(t.thumbnail, 'Miniature de ' + t.name));
}

// Miniature : aucun script possible (sandbox sans « allow-scripts »), non focalisable, ignorée par les lecteurs d'écran.
export function thumbnailFrame(html, title) {
  const doc = '<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:12px;background:#fff">' + showAssets(html) + '</body></html>';
  return h('iframe', { sandbox: 'allow-same-origin', srcdoc: doc, tabindex: '-1', title, loading: 'lazy' });
}

function templateCard(t, main) {
  const editHref = '#/templates/' + encodeURIComponent(t.id);
  const card = h('article', { class: 'card tpl-card', 'data-template': t.id, 'aria-labelledby': 'tpl-title-' + t.id });
  const usage = { persons: t.persons, upcoming: t.upcoming, rules: t.rules, today: null };
  card.append(
    h('a', { class: 'tpl-thumb-link', href: editHref, tabindex: '-1', 'aria-hidden': 'true' }, thumbnail(t)),
    h('div', { class: 'tpl-body' },
      h('div', { class: 'tpl-name' },
        h('h2', { id: 'tpl-title-' + t.id }, h('a', { href: editHref, text: t.name })),
        stateBadge(t.state, t.publishedVersion),
        t.placement === 'AppendToPersonal' ? h('span', { class: 'pill info', title: 'Ajouté sous la signature que chaque personne a écrite dans Outlook', text: 'Complément' }) : null,
        t.isExpert ? h('span', { class: 'pill info', text: 'HTML expert' }) : null,
        t.errors ? h('span', { class: 'pill danger', text: t.errors + (t.errors > 1 ? ' erreurs' : ' erreur') }) : null),
      h('p', { class: 'tpl-usage' }, ...usageLine(usage, t.id)),
      t.rules && t.rules.length ? h('p', { class: 'muted small-text tpl-rules' }, ...rulesLine(t.rules)) : null,
      h('div', { class: 'row tpl-actions' },
        h('button', { type: 'button', class: 'primary small', onclick: () => { location.hash = editHref; }, text: 'Modifier', 'aria-label': 'Modifier « ' + t.name + ' »' }),
        actionsMenu(t, main))));
  return card;
}

// Menu secondaire « Plus d'actions » (bouton de menu, flèches haut/bas, Échap pour fermer).
function actionsMenu(t, main) {
  const items = [
    ['Affecter cette signature', () => goWithReturn(routeHref('rules', null, { nouvelle: 1, modele: t.id }))],
    ['Renommer…', () => renameTemplate(t, main)],
    ['Dupliquer', () => duplicateTemplate(t)],
    ['Supprimer…', () => deleteTemplate(t, main), 'danger'],
  ];
  const menuId = 'tpl-menu-' + t.id;
  const trigger = h('button', {
    type: 'button', class: 'small tpl-menu-button', 'aria-haspopup': 'menu', 'aria-expanded': 'false', 'aria-controls': menuId,
    'aria-label': 'Plus d\'actions pour « ' + t.name + ' »', title: 'Plus d\'actions',
  }, h('span', { 'aria-hidden': 'true', text: '⋯' }), h('span', { text: 'Plus' }));
  const menu = h('div', { class: 'tpl-menu', role: 'menu', id: menuId, hidden: true, 'aria-label': 'Actions pour « ' + t.name + ' »' },
    items.map(([label, action, kind]) => h('button', {
      type: 'button', role: 'menuitem', tabindex: '-1', class: 'tpl-menu-item' + (kind ? ' ' + kind : ''), text: label,
      onclick: () => { close(false); action(); },
    })));
  const entries = () => [...menu.querySelectorAll('[role="menuitem"]')];
  const outside = (e) => { if (!wrap.contains(e.target)) close(false); };
  function open(focusLast = false) {
    menu.hidden = false;
    trigger.setAttribute('aria-expanded', 'true');
    const list = entries();
    (focusLast ? list[list.length - 1] : list[0]).focus();
    document.addEventListener('mousedown', outside);
  }
  function close(restore = true) {
    if (menu.hidden) return;
    menu.hidden = true;
    trigger.setAttribute('aria-expanded', 'false');
    document.removeEventListener('mousedown', outside);
    if (restore) trigger.focus();
  }
  trigger.addEventListener('click', () => (menu.hidden ? open() : close()));
  trigger.addEventListener('keydown', (e) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); open(); }
    if (e.key === 'ArrowUp') { e.preventDefault(); open(true); }
  });
  menu.addEventListener('keydown', (e) => {
    const list = entries();
    const i = list.indexOf(document.activeElement);
    if (e.key === 'ArrowDown') { e.preventDefault(); list[(i + 1) % list.length].focus(); }
    if (e.key === 'ArrowUp') { e.preventDefault(); list[(i - 1 + list.length) % list.length].focus(); }
    if (e.key === 'Home') { e.preventDefault(); list[0].focus(); }
    if (e.key === 'End') { e.preventDefault(); list[list.length - 1].focus(); }
    if (e.key === 'Escape') { e.preventDefault(); close(); }
    if (e.key === 'Tab') close(false);
  });
  const wrap = h('div', { class: 'tpl-menu-wrap' }, trigger, menu);
  return wrap;
}

async function renameTemplate(t, main) {
  const name = await promptDialog({
    title: 'Renommer le modèle', label: 'Nouveau nom du modèle', value: t.name, confirmLabel: 'Renommer',
    validate: (v) => (!v ? 'Donnez un nom au modèle.' : v.length > 80 ? 'Nom trop long (80 caractères au plus).' : ''),
  });
  if (name === null || name === t.name) return;
  const r = await api('PUT', '/api/templates/' + encodeURIComponent(t.id) + '/name', { name });
  if (!r.ok) { notify((r.data && r.data.message) || 'Renommage impossible.', { kind: 'error' }); return; }
  notify('Modèle renommé : « ' + r.data.name + ' ».', { kind: 'success' });
  await refreshStatus();
  await renderTemplates(main);
}

async function duplicateTemplate(t) {
  const r = await api('POST', '/api/templates', { name: ('Copie de ' + t.name).slice(0, 80), copyFrom: t.id });
  if (!r.ok) { notify((r.data && r.data.message) || 'Duplication impossible.', { kind: 'error' }); return; }
  notify('Copie créée : « ' + r.data.name + ' ». Elle n\'est affectée à personne.', { kind: 'success' });
  await refreshStatus();
  location.hash = '#/templates/' + encodeURIComponent(r.data.id);
}

async function deleteTemplate(t, main) {
  const rules = t.rules || [];
  if (rules.length) {
    await alertDialog({
      title: 'Suppression impossible',
      message: 'Le modèle « ' + t.name + ' » est utilisé par ' + (rules.length === 1 ? 'l\'affectation ' : 'les affectations ') + rules.map((r) => '« ' + r.name + ' »').join(', ') + '. Choisissez un autre modèle dans ces affectations avant de le supprimer.',
      details: h('ul', { class: 'tpl-dialog-list' }, rules.map((r) => {
        const link = contextLink({ href: routeHref('rules', null, { regle: r.id }), text: 'Ouvrir l\'affectation « ' + r.name + ' »' });
        link.addEventListener('click', () => { const d = link.closest('dialog'); if (d) d.close(''); });
        return h('li', {}, link);
      })),
    });
    return;
  }
  const ok = await confirmDialog({
    title: 'Supprimer le modèle « ' + t.name + ' » ?',
    message: 'Il n\'est utilisé par aucune affectation. La suppression est définitive (les versions déjà publiées restent dans l\'historique).',
    confirmLabel: 'Supprimer', danger: true,
  });
  if (!ok) return;
  const r = await api('DELETE', '/api/templates/' + encodeURIComponent(t.id));
  if (!r.ok) { notify((r.data && r.data.message) || 'Suppression impossible.', { kind: 'error' }); return; }
  notify('Modèle « ' + t.name + ' » supprimé.', { kind: 'success' });
  await refreshStatus();
  await renderTemplates(main);
}

// ---------- création guidée : point de départ, nom, puis éditeur (rien n'est enregistré avant « Enregistrer ») ----------

let dialogCounter = 0;

export async function openCreateDialog() {
  const r = await api('GET', '/api/templates/starters');
  if (!r.ok || !Array.isArray(r.data) || !r.data.length) {
    notify('Points de départ indisponibles : réessayez dans un instant.', { kind: 'error' });
    return;
  }
  const starters = r.data;
  const n = ++dialogCounter;
  const titleId = 'tpl-create-title-' + n;
  const nameInput = h('input', { type: 'text', id: 'tpl-create-name', maxlength: '80', placeholder: 'Ex. : Portes ouvertes', autocomplete: 'off', 'aria-describedby': 'tpl-create-name-help' });
  const nameError = h('p', { class: 'field-error', role: 'alert', hidden: true });
  let chosen = starters[0].id;
  const group = h('div', { class: 'tpl-starters', role: 'radiogroup', 'aria-labelledby': 'tpl-starters-label-' + n },
    starters.map((s, i) => {
      const radio = h('input', { type: 'radio', name: 'tpl-starter-' + n, value: s.id, checked: i === 0, class: 'tpl-starter-radio', 'aria-describedby': 'tpl-starter-desc-' + s.id });
      radio.addEventListener('change', () => { if (radio.checked) chosen = s.id; });
      return h('label', { class: 'tpl-starter', 'data-starter': s.id },
        radio,
        h('span', { class: 'tpl-starter-thumb', 'aria-hidden': 'true' }, thumbnailFrame(s.thumbnail, 'Point de départ ' + s.name)),
        h('span', { class: 'tpl-starter-name', text: s.name }),
        h('span', { class: 'tpl-starter-desc muted small-text', id: 'tpl-starter-desc-' + s.id, text: s.description }));
    }));
  const dialog = h('dialog', { class: 'dialog dialog-wide tpl-create-dialog', 'aria-labelledby': titleId },
    h('div', { class: 'dialog-head' }, h('h2', { id: titleId, text: 'Créer un modèle' })),
    h('div', { class: 'dialog-body' },
      h('p', { id: 'tpl-starters-label-' + n, text: '1. Choisissez un point de départ (vous pourrez tout modifier ensuite) :' }),
      group,
      h('div', { class: 'field' },
        h('label', { for: 'tpl-create-name', text: '2. Nom du modèle' }),
        nameInput,
        h('p', { class: 'field-help', id: 'tpl-create-name-help', text: 'Le nom sert à le retrouver dans le catalogue et dans les affectations ; il n\'apparaît pas dans la signature.' }),
        nameError),
      h('p', { class: 'muted small-text', text: 'Rien n\'est créé tant que vous n\'avez pas cliqué sur « Enregistrer » dans l\'éditeur.' })),
    h('div', { class: 'dialog-actions' },
      h('button', { type: 'button', onclick: () => dialog.close(''), text: 'Annuler' }),
      h('button', { type: 'button', class: 'primary', id: 'tpl-create-continue', onclick: () => submit(), text: 'Continuer vers l\'éditeur' })));
  function submit() {
    const name = nameInput.value.trim();
    const message = !name ? 'Donnez un nom au modèle.' : name.length > 80 ? 'Nom trop long (80 caractères au plus).' : '';
    if (message) {
      nameError.textContent = message;
      nameError.hidden = false;
      nameInput.setAttribute('aria-invalid', 'true');
      nameInput.focus();
      return;
    }
    dialog.close('ok');
  }
  nameInput.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); submit(); } });
  nameInput.addEventListener('input', () => { nameError.hidden = true; nameInput.removeAttribute('aria-invalid'); });
  const opener = document.activeElement;
  dialog.addEventListener('cancel', () => { dialog.returnValue = ''; });
  document.body.append(dialog);
  dialog.showModal();
  group.querySelector('input').focus();
  const result = await new Promise((resolve) => dialog.addEventListener('close', () => resolve(dialog.returnValue)));
  dialog.remove();
  if (result !== 'ok') {
    if (opener && opener.isConnected) opener.focus();
    return;
  }
  location.hash = routeHref('templates', 'nouveau', { depart: chosen, nom: nameInput.value.trim() });
}
