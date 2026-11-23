import {
  h, api, icon, notify, refreshStatus, confirmDialog, alertDialog, promptDialog, contextLink, goWithReturn, routeHref,
  showAssets, emptyState, pageHeader, loadAll,
} from './core.js';
import { personalExampleHtml, ruleSentence, plural } from './ui-commun.js';
import { renderTemplateEditor as openEditor } from './ui-modeles-editeur.js';
import {
  pendingBadge, usageLine, popupMenu, beforeAfter, isAddition, isRemovalOnly, additionRuleOf, openHref, wizardHref, wizardOf,
  peopleHref, recipientsHref, ruleHref, rulesUsing,
} from './ui-modeles-commun.js';

// Écran « Signatures et bannières » (chantier R1 de la refonte) : catalogue en deux familles — signatures de
// l'organisation (elles remplacent la signature de chacun) et bannières ou images ajoutées sous la signature de chacun —
// avec, en tête, les trois façons d'agir et leur « avant / après ». Création guidée à partir d'une disposition de départ ;
// l'éditeur est dans ui-modeles-editeur.js (#/templates/<id>, #/templates/nouveau?depart=…&nom=…).
// Règle de sécurité de la console : aucune donnée insérée par innerHTML ; le HTML des signatures (rendu et assaini par
// le serveur) n'est affiché que dans des iframes « sandbox » sans script.

export async function renderTemplates(main, id, params) {
  if (id) {
    await openEditor(main, id, params || new URLSearchParams());
    return;
  }

  // En tête : ce que l'on peut faire, en trois boutons ; les explications (avant / après) sont repliées en bas.
  const head = pageHeader({
    title: 'Signatures et bannières',
    description: 'Ce qui apparaît sous les e-mails. Modifiez une signature, choisissez qui la reçoit, puis « Envoyer aux PC ».',
    actions: [
      h('button', { type: 'button', class: 'primary', id: 'tpl-create', onclick: () => openCreateDialog() }, icon('plus'), h('span', { text: 'Créer une signature' })),
      h('a', { class: 'btn-link', href: '#/banniere', id: 'tpl-add-banner' }, icon('banner'), h('span', { text: 'Ajouter une bannière' })),
      h('a', { class: 'btn-link', href: '#/image', id: 'tpl-replace-image' }, icon('swap'), h('span', { text: 'Retirer ou remplacer une image' })),
    ],
  });

  const res = await api('GET', '/api/templates/overview');
  if (!res.ok || !Array.isArray(res.data)) {
    main.replaceChildren(head, h('div', { class: 'unavailable-box', role: 'alert' },
      icon('alert'), h('p', { text: 'Catalogue indisponible : la console n\'a pas pu calculer qui reçoit chaque signature.' }),
      h('button', { type: 'button', onclick: () => renderTemplates(main), text: 'Réessayer' })));
    return;
  }

  const all = res.data;
  const signatures = all.filter((t) => !isAddition(t));
  const additions = all.filter((t) => isAddition(t));
  // Recherche seulement pour un grand catalogue ; le nombre de résultats n'apparaît que pendant une recherche.
  const search = all.length > 6
    ? h('input', { type: 'search', class: 'tpl-search', id: 'tpl-search', placeholder: 'Rechercher une signature ou une bannière…', 'aria-label': 'Rechercher une signature ou une bannière' })
    : null;
  const count = search ? h('p', { class: 'muted small-text', 'aria-live': 'polite' }) : null;
  const signatureGrid = h('div', { class: 'tpl-grid tpl-list', id: 'tpl-grid-signatures' });
  const additionGrid = h('div', { class: 'tpl-grid tpl-list', id: 'tpl-grid-bannieres' });
  const draw = () => {
    const q = search ? search.value.trim().toLocaleLowerCase('fr') : '';
    const keep = (list) => (q ? list.filter((t) => t.name.toLocaleLowerCase('fr').includes(q)) : list);
    const shownSignatures = keep(signatures);
    const shownAdditions = keep(additions);
    signatureGrid.replaceChildren(...(shownSignatures.length ? shownSignatures.map((t) => templateCard(t, main))
      : [emptyState({ icon: 'template', title: q ? 'Aucune signature ne correspond.' : 'Aucune signature de l\'organisation pour l\'instant', text: q ? '' : 'Créez-en une à partir d\'une disposition prête à l\'emploi.' })]));
    additionGrid.replaceChildren(...(shownAdditions.length ? shownAdditions.map((t) => templateCard(t, main))
      : [emptyState({
        icon: 'banner', title: q ? 'Aucune bannière ne correspond.' : 'Aucune bannière pour l\'instant',
        text: q ? '' : 'Ajoutez une bannière de campagne sous la signature de chacun, pour les personnes et les dates de votre choix.',
        action: q ? null : h('a', { class: 'btn-link', href: '#/banniere' }, icon('banner'), h('span', { text: 'Ajouter une bannière' })),
      })]));
    if (count) count.textContent = q ? (shownSignatures.length + shownAdditions.length) + ' sur ' + all.length : '';
  };
  if (search) search.addEventListener('input', draw);
  draw();

  const family = ({ id: sectionId, title, text, actions, grid, total }) => h('section', { class: 'tpl-family', id: sectionId, 'aria-labelledby': sectionId + '-titre' },
    h('div', { class: 'tpl-family-head' },
      h('div', { class: 'tpl-family-text' },
        h('h2', { id: sectionId + '-titre' }, title, h('span', { class: 'tpl-family-count', text: String(total) })),
        h('p', { class: 'muted', text })),
      actions ? h('div', { class: 'row' }, actions) : null),
    grid);

  main.replaceChildren(head, nowSummary(all),
    search ? h('div', { class: 'row tpl-toolbar' }, search, count) : '',
    family({
      id: 'tpl-famille-signatures', title: 'Signatures', total: signatures.length, grid: signatureGrid,
      text: 'Chaque personne en reçoit une, remplie avec ses informations (« Personnes et services »).',
    }),
    family({
      id: 'tpl-famille-bannieres', title: 'Bannières et images sous la signature', total: additions.length, grid: additionGrid,
      text: 'Elles s\'ajoutent sous la signature de chacun, sans la remplacer.',
    }),
    h('details', { class: 'tpl-how', id: 'tpl-how' },
      h('summary', { text: 'Comment ça marche ? Les trois façons de changer les signatures' }),
      actionsBand()));
}

