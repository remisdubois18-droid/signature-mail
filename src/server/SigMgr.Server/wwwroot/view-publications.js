import {
  h, api, frDate, notify, issuesList, refreshStatus, navigate, momentText, lastContactText, unavailable, contextLink,
  publishNow, icon, pageHeader, badge, state, partsText, helpTip,
} from './core.js';
import { impactView } from './view-publish.js';

// ---------- vue : publications ----------
// Liste : ce qui attend d'être publié, la dernière diffusion (remontée des postes), l'historique.
// #/publications/<version> : suivi d'une publication. Formulations précises : « Version 12 publiée à 10 h 42 » décrit
// l'action de la console ; « signalée par 18 postes sur 24 connus » décrit ce que les postes ont remonté. Les compteurs
// d'adresses et de postes restent séparés (une personne peut utiliser plusieurs postes, un poste porter plusieurs comptes).
// Retour arrière : bilan de ce qui serait réappliqué AVEC L'ANNUAIRE ACTUEL avant confirmation.

const KIND = { Added: 'Ajouté', Removed: 'Supprimé', Modified: 'Modifié' };
const plural = (n, one, many) => n + ' ' + (n > 1 ? many : one);
const machine = (a) => a.machine + (a.user ? ' — ' + a.user : '');

function changeGroup(title, group) {
  if (!group || (group.added + group.removed + group.modified) === 0) return null;
  const counts = [group.added ? group.added + ' ajouté(s)' : '', group.modified ? group.modified + ' modifié(s)' : '', group.removed ? group.removed + ' supprimé(s)' : ''].filter(Boolean).join(', ');
  const listed = group.items || [];
  const rest = group.added + group.removed + group.modified - listed.length;
  return h('div', { class: 'change-group' },
    h('h4', { text: title + ' : ' + counts }),
    h('ul', { class: 'change-items' },
      listed.map((item) => h('li', { class: 'change-' + String(item.kind).toLowerCase() },
        h('span', { class: 'pill', text: KIND[item.kind] || item.kind }), ' ',
        h('span', { text: item.name }),
        item.details && item.details.length ? h('span', { class: 'muted small-text', text: ' (' + item.details.join(', ') + ')' }) : '')),
      rest > 0 ? h('li', { class: 'muted small-text', text: '… et ' + rest + ' autre(s)' }) : null));
}

function addressesSummary(diff) {
  if (!diff) return null;
  const total = diff.added + diff.removed + diff.changed;
  if (total === 0) return h('p', { class: 'small-text', text: 'Aucune adresse n\'a changé de signature.' });
  const list = (title, items, n) => (n ? h('div', {}, h('strong', { class: 'small-text', text: title }),
    h('p', { class: 'small-text address-list', text: items.join(', ') + (n > items.length ? ' … (' + n + ' au total)' : '') })) : null);
  return h('details', { class: 'address-diff' },
    h('summary', { text: [diff.changed ? plural(diff.changed, 'adresse a changé', 'adresses ont changé') + ' de signature' : '', diff.added ? plural(diff.added, 'nouvelle adresse', 'nouvelles adresses') : '', diff.removed ? plural(diff.removed, 'adresse retirée', 'adresses retirées') : ''].filter(Boolean).join(' · ') }),
    list('Signature modifiée : ', diff.changedAddresses || [], diff.changed),
    list('Nouvelles : ', diff.addedAddresses || [], diff.added),
    list('Retirées : ', diff.removedAddresses || [], diff.removed));
}

function changesView(changes, version) {
  if (!changes) return h('p', { class: 'muted small-text', text: version === 1 ? 'Première publication.' : 'Détail non disponible pour cette publication.' });
  const parts = [];
  if (!changes.hasBaseline) {
    parts.push(h('p', { class: 'muted small-text', text: 'La version ' + changes.comparedToVersion + ' a été publiée avant l\'historique détaillé : seules les adresses peuvent être comparées.' }));
  } else if (changes.templates.added + changes.templates.removed + changes.templates.modified + changes.rules.added + changes.rules.removed + changes.rules.modified + changes.persons.added + changes.persons.removed + changes.persons.modified === 0) {
    parts.push(h('p', { class: 'small-text', text: 'Aucun modèle, aucune affectation ni aucune personne modifiés depuis la version ' + changes.comparedToVersion + '.' }));
  }
  parts.push(changeGroup('Modèles', changes.templates), changeGroup('Affectations', changes.rules), changeGroup('Annuaire', changes.persons), addressesSummary(changes.addresses));
  return h('div', { class: 'stack changes' }, parts);
}

