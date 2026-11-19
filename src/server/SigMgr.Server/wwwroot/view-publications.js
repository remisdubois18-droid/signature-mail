import { h, api, frDate, toast, issuesList, refreshStatus, navigate } from './core.js';

// ---------- vue : publications ----------
// Historique détaillé (ce qui a changé), modifications non publiées, répartition des postes par version et retour
// arrière : une ancienne version est republiée comme NOUVELLE version (numéro supérieur), l'historique est conservé.

const KIND = { Added: 'Ajouté', Removed: 'Retiré', Modified: 'Modifié' };
const plural = (n, one, many) => n + ' ' + (n > 1 ? many : one);

function changeGroup(title, group) {
  if (!group || (group.added + group.removed + group.modified) === 0) return null;
  const counts = [group.added ? group.added + ' ajouté(s)' : '', group.modified ? group.modified + ' modifié(s)' : '', group.removed ? group.removed + ' retiré(s)' : ''].filter(Boolean).join(', ');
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

function addressesView(diff) {
  if (!diff) return null;
  const total = diff.added + diff.removed + diff.changed;
  if (total === 0) return h('p', { class: 'small-text', text: 'Aucune adresse ne change de signature.' });
  const list = (title, items, n) => (n ? h('div', {}, h('strong', { class: 'small-text', text: title }),
    h('p', { class: 'small-text address-list', text: items.join(', ') + (n > items.length ? ' … (' + n + ' au total)' : '') })) : null);
  return h('details', { class: 'address-diff' },
    h('summary', { text: [diff.changed ? plural(diff.changed, 'adresse change', 'adresses changent') + ' de signature' : '', diff.added ? plural(diff.added, 'nouvelle adresse', 'nouvelles adresses') : '', diff.removed ? plural(diff.removed, 'adresse retirée', 'adresses retirées') : ''].filter(Boolean).join(' · ') }),
    list('Signature modifiée : ', diff.changedAddresses || [], diff.changed),
    list('Nouvelles : ', diff.addedAddresses || [], diff.added),
    list('Retirées : ', diff.removedAddresses || [], diff.removed));
}

function changesView(changes, version) {
  if (!changes) {
    return h('p', { class: 'muted small-text', text: version === 1 ? 'Première publication.' : 'Détail non disponible pour cette publication.' });
  }
  const parts = [];
  if (!changes.hasBaseline) {
    parts.push(h('p', { class: 'muted small-text', text: 'La version ' + changes.comparedToVersion + ' a été publiée avant l\'historique détaillé : seules les adresses peuvent être comparées.' }));
  } else if (changes.templates.added + changes.templates.removed + changes.templates.modified + changes.rules.added + changes.rules.removed + changes.rules.modified + changes.persons.added + changes.persons.removed + changes.persons.modified === 0) {
    parts.push(h('p', { class: 'small-text', text: 'Aucun modèle, aucune règle ni aucune personne modifiés depuis la version ' + changes.comparedToVersion + '.' }));
  }
  parts.push(changeGroup('Modèles', changes.templates), changeGroup('Règles', changes.rules), changeGroup('Personnes', changes.persons), addressesView(changes.addresses));
  return h('div', { class: 'stack changes' }, parts);
}

export async function renderPublications(main) {
  const [res, pendingRes, agentsRes] = await Promise.all([api('GET', '/api/publications'), api('GET', '/api/publications/pending'), api('GET', '/api/agents')]);
  const items = res.data || [];
  const latest = items.length ? items[0].version : 0;
  const agents = (agentsRes.ok && agentsRes.data && agentsRes.data.agents) || [];
  const perVersion = new Map();
  for (const a of agents) perVersion.set(a.appliedVersion || 0, (perVersion.get(a.appliedVersion || 0) || 0) + 1);

  // ---------- modifications non publiées ----------
  function pendingCard() {
    const p = pendingRes.data;
    const box = h('section', { class: 'card stack', id: 'pending-changes', 'aria-labelledby': 'pending-title' }, h('h2', { id: 'pending-title', text: 'Modifications non publiées' }));
    if (!p) return null;
    if (!p.lastPublishedVersion) {
      box.append(h('p', { class: 'muted', text: 'Rien n\'a encore été publié : la première publication enverra toutes les signatures.' }));
    } else if (!p.changes || !p.changes.hasBaseline) {
      box.append(h('p', { class: 'muted', text: 'La comparaison détaillée sera disponible après la prochaine publication.' }), addressesView(p.addresses) || '');
    } else if (!p.hasUnpublishedChanges) {
      box.append(h('div', { class: 'ok-box', text: 'Tout est publié : la version ' + p.lastPublishedVersion + ' correspond à la configuration actuelle.' }));
    } else {
      box.append(h('p', { text: 'Ces changements ne seront envoyés aux postes qu\'après « Publier » (en haut à droite).' }), changesView(p.changes, 0));
      if (p.addresses) box.append(addressesView(p.addresses) || '');
    }
    if (p.canPublish === false) box.append(h('h3', { text: 'À corriger avant de publier' }), issuesList(p.issues));
    return box;
  }

  // ---------- répartition des postes ----------
  function fleetCard() {
    const box = h('section', { class: 'card stack', id: 'fleet', 'aria-labelledby': 'fleet-title' }, h('h2', { id: 'fleet-title', text: 'Postes par version' }));
    if (!agents.length) {
      box.append(h('p', { class: 'muted', text: 'Aucun poste ne s\'est encore présenté. Voir l\'écran « Postes (Outlook) ».' }));
      return box;
    }
    const upToDate = perVersion.get(latest) || 0;
    box.append(h('p', { text: plural(agents.length, 'poste', 'postes') + ' : ' + upToDate + ' à jour (version ' + latest + ')' + (agents.length - upToDate ? ', ' + (agents.length - upToDate) + ' sur une version plus ancienne ou en attente' : '') + '.' }));
    const rows = [...perVersion].sort((a, b) => b[0] - a[0]);
    box.append(h('ul', { class: 'fleet-bars' }, rows.map(([version, n]) => h('li', {},
      h('span', { class: 'fleet-label', text: version ? 'Version ' + version : 'Rien appliqué' }),
      h('span', { class: 'fleet-bar' + (version === latest ? ' current' : ''), style: 'width:' + Math.max(4, Math.round((n / agents.length) * 100)) + '%' }),
      h('span', { class: 'small-text', text: plural(n, 'poste', 'postes') })))));
    return box;
  }

  // ---------- retour arrière ----------
  function restore(entry, card, button) {
    const existing = card.querySelector('.confirm-box');
    if (existing) { existing.remove(); return; }
    const pending = pendingRes.data && pendingRes.data.hasUnpublishedChanges;
    const confirm = h('button', { type: 'button', class: 'primary', text: 'Oui, republier la version ' + entry.version });
    const cancel = h('button', { type: 'button', text: 'Annuler' });
    const box = h('div', { class: 'confirm-box', role: 'group', 'aria-labelledby': 'confirm-title-' + entry.version },
      h('h3', { id: 'confirm-title-' + entry.version, text: 'Revenir à la version ' + entry.version + ' ?' }),
      h('ul', { class: 'small-text' },
        h('li', { text: 'Les modèles et les règles de la version ' + entry.version + ' sont rétablis, puis publiés comme une nouvelle version (n° ' + (latest + 1) + ').' }),
        h('li', { text: 'Les personnes de l\'annuaire restent celles d\'aujourd\'hui ; les modèles créés depuis sont gardés.' }),
        h('li', { text: 'L\'historique est conservé : vous pourrez revenir à la version ' + latest + ' de la même façon.' }),
        pending ? h('li', { class: 'warning-text', text: 'Vos modifications non publiées seront remplacées (une copie est gardée dans le dossier de la nouvelle version).' }) : null),
      h('div', { class: 'row' }, confirm, cancel));
    cancel.addEventListener('click', () => { box.remove(); button.focus(); });
    confirm.addEventListener('click', async () => {
      confirm.disabled = true;
      const r = await api('POST', '/api/publications/' + entry.version + '/restore');
      if (r.ok) {
        toast('Version ' + r.data.version + ' publiée : retour au contenu de la version ' + entry.version + '.');
        await refreshStatus();
        await navigate();
      } else {
        confirm.disabled = false;
        box.append(r.data && r.data.issues ? issuesList(r.data.issues) : h('p', { class: 'error-text', text: (r.data && r.data.message) || 'Retour arrière impossible.' }));
      }
    });
    card.append(box);
    confirm.focus();
  }

  // ---------- historique ----------
  function entryCard(p) {
    const isLatest = p.version === latest;
    const card = h('article', { class: 'card stack pub-entry' + (isLatest ? ' current' : ''), id: 'publication-' + p.version, 'aria-labelledby': 'pub-title-' + p.version });
    const onVersion = perVersion.get(p.version) || 0;
    const actions = h('div', { class: 'row pub-actions' },
      h('a', { class: 'button-link', href: '/api/publications/' + p.version + '/kit', download: 'sigmgr-kit-passerelle-v' + p.version + '.zip', text: 'Télécharger le kit' }));
    if (!isLatest) {
      const button = h('button', { type: 'button', class: 'restore-button', text: 'Revenir à cette version', disabled: !p.canRestore, title: p.canRestore ? null : 'Version publiée avant l\'historique détaillé : retour impossible.' });
      button.addEventListener('click', () => restore(p, card, button));
      actions.append(button);
    }
    card.append(
      h('div', { class: 'pub-head' },
        h('h2', { id: 'pub-title-' + p.version, text: 'Version ' + p.version }),
        isLatest ? h('span', { class: 'pill ok', text: 'En place' }) : null,
        p.restoredFromVersion ? h('span', { class: 'pill warning', text: 'Retour à la version ' + p.restoredFromVersion }) : null,
        onVersion ? h('span', { class: 'pill', text: plural(onVersion, 'poste', 'postes') }) : null,
        h('span', { class: 'muted small-text', text: 'publiée le ' + new Date(p.publishedAtUtc).toLocaleString('fr-FR') })),
      h('dl', { class: 'pub-numbers' },
        h('div', {}, h('dt', { text: 'Adresses' }), h('dd', { text: String(p.addresses) })),
        h('div', {}, h('dt', { text: 'Signatures différentes' }), h('dd', { text: String(p.variants) })),
        h('div', {}, h('dt', { text: 'Sans signature' }), h('dd', { text: String(p.withoutSignature) })),
        h('div', {}, h('dt', { text: 'Changements programmés' }), h('dd', { text: (p.scheduledChanges || []).length ? p.scheduledChanges.map(frDate).join(', ') : '—' }))),
      h('details', { class: 'pub-changes', open: isLatest },
        h('summary', { text: 'Ce qui a changé' + (p.changes && p.changes.comparedToVersion ? ' depuis la version ' + p.changes.comparedToVersion : '') }),
        changesView(p.changes, p.version)),
      (p.warnings || []).length ? h('details', {}, h('summary', { text: plural(p.warnings.length, 'point d\'attention', 'points d\'attention') }), issuesList(p.warnings)) : '',
      actions);
    return card;
  }

  main.replaceChildren(
    h('div', { class: 'page-head' }, h('div', {}, h('h1', { text: 'Publications' }),
      h('p', { class: 'muted', text: 'Chaque publication fige une version signée de toutes les signatures ; les postes n\'appliquent que des versions publiées, toujours plus récentes que la leur. Pour annuler un changement, « Revenir à cette version » republie l\'ancienne version sous un nouveau numéro.' }))),
    h('div', { class: 'grid-2 pub-overview' }, pendingCard(), fleetCard()),
    items.length
      ? h('div', { class: 'stack pub-history', id: 'publication-history' }, h('h2', { text: 'Historique' }), items.map(entryCard))
      : h('p', { class: 'empty', text: 'Aucune publication pour l\'instant. Cliquez sur « Publier » en haut à droite.' }));
}