// « En ce moment » : en une phrase par signature, qui reçoit quoi aujourd'hui, et ce qui est programmé. On sait
// où l'on en est avant de modifier quoi que ce soit.
function nowSummary(all) {
  const today = all.filter((t) => t.persons > 0).sort((a, b) => b.persons - a.persons);
  const lines = today.map((t) => h('li', {},
    isAddition(t) ? h('span', { text: (isRemovalOnly(t) ? 'Retrait d\'image ' : 'Bannière ') }) : null,
    h('a', { href: openHref(t), text: '« ' + t.name + ' »' }),
    h('span', { text: isAddition(t) ? ' : sous la signature de ' + plural(t.persons, 'personne', 'personnes') + '.' : ' : ' + plural(t.persons, 'personne la reçoit', 'personnes la reçoivent') + '.' })));
  const soon = all.filter((t) => t.persons === 0 && (t.upcoming || []).some((u) => u.persons > 0)).map((t) => {
    const next = (t.upcoming || []).find((u) => u.persons > 0);
    return h('li', { class: 'muted' }, h('span', { text: 'À venir : ' }), h('a', { href: openHref(t), text: '« ' + t.name + ' »' }),
      h('span', { text: ' pour ' + plural(next.persons, 'personne', 'personnes') + ' à partir du ' + dayLabel(next.date) + '.' }));
  });
  const unused = all.filter((t) => !isAddition(t) && t.persons === 0 && !(t.upcoming || []).some((u) => u.persons > 0));
  return h('section', { class: 'card tpl-now', id: 'tpl-now', 'aria-labelledby': 'tpl-now-title' },
    h('h2', { id: 'tpl-now-title', text: 'En ce moment' }),
    lines.length || soon.length
      ? h('ul', { class: 'tpl-now-list' }, ...lines, ...soon)
      : h('p', { class: 'muted', text: 'Personne ne reçoit encore de signature de la console : créez une signature, puis choisissez qui la reçoit.' }),
    unused.length ? h('p', { class: 'muted small-text', text: plural(unused.length, 'signature n\'est reçue par personne', 'signatures ne sont reçues par personne') + ' : ' + unused.map((t) => '« ' + t.name + ' »').join(', ') + '.' }) : null);
}