// Lecture du parc : { ok, agents, latest } ; ok faux = lecture impossible (jamais confondue avec « aucun poste »).
async function readFleet() {
  const r = await api('GET', '/api/agents');
  if (!r.ok || !r.data || !Array.isArray(r.data.agents)) return { ok: false };
  return { ok: true, agents: r.data.agents, latest: r.data.latestVersion || 0, stale: (r.data.settings && r.data.settings.staleHours) || 24 };
}

// « Version 12 signalée par 18 postes sur 24 connus » (+ plus récente, en attente).
function fleetLine(fleet, version) {
  const on = fleet.agents.filter((a) => a.appliedVersion === version).length;
  const newer = fleet.agents.filter((a) => a.appliedVersion > version).length;
  return h('p', { class: 'fleet-line' },
    h('strong', { text: 'Version ' + version + ' signalée par ' + on + ' poste' + (on > 1 ? 's' : '') + ' sur ' + plural(fleet.agents.length, 'connu', 'connus') }),
    newer ? ' · ' + plural(newer, 'poste est déjà sur une version plus récente', 'postes sont déjà sur une version plus récente') : '');
}

function meter(part, total, label) {
  const pct = total ? Math.round((part / total) * 100) : 0;
  return h('div', { class: 'meter', role: 'img', 'aria-label': label }, h('div', { class: 'meter-bar', style: 'width:' + pct + '%' }));
}

// Carte « Remontée des postes » d'une version (rechargée seule si « Réessayer »).
function fleetCard(version, isLatest, intro = () => null) {
  const box = h('section', { class: 'card stack', id: 'publication-fleet', 'aria-labelledby': 'fleet-title' });
  const draw = async () => {
    if (!box.firstChild) box.replaceChildren(h('h2', { id: 'fleet-title', text: 'Remontée des postes Outlook' }), h('p', { class: 'muted small-text', text: 'Lecture du parc…' }));
    const fleet = await readFleet();
    const title = [h('h2', { id: 'fleet-title', text: 'Remontée des postes Outlook' }), intro()];
    if (!fleet.ok) {
      box.replaceChildren(...title, unavailable({ text: 'la liste des postes n\'a pas pu être lue. La publication, elle, est bien enregistrée.', onRetry: draw }));
      return;
    }
    if (!fleet.agents.length) {
      box.replaceChildren(...title, h('p', { text: 'Aucun poste n\'a encore contacté la console : rien ne peut être signalé pour l\'instant.' }),
        h('p', { class: 'muted small-text' }, 'Les postes apparaissent dès que l\'agent est installé. ', contextLink({ href: '#/agents', text: 'Postes Outlook' })));
      return;
    }
    const on = fleet.agents.filter((a) => a.appliedVersion === version).length;
    const late = fleet.agents.filter((a) => a.appliedVersion < version);
    const rows = late.sort((a, b) => new Date(a.lastSeenUtc) - new Date(b.lastSeenUtc)).map((a) => {
      const alerts = (a.alerts || []).filter((x) => x.kind !== 'Outdated');
      return h('li', { class: 'fleet-late-item' },
        h('div', {}, contextLink({ href: '#/agents/' + encodeURIComponent(a.agentId), text: machine(a), className: 'fleet-link' }),
          h('span', { class: 'muted small-text', text: (a.accounts || []).join(', ') })),
        h('div', {}, h('span', { text: a.appliedVersion ? 'Version ' + a.appliedVersion + ' appliquée' : 'Aucune version appliquée' }),
          h('span', { class: 'muted small-text', text: lastContactText(a.lastSeenUtc) }),
          alerts.length ? h('span', { class: 'small-text warning-text', text: alerts[0].message }) : null));
    });
    box.replaceChildren(...title,
      fleetLine(fleet, version),
      meter(on, fleet.agents.length, on + ' postes sur ' + fleet.agents.length + ' ont signalé la version ' + version),
      late.length
        ? h('div', {}, h('h3', { text: plural(late.length, 'poste n\'a pas encore signalé', 'postes n\'ont pas encore signalé') + ' la version ' + version }),
          h('ul', { class: 'fleet-late' }, rows))
        : h('p', { class: 'ok-line', text: isLatest ? '✓ Tous les postes connus ont signalé cette version.' : '✓ Tous les postes connus ont signalé cette version ou une plus récente.' }),
      helpTip(['Un poste allumé applique la nouvelle version en quelques minutes ; un poste éteint l\'appliquera à son prochain démarrage.',
        'Les nombres comptent des PC : un poste peut porter plusieurs comptes Outlook, et une personne utiliser plusieurs postes.'], { label: 'Comment lire ce suivi ?' }));
  };
  draw();
  box.refresh = draw;
  return box;
}