const dayLabel = (iso) => {
  const d = new Date(iso + 'T12:00:00');
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleDateString('fr-FR', { day: 'numeric', month: 'long' });
};

export async function renderTemplateEditor(main, id, params) {
  await openEditor(main, id, params || new URLSearchParams());
}

// ---------- les trois façons d'agir, avec leur « avant / après » ----------

function actionsBand() {
  const tile = ({ kind, title, text }) => h('div', { class: 'tpl-way', 'data-kind': kind },
    h('div', { class: 'tpl-way-text' }, h('h2', { class: 'tpl-way-title', text: title }), h('p', { class: 'muted small-text', text })),
    beforeAfter(kind));
  return h('section', { class: 'tpl-ways', 'aria-label': 'Trois façons de changer les signatures' },
    tile({ kind: 'organisation', title: 'Créer une signature', text: 'Remplace la signature de chacun par une signature commune, pour les personnes choisies.' }),
    tile({ kind: 'ajout', title: 'Ajouter une bannière', text: 'Chacun garde sa signature ; une bannière s\'ajoute dessous (campagne, événement).' }),
    tile({ kind: 'image', title: 'Retirer ou remplacer une image', text: 'Un ancien logo, plusieurs logos différents ou toutes les images sont retirés, et remplacés si vous le souhaitez ; le texte est conservé.' }));
}

// ---------- carte d'une signature ou d'une bannière ----------

const thumbDoc = (html) => '<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:12px;background:#fff;font-family:Arial,sans-serif">' + showAssets(html) + '</body></html>';

// Miniature : aucun script possible (sandbox sans « allow-scripts »), non focalisable, ignorée par les lecteurs d'écran.
export function thumbnailFrame(html, title) {
  return h('iframe', { sandbox: 'allow-same-origin', srcdoc: thumbDoc(html), tabindex: '-1', title, loading: 'lazy' });
}

const assetUrl = (name) => '/api/assets/' + encodeURIComponent(String(name).replace(/^asset:/, ''));

function thumbnail(t) {
  // Image retirée : l'ancienne image recherchée, barrée ; ce qui est conservé est dit en clair.
  if (isRemovalOnly(t) && t.removeAllImages) {
    return h('div', { class: 'tpl-thumb tpl-thumb-removal' },
      h('p', { class: 'small-text', text: 'Toutes les images de la signature de chacun sont retirées (anciens logos, photo, icônes) ; le texte est conservé.' }));
  }
  if (isRemovalOnly(t)) {
    return h('div', { class: 'tpl-thumb tpl-thumb-removal' },
      h('div', { class: 'tpl-removal-images' }, (t.removeImages || []).slice(0, 3).map((name) => h('span', { class: 'tpl-removal-image' }, h('img', { src: assetUrl(name), alt: '' })))),
      h('p', { class: 'small-text', text: (t.removeImages.length > 1 ? 'Ces images sont retirées' : 'Cette image est retirée') + ' de la signature de chacun ; le reste est conservé.' }));
  }
  if (!t.thumbnail) return h('div', { class: 'tpl-thumb tpl-thumb-empty' }, h('span', { text: t.errors ? 'Aperçu indisponible : à corriger' : 'Aperçu indisponible' }));
  // Bannière : sous un exemple de signature personnelle (la vraie est sur le PC de chacun).
  const html = isAddition(t) && t.addition !== undefined && t.addition !== null ? personalExampleHtml() + t.addition : t.thumbnail;
  return h('div', { class: 'tpl-thumb', 'aria-hidden': 'true' }, thumbnailFrame(html, 'Miniature de ' + t.name));
}

// Carte : miniature, nom (état seulement s'il y a quelque chose à envoyer, erreurs), une ligne d'utilisation réelle,
// « Modifier » et le menu « ⋯ ».
function templateCard(t, main) {
  const href = openHref(t);
  const wizard = wizardHref(t);
  const card = h('article', { class: 'card tpl-card' + (isAddition(t) ? ' tpl-card-addition' : ''), 'data-template': t.id, 'aria-labelledby': 'tpl-title-' + t.id });
  const usage = { persons: t.persons, upcoming: t.upcoming, rules: t.rules };
  const kind = isRemovalOnly(t) ? 'Image retirée' : isAddition(t) ? 'Bannière' : null;
  card.append(
    h('a', { class: 'tpl-thumb-link', href, tabindex: '-1', 'aria-hidden': 'true' }, thumbnail(t)),
    h('div', { class: 'tpl-body' },
      h('div', { class: 'tpl-name' },
        h('h3', { id: 'tpl-title-' + t.id }, h('a', { href, text: t.name })),
        kind ? h('span', { class: 'pill info tpl-kind', title: 'Ajoutée sous la signature de chacun, sans la remplacer', text: kind }) : null,
        pendingBadge(t.state, t.id),
        t.errors ? h('span', { class: 'pill danger', text: t.errors + (t.errors > 1 ? ' erreurs' : ' erreur') }) : null),
      h('p', { class: 'tpl-usage' }, ...usageLine(usage, t.id)),
      h('div', { class: 'row tpl-actions' },
        h('a', { class: 'btn-link tpl-edit', href, 'aria-label': 'Modifier « ' + t.name + ' »' + (wizard ? ' (destinataires et dates compris)' : '') }, icon('pen'), h('span', { text: wizard ? 'Modifier' : 'Modifier la signature' })),
        wizard ? null : h('button', { type: 'button', class: 'small tpl-who', onclick: () => goWithReturn(recipientsHref(t.id)), text: t.persons > 0 || (t.upcoming || []).length ? 'Changer qui la reçoit' : 'Choisir qui la reçoit' }),
        actionsMenu(t, main))));
  return card;
}

// Menu « ⋯ » : destinataires, qui la reçoit, mise en page détaillée (bannière de l'assistant), renommer, dupliquer,
// supprimer.
function actionsMenu(t, main) {
  const trigger = h('button', {
    type: 'button', class: 'small tpl-menu-button', 'aria-label': 'Plus d\'actions pour « ' + t.name + ' »', title: 'Plus d\'actions',
  }, h('span', { 'aria-hidden': 'true', text: '⋯' }));
  const wizard = wizardHref(t);
  const rules = rulesUsing(t.id).filter((r) => r.layer !== 'Addition');
  const reached = t.persons > 0 || (t.upcoming || []).some((u) => u.persons > 0);
  return popupMenu({
    trigger,
    label: 'Actions pour « ' + t.name + ' »',
    items: [
      reached ? { label: 'Voir qui la reçoit', onSelect: () => goWithReturn(peopleHref(t.id)) } : null,
      ...rules.map((r) => ({ label: 'Destinataires : ' + ruleSentence(r).textContent.replace(/\.$/, ''), kind: 'tpl-menu-rule', attrs: { 'data-rule': r.id }, onSelect: () => goWithReturn(ruleHref(r.id)) })),
      wizard ? { label: 'Mise en page détaillée…', onSelect: () => goWithReturn('#/templates/' + encodeURIComponent(t.id)) } : null,
      { separator: true },
      { label: 'Renommer…', onSelect: () => renameTemplate(t, main) },
      { label: 'Dupliquer', onSelect: () => duplicateTemplate(t) },
      { label: 'Supprimer…', kind: 'danger', onSelect: () => deleteTemplate(t, main) },
    ],
  });
}

const what = (t) => (isAddition(t) ? 'la bannière' : 'la signature');

async function renameTemplate(t, main) {
  const name = await promptDialog({
    title: 'Renommer ' + what(t), label: 'Nouveau nom', value: t.name, confirmLabel: 'Renommer',
    help: 'Pour la retrouver ici ; il n\'apparaît pas dans la signature.',
    validate: (v) => (!v ? 'Donnez un nom.' : v.length > 80 ? 'Nom trop long (80 caractères au plus).' : ''),
  });
  if (name === null || name === t.name) return;
  const r = await api('PUT', '/api/templates/' + encodeURIComponent(t.id) + '/name', { name });
  if (!r.ok) { notify((r.data && r.data.message) || 'Renommage impossible.', { kind: 'error' }); return; }
  notify('Nouveau nom : « ' + r.data.name + ' ».', { kind: 'success' });
  await refreshStatus();
  await loadAll();
  await renderTemplates(main);
}