// ---------- suivi d'une publication : #/publications/<version> ----------
async function renderFollowUp(main, version) {
  const res = await api('GET', '/api/publications');
  const items = (res.ok && Array.isArray(res.data)) ? res.data : null;
  if (!items) {
    main.replaceChildren(pageHeader({ title: 'Version ' + version }), unavailable({ title: 'Historique indisponible', text: 'la console n\'a pas pu lire les publications.', onRetry: () => navigate() }));
    return;
  }
  const p = items.find((x) => x.version === version);
  if (!p) {
    main.replaceChildren(pageHeader({ title: 'Version ' + version }), h('p', { class: 'empty', text: 'Cette version n\'existe pas.' }), h('p', {}, h('a', { href: '#/publications', text: 'Toutes les publications' })));
    return;
  }
  const latest = items[0].version;
  const isLatest = version === latest;
  const newer = items.filter((x) => x.version > version).sort((a, b) => a.version - b.version)[0];
  const withSignature = p.addresses - p.withoutSignature;
  const fleet = fleetCard(version, isLatest);
  main.replaceChildren(
    pageHeader({ title: 'Suivi de la version ' + version }),
    h('section', { class: 'card stack', id: 'publication-summary', 'aria-labelledby': 'pub-summary-title' },
      h('h2', { id: 'pub-summary-title' }, 'Version ' + version + ' publiée ' + momentText(p.publishedAtUtc).replace(/^le /, 'le ') + ' ',
        isLatest ? badge('En place', 'ok') : badge('Remplacée', 'neutral')),
      p.restoredFromVersion ? h('p', { text: 'Retour au contenu de la version ' + p.restoredFromVersion + '.' }) : null,
      !isLatest && newer ? h('p', {}, 'Remplacée par la ', h('a', { href: '#/publications/' + newer.version, text: 'version ' + newer.version }), ' publiée ' + momentText(newer.publishedAtUtc) + '.') : null,
      h('p', { class: 'small-text' }, plural(withSignature, 'adresse avec signature', 'adresses avec signature'),
        p.withoutSignature ? [' · ', contextLink({ href: '#/result/template:none', text: p.withoutSignature + ' sans signature' })] : null,
        (p.scheduledChanges || []).length ? ' · campagne : changements le ' + p.scheduledChanges.map(frDate).join(', ') : null),
      h('details', { class: 'pub-changes' },
        h('summary', { text: 'Ce qui a changé' + (p.changes && p.changes.comparedToVersion ? ' depuis la version ' + p.changes.comparedToVersion : '') }),
        changesView(p.changes, p.version))),
    fleet,
    h('p', {}, h('a', { href: '#/publications', class: 'back-link-inline' }, icon('arrow', { className: 'flip' }), ' Toutes les publications')));
  // La remontée des postes se met à jour toute seule.
  state.viewTimer = setInterval(() => { if (document.body.contains(fleet)) fleet.refresh(); }, 20000);
}

// ---------- retour arrière : bilan puis confirmation ----------
async function openRestore(entry) {
  const r = await api('GET', '/api/publications/' + entry.version + '/restore/preview');
  if (!r.ok) { notify((r.data && r.data.message) || 'Retour arrière impossible pour cette version.', { kind: 'error' }); return; }
  let preview = r.data;
  const body = h('div', { class: 'dialog-body review-body' });
  const notice = h('div', { class: 'review-notice', role: 'status', 'aria-live': 'polite' });
  const confirm = h('button', { type: 'button', class: 'primary', id: 'restore-confirm' });
  const cancel = h('button', { type: 'button', text: 'Annuler', onclick: () => dialog.close('') });
  const dialog = h('dialog', { class: 'dialog dialog-wide review-dialog', 'aria-labelledby': 'restore-title' },
    h('div', { class: 'dialog-head' }, h('h2', { id: 'restore-title', text: 'Revenir au contenu de la version ' + entry.version + ' ?' })),
    notice, body, h('div', { class: 'dialog-actions' }, cancel, confirm));

  const draw = () => {
    const p = preview;
    const parts = [h('p', {},
      'Les affectations et les modèles de la version ' + p.restoredVersion + (p.restoredPublishedAtUtc ? ' (publiée ' + momentText(p.restoredPublishedAtUtc) + ')' : '')
      + ' seront republiés comme ', h('strong', { text: 'nouvelle version ' + p.nextVersion }), ', avec ', h('strong', { text: 'l\'annuaire d\'aujourd\'hui' }),
      '. La version ' + p.lastPublishedVersion + ' reste dans l\'historique.')];
    if (p.pendingReplaced.length) parts.push(h('div', { class: 'warning-box' }, icon('alert'), h('p', { text: 'Vos modifications non publiées (' + partsText(p.pendingReplaced) + ') seront remplacées par celles de la version ' + p.restoredVersion + '. Une copie est gardée dans le dossier de la nouvelle version.' })));
    if (p.pendingPublished.length) parts.push(h('p', { class: 'small-text', text: 'Vos modifications non publiées de ' + partsText(p.pendingPublished) + ' seront publiées en même temps.' }));
    if (!p.canPublish) {
      parts.push(h('div', { class: 'error-box', role: 'alert' }, h('p', { text: 'Retour arrière impossible avec l\'annuaire actuel :' }), issuesList((p.issues || []).filter((i) => String(i.severity).toLowerCase() === 'error'))));
    } else {
      if (p.addresses) parts.push(...impactView(p.addresses, { after: 'Après le retour arrière', example: false }));
      parts.push(h('details', { class: 'review-section', id: 'restore-newcomers', open: p.newcomersCount > 0 && p.newcomersCount <= 20 },
        h('summary', {}, h('strong', { text: p.newcomersCount ? plural(p.newcomersCount, 'personne arrivée', 'personnes arrivées') + ' depuis la version ' + p.restoredVersion : 'Aucune personne arrivée depuis la version ' + p.restoredVersion })),
        p.newcomersCount ? h('ul', { class: 'review-address-list' }, p.newcomers.map((n) => h('li', { class: 'review-address' + (n.signature.none ? ' losing' : '') },
          h('div', { class: 'review-address-who' }, h('strong', { text: n.name }), h('span', { class: 'muted small-text', text: n.address })),
          h('div', { class: 'review-address-what' }, h('span', { text: n.signature.none ? 'Aucune signature après le retour arrière' : 'Recevra « ' + n.signature.templateName + ' »' }),
            h('span', { class: 'muted small-text', text: n.signature.ruleName ? 'Affectation « ' + n.signature.ruleName + ' » de la version ' + p.restoredVersion : '' })))))
          : h('p', { class: 'muted small-text', text: 'Les personnes de l\'annuaire étaient déjà présentes dans la version ' + p.restoredVersion + '.' })));
      if (p.templatesKept.length) parts.push(h('p', { class: 'muted small-text', text: 'Modèles créés depuis, gardés mais utilisés par aucune affectation rétablie : ' + p.templatesKept.join(', ') + '.' }));
    }
    body.replaceChildren(...parts);
    confirm.textContent = 'Republier comme version ' + p.nextVersion;
    confirm.disabled = !p.canPublish;
  };
  draw();
  let done = null;
  confirm.addEventListener('click', async () => {
    confirm.disabled = true;
    const res = await api('POST', '/api/publications/' + entry.version + '/restore', { reviewToken: preview.token });
    if (res.ok) { done = res.data; dialog.close('ok'); return; }
    const fresh = await api('GET', '/api/publications/' + entry.version + '/restore/preview');
    if (fresh.ok) preview = fresh.data;
    draw();
    notice.replaceChildren(res.status === 409
      ? h('div', { class: 'warning-box' }, icon('alert'), h('p', { text: (res.data && res.data.message) || 'La configuration a changé : le bilan a été actualisé.' }))
      : h('div', { class: 'error-box', role: 'alert' }, h('p', { text: 'Retour arrière impossible : ' + ((res.data && res.data.message) || 'erreur de la console') + '. Rien n\'a été publié.' }), res.data && res.data.issues ? issuesList(res.data.issues) : null));
  });
  document.body.append(dialog);
  dialog.showModal();
  (preview.canPublish ? confirm : cancel).focus();
  await new Promise((resolve) => dialog.addEventListener('close', resolve));
  dialog.remove();
  if (done) {
    await refreshStatus();
    notify('Version ' + done.version + ' publiée : retour au contenu de la version ' + entry.version + '.', { kind: 'success' });
    location.hash = '#/publications/' + done.version;
  }
}