async function duplicateTemplate(t) {
  // Bannière préparée avec l'assistant : la copie reprend ses destinataires et ses dates, en brouillon.
  const rule = additionRuleOf(t.id);
  if (rule) {
    const r = await api('POST', '/api/rules/' + encodeURIComponent(rule.id) + '/action', { action: 'dupliquer' });
    if (!r.ok) { notify((r.data && r.data.message) || 'Duplication impossible.', { kind: 'error' }); return; }
    notify('Copie créée en brouillon, avec les mêmes destinataires et les mêmes dates : rien n\'est envoyé.', { kind: 'success' });
    await refreshStatus();
    location.hash = '#/' + wizardOf(t) + '/' + encodeURIComponent(r.data.rule.id);
    return;
  }
  const r = await api('POST', '/api/templates', { name: ('Copie de ' + t.name).slice(0, 80), copyFrom: t.id });
  if (!r.ok) { notify((r.data && r.data.message) || 'Duplication impossible.', { kind: 'error' }); return; }
  notify('Copie créée : « ' + r.data.name + ' ». Personne ne la reçoit pour l\'instant.', { kind: 'success' });
  await refreshStatus();
  location.hash = '#/templates/' + encodeURIComponent(r.data.id);
}

async function deleteTemplate(t, main) {
  const rules = rulesUsing(t.id);
  const signatureRules = rules.filter((r) => r.layer !== 'Addition');
  // Signature choisie pour des destinataires : on ne la supprime pas (ils n'auraient plus rien) ; on dit où la changer.
  if (signatureRules.length) {
    await alertDialog({
      title: 'Suppression impossible',
      message: 'La signature « ' + t.name + ' » est choisie pour ' + plural(signatureRules.length, 'groupe de destinataires', 'groupes de destinataires') + '. Choisissez-leur une autre signature avant de la supprimer.',
      details: h('ul', { class: 'tpl-dialog-list' }, signatureRules.map((r) => {
        const link = contextLink({ href: ruleHref(r.id), text: 'Ouvrir « ' + ruleSentence(r).textContent.replace(/\.$/, '') + ' »' });
        link.addEventListener('click', () => { const d = link.closest('dialog'); if (d) d.close(''); });
        return h('li', {}, link);
      })),
    });
    return;
  }
  // Bannière : ses destinataires (règles d'ajout) disparaissent avec elle.
  const reach = t.persons > 0 ? ' Elle ne sera plus ajoutée sous la signature de ' + plural(t.persons, 'personne', 'personnes') + ' après le prochain envoi aux PC.' : '';
  const ok = await confirmDialog({
    title: 'Supprimer ' + what(t) + ' « ' + t.name + ' » ?',
    message: rules.length
      ? 'Ses destinataires et ses dates sont supprimés avec elle.' + reach + ' Rien ne change sur les PC avant cet envoi.'
      : 'Personne ne la reçoit. La suppression est définitive (les envois déjà faits restent dans l\'historique).',
    confirmLabel: 'Supprimer', danger: true,
  });
  if (!ok) return;
  for (const rule of rules) {
    const r = await api('POST', '/api/rules/' + encodeURIComponent(rule.id) + '/action', { action: 'supprimer' });
    if (!r.ok) { notify((r.data && r.data.message) || 'Suppression impossible.', { kind: 'error' }); await renderTemplates(main); return; }
  }
  const r = await api('DELETE', '/api/templates/' + encodeURIComponent(t.id));
  if (!r.ok) { notify((r.data && r.data.message) || 'Suppression impossible.', { kind: 'error' }); return; }
  notify((isAddition(t) ? 'Bannière' : 'Signature') + ' « ' + t.name + ' » supprimée.' + (reach ? ' Elle disparaîtra des PC au prochain envoi.' : ''), { kind: 'success' });
  await refreshStatus();
  await loadAll();
  await renderTemplates(main);
}

// ---------- création guidée : disposition de départ, nom, puis éditeur (rien n'est enregistré avant « Enregistrer ») ----------

let dialogCounter = 0;

// Dispositions proposées pour une signature de l'organisation (« Vierge » en dernier). Les bannières sous la signature
// de chacun passent par « Ajouter une bannière ».
const STARTER_NAMES = { institutionnelle: 'Avec logo et coordonnées', compacte: 'Compacte, sans image', banniere: 'Avec une bannière en bas', vierge: 'Vierge' };
const STARTER_TEXT = {
  institutionnelle: 'Logo à gauche ; nom, fonction et coordonnées à droite ; mentions en bas.',
  compacte: 'Trois lignes : nom, fonction, téléphone et e-mail.',
  banniere: 'Nom, fonction, coordonnées, puis une bannière cliquable (événement, campagne).',
  vierge: 'Seulement le nom : ajoutez vous-même logo, coordonnées et couleurs.',
};