// ---------- liste ----------
export async function renderPublications(main, detail) {
  if (detail && /^\d+$/.test(detail)) { await renderFollowUp(main, Number(detail)); return; }
  const [res, reviewRes] = await Promise.all([api('GET', '/api/publications'), api('GET', '/api/publications/review')]);
  const items = (res.ok && Array.isArray(res.data)) ? res.data : null;
  if (!items) {
    main.replaceChildren(pageHeader({ title: 'Publications' }), unavailable({ title: 'Historique indisponible', text: 'la console n\'a pas pu lire les publications.', onRetry: () => navigate() }));
    return;
  }
  const latest = items.length ? items[0].version : 0;
  const review = reviewRes.ok ? reviewRes.data : null;

  // À publier : une phrase et le bouton.
  const pending = h('section', { class: 'card pub-line', id: 'pending-changes', 'aria-labelledby': 'pending-title' }, h('h2', { id: 'pending-title', class: 'visually-hidden', text: 'À publier' }));
  if (!review) {
    pending.append(unavailable({ title: 'Bilan indisponible', text: 'la console n\'a pas pu calculer les changements.', onRetry: () => navigate() }));
  } else {
    const a = review.addresses;
    const verify = h('button', { type: 'button', class: 'primary', id: 'pending-review', onclick: () => publishNow() }, icon('publish'), h('span', { text: 'Vérifier les changements' }));
    let text;
    if (!review.canPublish) text = 'Des erreurs empêchent de publier.';
    else if (!latest) text = 'Rien n\'a encore été publié : la première publication enverra les signatures à ' + (a ? plural(a.withSignature, 'adresse', 'adresses') : 'toutes les adresses') + '.';
    else if (review.hasUnpublishedChanges === false) text = 'Tout est publié : la version ' + latest + ' correspond à la configuration enregistrée.';
    else {
      const impact = a ? [a.losingCount ? plural(a.losingCount, 'adresse va perdre', 'adresses vont perdre') + ' sa signature' : null,
        a.changedCount ? plural(a.changedCount, 'adresse change', 'adresses changent') + ' de signature' : null,
        a.gainingCount ? plural(a.gainingCount, 'adresse reçoit', 'adresses reçoivent') + ' une signature' : null].filter(Boolean) : [];
      text = 'Modifié depuis la version ' + latest + ' : ' + (partsText(review.unpublishedParts) || 'la configuration') + (impact.length ? ' (' + impact.join(', ') + ').' : ' (aucune adresse ne change de signature).');
    }
    pending.append(h('p', { class: (!review.canPublish ? 'danger-text ' : '') + 'pub-line-text', text }));
    if (!(review.hasUnpublishedChanges === false && latest)) pending.append(verify);
  }

  // Dernière diffusion : une ligne, le détail est dans le suivi.
  let lastLine = null;
  if (latest) {
    lastLine = h('section', { class: 'card pub-line', id: 'publication-last', 'aria-label': 'Dernière diffusion' }, h('p', { class: 'pub-line-text' }, h('strong', { text: 'Version ' + latest + ' publiée ' + momentText(items[0].publishedAtUtc) }), h('span', { class: 'muted', id: 'publication-last-fleet', text: ' · lecture des postes…' })),
      h('a', { class: 'button-link', href: '#/publications/' + latest, text: 'Suivre cette publication' }));
    readFleet().then((fleet) => {
      const target = document.getElementById('publication-last-fleet');
      if (!target) return;
      if (!fleet.ok) { target.textContent = ' · suivi des postes indisponible'; return; }
      const on = fleet.agents.filter((x) => x.appliedVersion >= latest).length;
      target.textContent = fleet.agents.length ? ' · signalée par ' + on + ' poste' + (on > 1 ? 's' : '') + ' sur ' + plural(fleet.agents.length, 'connu', 'connus') : ' · aucun poste n\'a encore contacté la console';
    });
  }

  // Historique : une ligne par version ; actions rares dans « ⋯ » ; ce qui a changé replié.
  const entry = (p) => {
    const isLatest = p.version === latest;
    const more = h('details', { class: 'row-menu' }, h('summary', { 'aria-label': 'Plus d\'actions pour la version ' + p.version, title: 'Plus d\'actions', text: '⋯' }),
      h('div', { class: 'row-menu-list' },
        isLatest ? null : h('button', { type: 'button', class: 'restore-button', text: 'Revenir à cette version', disabled: !p.canRestore || undefined, title: p.canRestore ? null : 'Version publiée avant l\'historique détaillé : retour impossible.', onclick: () => { more.open = false; openRestore(p); } }),
        h('a', { class: 'button-link subtle', href: '/api/publications/' + p.version + '/kit', download: 'sigmgr-kit-passerelle-v' + p.version + '.zip', text: 'Télécharger le kit passerelle' })));
    return h('article', { class: 'pub-entry' + (isLatest ? ' current' : ''), id: 'publication-' + p.version, 'aria-labelledby': 'pub-title-' + p.version },
      h('div', { class: 'pub-head' },
        h('h3', { id: 'pub-title-' + p.version }, h('a', { href: '#/publications/' + p.version, text: 'Version ' + p.version })),
        isLatest ? badge('En place', 'ok') : null,
        p.restoredFromVersion ? badge('Retour à la version ' + p.restoredFromVersion, 'warning') : null,
        h('span', { class: 'muted small-text pub-when', text: 'publiée ' + momentText(p.publishedAtUtc) }),
        h('span', { class: 'pub-actions' }, h('a', { class: 'button-link small', href: '#/publications/' + p.version, text: 'Suivi' }), more)),
      h('details', { class: 'pub-changes' }, h('summary', { text: 'Ce qui a changé' + (p.changes && p.changes.comparedToVersion ? ' depuis la version ' + p.changes.comparedToVersion : '') }), changesView(p.changes, p.version)));
  };

  // replaceChildren écrirait « null » : les parties absentes sont filtrées.
  main.replaceChildren(...[
    pageHeader({ title: 'Publications', description: 'Les versions envoyées aux postes Outlook.', help: ['Chaque publication est une version signée de toutes les signatures ; les postes appliquent la dernière.', '« Revenir à cette version » (menu ⋯ d\'une version) republie une ancienne version sous un nouveau numéro, après un bilan.'] }),
    pending,
    lastLine,
    items.length
      ? h('section', { class: 'card pub-history', id: 'publication-history', 'aria-labelledby': 'pub-history-title' }, h('h2', { id: 'pub-history-title', text: 'Historique' }), items.map(entry))
      : null].filter(Boolean));
}