export async function openCreateDialog() {
  const r = await api('GET', '/api/templates/starters');
  if (!r.ok || !Array.isArray(r.data) || !r.data.length) {
    notify('Dispositions de départ indisponibles : réessayez dans un instant.', { kind: 'error' });
    return;
  }
  const starters = r.data.filter((s) => s.id !== 'complement' && !isAddition(s.template))
    .sort((a, b) => (a.id === 'vierge') - (b.id === 'vierge'));
  const n = ++dialogCounter;
  const titleId = 'tpl-create-title-' + n;
  const nameInput = h('input', { type: 'text', id: 'tpl-create-name', maxlength: '80', placeholder: 'Ex. : Signature de la mairie', autocomplete: 'off', 'aria-describedby': 'tpl-create-name-help' });
  const nameError = h('p', { class: 'field-error', role: 'alert', hidden: true });
  let chosen = starters[0].id;
  const group = h('div', { class: 'tpl-starters', role: 'radiogroup', 'aria-labelledby': 'tpl-starters-label-' + n },
    starters.map((s, i) => {
      const radio = h('input', { type: 'radio', name: 'tpl-starter-' + n, value: s.id, checked: i === 0, class: 'tpl-starter-radio', 'aria-describedby': 'tpl-starter-desc-' + s.id });
      radio.addEventListener('change', () => { if (radio.checked) chosen = s.id; });
      return h('label', { class: 'tpl-starter', 'data-starter': s.id },
        radio,
        h('span', { class: 'tpl-starter-thumb', 'aria-hidden': 'true' }, thumbnailFrame(s.thumbnail, 'Disposition ' + (STARTER_NAMES[s.id] || s.name))),
        h('span', { class: 'tpl-starter-name', text: STARTER_NAMES[s.id] || s.name }),
        h('span', { class: 'tpl-starter-desc muted small-text', id: 'tpl-starter-desc-' + s.id, text: STARTER_TEXT[s.id] || s.description }));
    }));
  const bannerLink = h('a', { href: '#/banniere', onclick: () => dialog.close(''), text: 'Ajouter une bannière' });
  const dialog = h('dialog', { class: 'dialog dialog-wide tpl-create-dialog', 'aria-labelledby': titleId },
    h('div', { class: 'dialog-head' }, h('h2', { id: titleId, text: 'Créer une signature de l\'organisation' })),
    h('div', { class: 'dialog-body' },
      h('p', { class: 'muted', text: 'Elle remplacera la signature de chacun, pour les personnes que vous choisirez ensuite. Partez d\'une disposition : tout reste modifiable, et rien n\'est créé avant « Enregistrer ».' }),
      h('p', { class: 'tpl-create-label', id: 'tpl-starters-label-' + n, text: 'Disposition de départ' }),
      group,
      h('div', { class: 'field' },
        h('label', { for: 'tpl-create-name', text: 'Nom de la signature' }),
        nameInput,
        h('p', { class: 'field-help', id: 'tpl-create-name-help', text: 'Pour la retrouver ici ; il n\'apparaît pas dans la signature.' }),
        nameError),
      h('p', { class: 'tpl-create-other small-text' }, icon('info'), h('span', { text: 'Vous voulez seulement ajouter une bannière sous la signature de chacun, sans la remplacer ? ' }), bannerLink)),
    h('div', { class: 'dialog-actions' },
      h('button', { type: 'button', onclick: () => dialog.close(''), text: 'Annuler' }),
      h('button', { type: 'button', class: 'primary', id: 'tpl-create-continue', onclick: () => submit(), text: 'Continuer' })));
  function submit() {
    const name = nameInput.value.trim();
    const message = !name ? 'Donnez un nom à la signature.' : name.length > 80 ? 'Nom trop long (80 caractères au plus).' : '';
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
  dialog.addEventListener('click', (e) => { if (e.target === dialog) dialog.close(''); });
  document.body.append(dialog);
  dialog.showModal();
  group.querySelector('input').focus();
  const result = await new Promise((resolve) => dialog.addEventListener('close', () => resolve(dialog.returnValue)));
  dialog.remove();
  if (result !== 'ok') {
    if (opener && opener.isConnected && !location.hash.startsWith('#/banniere')) opener.focus();
    return;
  }
  location.hash = routeHref('templates', 'nouveau', { depart: chosen, nom: nameInput.value.trim() });
}
