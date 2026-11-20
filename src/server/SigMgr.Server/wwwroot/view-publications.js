import {
  h, api, notify, issuesList, refreshStatus, navigate, momentText, unavailable, contextLink, publishNow, icon, pageHeader,
  badge, state, partsText, helpTip, routeHref,
} from './core.js';
import { impactView } from './view-publish.js';
import { ruleSentence, stampText, dayTextAuto } from './ui-commun.js';
import { envoiName, envoiHref, plural, readFleet, readSuivi, pcState, pcPeopleLinks } from './ui-annuaire-suivi.js';

// ---------- écran « Envois aux PC » (refonte, chantier R3) ----------
// #/publications : « Prêt à envoyer » (changements lisibles, auteurs, brouillons gardés à part, bouton « Envoyer aux
// PC »), dernier envoi (PC qui ont confirmé, en attente, en erreur), historique des envois.
// #/publications/<n>[?liste=confirmes|attente|erreur] : suivi d'un envoi. Les personnes ciblées (prévu) et les PC qui ont
// confirmé (constaté) sont comptés à part : une personne peut utiliser plusieurs PC, un PC porter plusieurs comptes.
// Retour à un envoi précédent : bilan avec les personnes d'aujourd'hui avant confirmation, envoyé comme un nouvel envoi.

const KIND = { Added: 'nouvelle', Removed: 'supprimée', Modified: 'modifiée' };
const CHANGE_KIND = { Added: 'Ajout', Removed: 'Suppression', Modified: 'Modification' };
const LISTS = [
  ['erreur', 'En erreur', 'PC qui ont signalé une erreur', 'danger'],
  ['attente', 'En attente', 'PC qui n\'ont pas encore confirmé', 'warning'],
  ['confirme', 'Ont confirmé', 'PC qui ont confirmé l\'envoi', 'ok'],
];
const LIST_PARAM = { confirmes: 'confirme', attente: 'attente', erreur: 'erreur' };
const PARAM_OF = { confirme: 'confirmes', attente: 'attente', erreur: 'erreur' };

// Adresse d'une ligne de « Destinataires et périodes » : bannière → fiche de campagne, signature → la ligne.
function ruleHref(rule) {
  return rule.layer === 'Addition' ? '#/campagne/' + encodeURIComponent(rule.id) : routeHref('rules', undefined, { regle: rule.id });
}

function bannerTemplateIds() {
  return new Set(state.rules.filter((r) => r.layer === 'Addition').map((r) => r.templateId));
}

// ---------- ce qui a changé (historique) ----------

function changeGroup(title, group, label = (name) => name) {
  if (!group || (group.added + group.removed + group.modified) === 0) return null;
  const counts = [group.added ? plural(group.added, 'nouvelle', 'nouvelles') : '', group.modified ? plural(group.modified, 'modifiée', 'modifiées') : '', group.removed ? plural(group.removed, 'supprimée', 'supprimées') : ''].filter(Boolean).join(', ');
  const listed = group.items || [];
  const rest = group.added + group.removed + group.modified - listed.length;
  return h('div', { class: 'change-group' },
    h('h4', { text: title + ' : ' + counts }),
    h('ul', { class: 'change-items' },
      listed.map((item) => h('li', { class: 'change-' + String(item.kind).toLowerCase() },
        h('span', { class: 'pill', text: KIND[item.kind] || item.kind }), ' ',
        h('span', { text: label(item.name) }),
        item.details && item.details.length ? h('span', { class: 'muted small-text', text: ' (' + item.details.join(', ') + ')' }) : '')),
      rest > 0 ? h('li', { class: 'muted small-text', text: '… et ' + plural(rest, 'autre', 'autres') }) : null));
}

function addressesSummary(diff) {
  if (!diff) return null;
  const total = diff.added + diff.removed + diff.changed;
  if (total === 0) return h('p', { class: 'small-text', text: 'Aucune adresse e-mail n\'a changé de signature.' });
  const list = (title, items, n) => (n ? h('div', {}, h('strong', { class: 'small-text', text: title }),
    h('p', { class: 'small-text address-list', text: items.join(', ') + (n > items.length ? ' … (' + n + ' au total)' : '') })) : null);
  return h('details', { class: 'address-diff' },
    h('summary', { text: [diff.changed ? 'signature changée pour ' + plural(diff.changed, 'adresse e-mail', 'adresses e-mail') : '', diff.added ? plural(diff.added, 'nouvelle adresse', 'nouvelles adresses') : '', diff.removed ? plural(diff.removed, 'adresse retirée', 'adresses retirées') : ''].filter(Boolean).join(' · ').replace(/^./, (c) => c.toUpperCase()) }),
    list('Signature changée : ', diff.changedAddresses || [], diff.changed),
    list('Nouvelles : ', diff.addedAddresses || [], diff.added),
    list('Retirées : ', diff.removedAddresses || [], diff.removed));
}

function changesView(changes, version) {
  if (!changes) return h('p', { class: 'muted small-text', text: version === 1 ? 'Premier envoi aux PC.' : 'Détail non disponible pour cet envoi.' });
  const parts = [];
  const since = 'l\'envoi n° ' + changes.comparedToVersion;
  if (!changes.hasBaseline) {
    parts.push(h('p', { class: 'muted small-text', text: 'L\'envoi n° ' + changes.comparedToVersion + ' date d\'avant l\'historique détaillé : seules les adresses e-mail peuvent être comparées.' }));
  } else if (changes.templates.added + changes.templates.removed + changes.templates.modified + changes.rules.added + changes.rules.removed + changes.rules.modified + changes.persons.added + changes.persons.removed + changes.persons.modified === 0) {
    parts.push(h('p', { class: 'small-text', text: 'Aucune signature, aucun destinataire ni aucune personne modifiés depuis ' + since + '.' }));
  }
  parts.push(changeGroup('Signatures et bannières', changes.templates, (name) => '« ' + name + ' »'), changeGroup('Destinataires et périodes', changes.rules, (name) => 'ligne « ' + name + ' »'),
    changeGroup('Personnes', changes.persons, (name) => 'fiche de ' + name), addressesSummary(changes.addresses));
  return h('div', { class: 'stack changes' }, parts);
}

// ---------- « Prêt à envoyer » ----------

// Changements prêts, un par élément, avec l'auteur : { group, id, kind, details, stamp, node, href }.
function pendingItems(review) {
  const c = review.changes;
  if (!c || !c.hasBaseline) return [];
  const stamps = review.stamps || {};
  const banners = bannerTemplateIds();
  const items = [];
  const ruleTemplates = new Set();
  for (const it of (c.rules.items || [])) {
    const rule = state.rules.find((r) => r.id === it.id);
    if (rule && it.kind !== 'Removed') {
      ruleTemplates.add(rule.templateId);
      items.push({ group: 'rules', id: it.id, kind: it.kind, details: it.details || [], stamp: stamps['rule:' + it.id], node: ruleSentence(rule, { tag: 'span', className: 'pending-sentence' }), href: ruleHref(rule) });
    } else {
      items.push({ group: 'rules', id: it.id, kind: it.kind, details: it.details || [], stamp: stamps['rule:' + it.id], node: h('span', { text: 'Ligne « ' + it.name + ' » ' + (KIND[it.kind] || '') + ' dans Destinataires et périodes' }), href: null });
    }
  }
  for (const it of (c.templates.items || [])) {
    // Bannière créée avec sa ligne de destinataires : la phrase de la ligne la cite déjà.
    if (it.kind === 'Added' && ruleTemplates.has(it.id)) continue;
    const word = banners.has(it.id) ? 'Bannière' : 'Signature';
    items.push({ group: 'templates', id: it.id, kind: it.kind, details: it.details || [], stamp: stamps['template:' + it.id], node: h('span', {}, word + ' ', h('strong', { text: '« ' + it.name + ' »' }), ' ' + (KIND[it.kind] || '')), href: it.kind === 'Removed' ? null : '#/templates/' + encodeURIComponent(it.id) });
  }
  for (const it of (c.persons.items || [])) {
    items.push({ group: 'directory', id: it.id, kind: it.kind, details: it.details || [], stamp: stamps['person:' + it.id], node: h('span', {}, it.kind === 'Added' ? 'Nouvelle personne : ' : it.kind === 'Removed' ? 'Personne retirée : ' : 'Fiche de ', h('strong', { text: it.name }), it.kind === 'Modified' ? ' modifiée' : ''), href: it.kind === 'Removed' ? null : routeHref('directory', undefined, { personne: it.id }) });
  }
  if ((review.unpublishedParts || []).includes('settings')) {
    items.push({ group: 'settings', id: 'settings', kind: 'Modified', details: [], stamp: stamps.settings, node: h('span', { text: 'Réglages modifiés (informations par défaut, fuseau horaire)' }), href: '#/settings' });
  }
  return items;
}

const GROUP_ICON = { rules: 'rules', templates: 'template', directory: 'people', settings: 'settings' };

// « 3 personnes changent de signature » : personnes distinctes quand la liste est complète, sinon adresses e-mail.
function impactSentence(a) {
  if (!a) return null;
  const who = (list, n) => {
    const exact = (list || []).length >= n;
    const count = exact ? new Set(list.map((x) => x.personId || x.address)).size : n;
    return { count, unit: exact ? ['personne', 'personnes'] : ['adresse e-mail', 'adresses e-mail'] };
  };
  const parts = [];
  for (const [list, n, one, many] of [[a.losing, a.losingCount, 'perd sa signature', 'perdent leur signature'], [a.changed, a.changedCount, 'change de signature', 'changent de signature'], [a.gaining, a.gainingCount, 'reçoit une signature', 'reçoivent une signature']]) {
    if (!n) continue;
    const w = who(list, n);
    parts.push(plural(w.count, w.unit[0], w.unit[1]) + ' ' + (w.count > 1 ? many : one));
  }
  return parts.length ? 'Au prochain envoi : ' + parts.join(', ') + '.' : 'Au prochain envoi : personne ne change de signature.';
}

function draftsBlock(review) {
  const drafts = review.drafts || [];
  if (!drafts.length) return null;
  return h('section', { class: 'pending-drafts', id: 'pending-drafts', 'aria-labelledby': 'pending-drafts-title' },
    h('h3', { id: 'pending-drafts-title' }, icon('draft'), h('span', { text: 'Gardés pour plus tard — ne partiront pas' })),
    h('ul', { class: 'pending-list' }, drafts.map((d) => h('li', {},
      h('span', {}, d.layer === 'ajout' ? 'Bannière ' : 'Destinataires ', h('strong', { text: '« ' + d.name + ' »' }), h('span', { class: 'muted small-text', text: ' — brouillon' + (d.atUtc ? (d.by ? ' de ' + d.by : '') + ', enregistré ' + momentText(d.atUtc) : '') })),
      contextLink({ href: d.layer === 'ajout' ? '#/banniere/' + encodeURIComponent(d.id) : routeHref('rules', undefined, { regle: d.id }), text: 'Reprendre', className: 'pending-open', label: 'Envois aux PC' })))),
    h('p', { class: 'muted small-text', text: 'Un brouillon ne part jamais avec les autres changements, même quand un collègue envoie les siens.' }));
}

function pendingCard(review, latest) {
  const card = h('section', { class: 'card stack pending-card', id: 'pending-changes', 'aria-labelledby': 'pending-title' },
    h('h2', { id: 'pending-title', text: 'Prêt à envoyer' }));
  if (!review) {
    card.append(unavailable({ title: 'Bilan indisponible', text: 'la console n\'a pas pu lire les changements prêts à envoyer.', onRetry: () => navigate() }));
    return card;
  }
  const send = h('button', { type: 'button', class: 'primary', id: 'pending-send', onclick: () => publishNow() }, icon('send'), h('span', { text: 'Envoyer aux PC' }));
  const hint = h('span', { class: 'muted small-text', text: 'Vous vérifierez le détail avant de confirmer.' });
  if (!review.canPublish) {
    card.classList.add('tone-danger');
    card.append(h('p', { class: 'pending-lead danger-text' }, h('strong', { text: 'Envoi impossible pour l\'instant :' }), ' corrigez ces points (rien n\'est envoyé aux PC).'),
      issuesList((review.issues || []).filter((i) => String(i.severity).toLowerCase() === 'error')));
    card.append(draftsBlock(review) || '');
    return card;
  }
  const a = review.addresses;
  if (!latest) {
    card.append(h('p', { class: 'pending-lead' }, h('strong', { text: 'Rien n\'a encore été envoyé aux PC.' }),
      ' Le premier envoi installera la signature de ' + (a ? plural(a.withSignature, 'adresse e-mail', 'adresses e-mail') : 'chacun') + ' sur les PC équipés.'),
    h('div', { class: 'row pending-actions' }, send, hint));
    const drafts = draftsBlock(review);
    if (drafts) card.append(drafts);
    return card;
  }
  if (review.hasUnpublishedChanges === false) {
    card.classList.add('tone-ok');
    card.append(h('p', { class: 'pending-lead ok-line' }, icon('ok'), h('span', { text: 'Tout est envoyé : les PC ont déjà tout ce qui est enregistré.' })));
    const drafts = draftsBlock(review);
    if (drafts) card.append(drafts);
    return card;
  }
  const items = pendingItems(review);
  card.classList.add('tone-warning');
  card.append(h('p', { class: 'pending-lead' }, h('strong', { text: items.length ? plural(items.length, 'changement enregistré', 'changements enregistrés') + ', pas encore envoyé' + (items.length > 1 ? 's' : '') + ' :' : 'Des changements enregistrés ne sont pas encore envoyés' }),
    items.length ? '' : ' (' + (partsText(review.unpublishedParts) || 'la configuration') + ').'));
  if (items.length) {
    card.append(h('ul', { class: 'pending-list', id: 'pending-items' }, items.slice(0, 30).map((it) => {
      const by = stampText(it.stamp, { currentUserId: review.currentUserId, verb: it.kind === 'Removed' ? 'supprimé' : 'préparé' });
      return h('li', { class: 'pending-item' },
        h('span', { class: 'pending-icon', 'aria-hidden': 'true' }, icon(GROUP_ICON[it.group] || 'info')),
        h('div', { class: 'pending-text' }, h('span', { class: 'pill pending-kind change-' + String(it.kind).toLowerCase(), text: CHANGE_KIND[it.kind] || it.kind }), ' ', it.node,
          it.details.length ? h('span', { class: 'muted small-text', text: ' (' + it.details.join(', ') + ')' }) : null,
          by ? h('div', { class: 'muted small-text pending-by', text: by.charAt(0).toUpperCase() + by.slice(1) }) : null),
        it.href ? contextLink({ href: it.href, text: 'Voir', className: 'pending-open', label: 'Envois aux PC' }) : null);
    }), items.length > 30 ? h('li', { class: 'muted', text: '… et ' + plural(items.length - 30, 'autre changement', 'autres changements') }) : null));
  }
  const impact = impactSentence(a);
  if (impact) card.append(h('p', { class: 'pending-impact', id: 'pending-impact', text: impact }));
  card.append(h('div', { class: 'row pending-actions' }, send, hint));
  const drafts = draftsBlock(review);
  if (drafts) card.append(drafts);
  return card;
}

// ---------- PC face à un envoi ----------

// Répartit les PC en trois listes pour l'envoi n° version.
function sortPcs(fleet, version, publishedAt, suivi) {
  const lists = { confirme: [], attente: [], erreur: [] };
  for (const agent of fleet.agents) {
    const st = pcState(agent, version, { publishedAt, staleHours: fleet.staleHours, skew: fleet.skew, confirmation: suivi && suivi.confirmations ? suivi.confirmations[agent.agentId] : null });
    lists[st.key].push({ agent, st });
  }
  const bySeen = (a, b) => new Date(a.agent.lastSeenUtc) - new Date(b.agent.lastSeenUtc);
  lists.attente.sort(bySeen);
  lists.erreur.sort(bySeen);
  lists.confirme.sort((a, b) => a.agent.machine.localeCompare(b.agent.machine, 'fr'));
  return lists;
}

const pcLink = (agent) => contextLink({ href: '#/agents/' + encodeURIComponent(agent.agentId), text: agent.machine, className: 'fleet-link', label: 'le suivi de l\'envoi' });

function pcRow({ agent, st }) {
  return h('li', { class: 'suivi-item ' + st.key, 'data-agent': agent.agentId },
    h('div', { class: 'suivi-who' }, pcLink(agent), h('span', { class: 'muted small-text' }, 'PC de ', pcPeopleLinks(agent, (href, text) => contextLink({ href, text, label: 'le suivi de l\'envoi' })))),
    h('div', { class: 'suivi-what' }, h('span', { text: st.text.charAt(0).toUpperCase() + st.text.slice(1) }), st.todo ? h('span', { class: 'muted small-text', text: 'À faire : ' + st.todo }) : null));
}

// ---------- suivi d'un envoi : #/publications/<n> ----------

function fleetCard(entry, isLatest, openList) {
  const version = entry.version;
  const box = h('section', { class: 'card stack', id: 'publication-fleet', 'aria-labelledby': 'fleet-title' });
  const open = new Set(openList ? [openList] : []);
  let decided = Boolean(openList);
  const draw = async () => {
    if (!box.firstChild) box.replaceChildren(h('h2', { id: 'fleet-title', text: 'Confirmation par les PC' }), h('p', { class: 'muted small-text', text: 'Lecture des PC équipés…' }));
    const [fleet, suivi] = await Promise.all([readFleet(), readSuivi(version)]);
    const title = h('h2', { id: 'fleet-title', text: 'Confirmation par les PC' });
    if (!fleet.ok) {
      box.replaceChildren(title, unavailable({ text: 'la liste des PC n\'a pas pu être lue. L\'envoi, lui, est bien parti.', onRetry: draw }));
      return;
    }
    if (!fleet.agents.length) {
      box.replaceChildren(title, h('p', { text: 'Aucun PC équipé ne s\'est encore manifesté : aucune confirmation ne peut arriver pour l\'instant.' }),
        h('p', { class: 'muted small-text' }, 'Les PC apparaissent dès que l\'agent y est installé. ', contextLink({ href: '#/agents', text: 'PC équipés' })));
      return;
    }
    const lists = sortPcs(fleet, version, entry.publishedAtUtc, suivi);
    const n = fleet.agents.length;
    const on = lists.confirme.length;
    if (!decided) {
      decided = true;
      if (lists.erreur.length) open.add('erreur');
      if (lists.attente.length && lists.attente.length <= 50) open.add('attente');
      if (!lists.erreur.length && !lists.attente.length) open.add('confirme');
    }
    const sections = LISTS.map(([key, label, aria, tone]) => {
      const items = lists[key];
      const el = h('details', { class: 'suivi-list ' + tone, id: 'suivi-' + PARAM_OF[key], open: open.has(key) || undefined, 'data-count': String(items.length) },
        h('summary', {}, h('span', { class: 'suivi-count', text: String(items.length) }), h('span', { text: label }), h('span', { class: 'visually-hidden', text: ' : ' + aria })),
        items.length
          ? h('ul', { class: 'suivi-items' }, items.map(pcRow))
          : h('p', { class: 'muted small-text', text: key === 'erreur' ? 'Aucun PC n\'a signalé d\'erreur.' : key === 'attente' ? 'Aucun PC en attente.' : 'Aucun PC n\'a encore confirmé.' }));
      el.addEventListener('toggle', () => { if (el.open) open.add(key); else open.delete(key); });
      return el;
    });
    box.replaceChildren(title,
      h('p', { class: 'fleet-line' }, h('strong', { text: plural(on, 'PC', 'PC') + ' sur ' + n + (on > 1 ? ' ont confirmé ' : ' a confirmé ') + (isLatest ? 'cet envoi' : 'cet envoi ou un plus récent') }),
        lists.attente.length ? ' · ' + lists.attente.length + ' en attente' : '', lists.erreur.length ? ' · ' + lists.erreur.length + ' en erreur' : ''),
      h('div', { class: 'meter', role: 'img', 'aria-label': on + ' PC sur ' + n + ' ont confirmé l\'envoi n° ' + version }, h('div', { class: 'meter-bar', style: 'width:' + Math.round((on / n) * 100) + '%' })),
      h('div', { class: 'suivi-lists' }, sections),
      helpTip(['Un PC allumé applique l\'envoi en quelques minutes ; un PC éteint l\'applique à son prochain démarrage.',
        'Les nombres comptent des PC : un PC peut porter plusieurs comptes Outlook, et une personne utiliser plusieurs PC.'], { label: 'Comment lire ce suivi ?' }));
    if (openList && !box.dataset.scrolled) {
      box.dataset.scrolled = '1';
      const target = box.querySelector('#suivi-' + PARAM_OF[openList]);
      if (target) requestAnimationFrame(() => { target.scrollIntoView({ block: 'start' }); target.querySelector('summary').focus({ preventScroll: true }); });
    }
  };
  draw();
  box.refresh = draw;
  return box;
}

async function renderFollowUp(main, version, params) {
  const res = await api('GET', '/api/publications');
  const items = (res.ok && Array.isArray(res.data)) ? res.data : null;
  if (!items) {
    main.replaceChildren(pageHeader({ title: 'Envoi n° ' + version }), unavailable({ title: 'Historique indisponible', text: 'la console n\'a pas pu lire les envois.', onRetry: () => navigate() }));
    return;
  }
  const p = items.find((x) => x.version === version);
  if (!p) {
    main.replaceChildren(pageHeader({ title: 'Envoi n° ' + version }), h('p', { class: 'empty', text: 'Cet envoi n\'existe pas.' }), h('p', {}, h('a', { href: '#/publications', text: 'Tous les envois aux PC' })));
    return;
  }
  const latest = items[0].version;
  const isLatest = version === latest;
  const newer = items.filter((x) => x.version > version).sort((a, b) => a.version - b.version)[0];
  const openList = LIST_PARAM[(params && params.get('liste')) || ''] || null;
  const fleet = fleetCard(p, isLatest, openList);
  const people = h('div', { class: 'suivi-stat', id: 'suivi-personnes' },
    h('p', { class: 'suivi-stat-label', text: 'Personnes ciblées (prévu)' }),
    h('p', { class: 'suivi-stat-value', text: '…' }),
    h('p', { class: 'muted small-text', text: plural(p.addresses, 'adresse e-mail', 'adresses e-mail') }));
  const pcs = h('div', { class: 'suivi-stat', id: 'suivi-pc' },
    h('p', { class: 'suivi-stat-label', text: 'PC qui ont confirmé (constaté)' }),
    h('p', { class: 'suivi-stat-value', text: '…' }),
    h('p', { class: 'muted small-text', text: 'd\'après le dernier retour de chaque PC' }));
  const restore = !isLatest && p.canRestore ? h('button', { type: 'button', id: 'followup-restore', class: 'restore-button', onclick: () => openRestore(p) }, icon('swap'), h('span', { text: 'Revenir à cet envoi…' })) : null;
  main.replaceChildren(
    pageHeader({ title: envoiName(version, p.publishedAtUtc, { capital: true }), actions: restore ? [restore] : [] }),
    h('section', { class: 'card stack', id: 'publication-summary', 'aria-labelledby': 'pub-summary-title' },
      h('h2', { id: 'pub-summary-title' }, 'Envoyé aux PC ' + momentText(p.publishedAtUtc) + ' ', isLatest ? badge('En place', 'ok') : badge('Remplacé', 'neutral')),
      p.restoredFromVersion ? h('p', { text: 'Retour au contenu de l\'envoi n° ' + p.restoredFromVersion + '.' }) : null,
      !isLatest && newer ? h('p', {}, 'Remplacé par l\'', h('a', { href: envoiHref(newer.version), text: envoiName(newer.version, newer.publishedAtUtc) }), '.') : null,
      h('div', { class: 'suivi-stats' }, people, pcs),
      h('p', { class: 'muted small-text', text: 'Une personne peut utiliser plusieurs PC, et un PC servir à plusieurs personnes : ces deux nombres ne se comparent pas.' }),
      (p.scheduledChanges || []).length ? h('p', { class: 'small-text', text: 'Dates de changement prévues dans cet envoi (bannières ou signatures à dates) : ' + p.scheduledChanges.map((d) => dayTextAuto(d)).join(', ') + '.' }) : null,
      h('details', { class: 'pub-changes' },
        h('summary', { text: 'Ce qui a changé' + (p.changes && p.changes.comparedToVersion ? ' depuis l\'envoi n° ' + p.changes.comparedToVersion : '') }),
        changesView(p.changes, p.version))),
    fleet,
    h('p', {}, h('a', { href: '#/publications', class: 'back-link-inline' }, icon('arrow', { className: 'flip' }), ' Tous les envois aux PC')));
  // Chiffres du résumé : personnes (suivi de l'envoi) et PC (liste des PC) lus à part.
  const fill = async () => {
    const [suivi, fleetData] = await Promise.all([readSuivi(version), readFleet()]);
    const value = (box) => box.querySelector('.suivi-stat-value');
    value(people).textContent = suivi ? plural(suivi.personsWithSignature, 'personne', 'personnes') : 'indisponible';
    if (suivi) {
      const without = suivi.persons - suivi.personsWithSignature;
      people.querySelector('.muted').textContent = 'reçoivent une signature · ' + plural(suivi.addresses, 'adresse e-mail', 'adresses e-mail') + (without ? ' · ' + plural(without, 'personne ciblée', 'personnes ciblées') + ' sans signature' : '');
    }
    if (!fleetData.ok) { value(pcs).textContent = 'indisponible'; return; }
    const on = sortPcs(fleetData, version, p.publishedAtUtc, suivi).confirme.length;
    value(pcs).textContent = on + ' sur ' + plural(fleetData.agents.length, 'PC équipé', 'PC équipés');
  };
  fill();
  // Les retours des PC se mettent à jour tout seuls.
  state.viewTimer = setInterval(() => { if (document.body.contains(fleet)) { fleet.refresh(); fill(); } }, 20000);
}

// ---------- retour à un envoi précédent : bilan puis confirmation ----------

async function openRestore(entry) {
  const r = await api('GET', '/api/publications/' + entry.version + '/restore/preview');
  if (!r.ok) { notify((r.data && r.data.message) || 'Retour impossible à cet envoi.', { kind: 'error' }); return; }
  let preview = r.data;
  const name = envoiName(entry.version, entry.publishedAtUtc);
  const body = h('div', { class: 'dialog-body review-body' });
  const notice = h('div', { class: 'review-notice', role: 'status', 'aria-live': 'polite' });
  const confirm = h('button', { type: 'button', class: 'primary', id: 'restore-confirm' });
  const cancel = h('button', { type: 'button', text: 'Annuler', onclick: () => dialog.close('') });
  const dialog = h('dialog', { class: 'dialog dialog-wide review-dialog', 'aria-labelledby': 'restore-title' },
    h('div', { class: 'dialog-head' }, h('h2', { id: 'restore-title', text: 'Revenir à l\'' + name + ' ?' })),
    notice, body, h('div', { class: 'dialog-actions' }, cancel, confirm));
  const drafts = (state.status && state.status.drafts) || 0;

  const draw = () => {
    const p = preview;
    const parts = [
      h('h3', { class: 'restore-step', text: 'Ce qui va se passer' }),
      h('ul', { class: 'restore-consequences' },
        h('li', {}, 'Les signatures, bannières et destinataires de l\'envoi n° ' + p.restoredVersion + ' repartent aux PC comme un ', h('strong', { text: 'nouvel envoi (n° ' + p.nextVersion + ')' }), '.'),
        h('li', {}, 'Ils s\'appliquent aux ', h('strong', { text: 'personnes d\'aujourd\'hui' }), ' : les nouveaux arrivants reçoivent la signature prévue à l\'époque pour leur groupe.'),
        h('li', { text: 'L\'envoi n° ' + p.lastPublishedVersion + ' reste dans l\'historique : vous pourrez y revenir.' }),
        drafts ? h('li', { text: plural(drafts, 'brouillon reste gardé', 'brouillons restent gardés') + ' pour plus tard (ils ne partent pas).' }) : null),
    ];
    if (p.pendingReplaced.length) parts.push(h('div', { class: 'warning-box' }, icon('alert'), h('p', { text: 'Vos changements prêts à envoyer (' + partsText(p.pendingReplaced) + ') seront remplacés par ceux de l\'envoi n° ' + p.restoredVersion + '. La console en garde une copie de sécurité.' })));
    if (p.pendingPublished.length) parts.push(h('p', { class: 'small-text', text: 'Vos changements prêts à envoyer (' + partsText(p.pendingPublished) + ') partiront en même temps.' }));
    if (!p.canPublish) {
      parts.push(h('div', { class: 'error-box', role: 'alert' }, h('p', { text: 'Retour impossible avec les personnes d\'aujourd\'hui :' }), issuesList((p.issues || []).filter((i) => String(i.severity).toLowerCase() === 'error'))));
    } else {
      parts.push(h('h3', { class: 'restore-step', text: 'Conséquences pour les signatures' }));
      if (p.addresses) parts.push(...impactView(p.addresses, { after: 'Après le retour', example: false }));
      parts.push(h('details', { class: 'review-section', id: 'restore-newcomers', open: p.newcomersCount > 0 && p.newcomersCount <= 20 },
        h('summary', {}, h('strong', { text: p.newcomersCount ? plural(p.newcomersCount, 'personne arrivée', 'personnes arrivées') + ' depuis l\'envoi n° ' + p.restoredVersion : 'Aucune personne arrivée depuis l\'envoi n° ' + p.restoredVersion })),
        p.newcomersCount ? h('ul', { class: 'review-address-list' }, p.newcomers.map((n) => h('li', { class: 'review-address' + (n.signature.none ? ' losing' : '') },
          h('div', { class: 'review-address-who' }, h('strong', { text: n.name }), h('span', { class: 'muted small-text', text: n.address })),
          h('div', { class: 'review-address-what' }, h('span', { text: n.signature.none ? 'Aucune signature après le retour' : 'Recevra « ' + n.signature.templateName + ' »' }),
            h('span', { class: 'muted small-text', text: n.signature.ruleName ? 'Ligne « ' + n.signature.ruleName + ' » de l\'envoi n° ' + p.restoredVersion : '' })))))
          : h('p', { class: 'muted small-text', text: 'Toutes les personnes d\'aujourd\'hui étaient déjà là lors de l\'envoi n° ' + p.restoredVersion + '.' })));
      if (p.templatesKept.length) parts.push(h('p', { class: 'muted small-text', text: 'Signatures et bannières créées depuis : gardées, mais utilisées par aucun destinataire rétabli (' + p.templatesKept.join(', ') + ').' }));
    }
    body.replaceChildren(...parts);
    confirm.textContent = 'Revenir à l\'envoi n° ' + p.restoredVersion + ' et envoyer aux PC';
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
      ? h('div', { class: 'warning-box' }, icon('alert'), h('p', { text: 'Le contenu a changé depuis votre vérification (un collègue a enregistré ou envoyé quelque chose) : le bilan ci-dessous a été actualisé. Relisez-le, puis confirmez.' }))
      : h('div', { class: 'error-box', role: 'alert' }, h('p', { text: 'Retour impossible : ' + ((res.data && res.data.message) || 'erreur de la console') + '. Rien n\'a été envoyé aux PC.' }), res.data && res.data.issues ? issuesList(res.data.issues) : null));
  });
  document.body.append(dialog);
  dialog.showModal();
  (preview.canPublish ? confirm : cancel).focus();
  await new Promise((resolve) => dialog.addEventListener('close', resolve));
  dialog.remove();
  if (done) {
    await refreshStatus();
    notify('Envoi n° ' + done.version + ' parti : retour au contenu de l\'envoi n° ' + entry.version + '. Vous suivez maintenant la confirmation des PC.', { kind: 'success' });
    location.hash = envoiHref(done.version);
  }
}

// ---------- dernier envoi : une ligne et les trois listes ----------

function lastCard(entry) {
  const box = h('section', { class: 'card stack last-card', id: 'publication-last', 'aria-labelledby': 'last-title' },
    h('div', { class: 'last-head' },
      h('h2', { id: 'last-title', text: 'Dernier envoi' }),
      h('a', { class: 'button-link', href: envoiHref(entry.version), text: 'Suivre cet envoi' })),
    h('p', { class: 'last-name' }, h('a', { href: envoiHref(entry.version), text: envoiName(entry.version, entry.publishedAtUtc, { capital: true }) })),
    h('p', { class: 'muted', id: 'publication-last-fleet', text: 'Lecture des PC équipés…' }));
  Promise.all([readFleet(), readSuivi(entry.version)]).then(([fleet, suivi]) => {
    const target = box.querySelector('#publication-last-fleet');
    if (!target) return;
    if (!fleet.ok) { target.textContent = 'Suivi des PC indisponible pour l\'instant.'; return; }
    if (!fleet.agents.length) { target.textContent = 'Aucun PC équipé ne s\'est encore manifesté.'; return; }
    const lists = sortPcs(fleet, entry.version, entry.publishedAtUtc, suivi);
    const link = (key, text, tone) => h('a', { class: 'last-count ' + tone, href: envoiHref(entry.version, { liste: PARAM_OF[key] }), 'data-list': PARAM_OF[key] }, h('strong', { text: String(lists[key].length) }), h('span', { text: ' ' + text }));
    const parts = [
      suivi ? h('span', { class: 'last-people', text: 'Prévu pour ' + plural(suivi.personsWithSignature, 'personne', 'personnes') + ' · ' }) : null,
      link('confirme', lists.confirme.length > 1 ? 'PC ont confirmé' : 'PC a confirmé', 'ok'),
      ' · ', link('attente', 'en attente', lists.attente.length ? 'warning' : 'neutral'),
      ' · ', link('erreur', 'en erreur', lists.erreur.length ? 'danger' : 'neutral'),
      h('span', { class: 'muted', text: ' (sur ' + plural(fleet.agents.length, 'PC équipé', 'PC équipés') + ')' }),
    ];
    target.className = 'last-counts';
    target.replaceChildren(...parts.filter(Boolean));
  });
  return box;
}

// ---------- écran ----------

export async function renderPublications(main, detail, params) {
  if (detail && /^\d+$/.test(detail)) { await renderFollowUp(main, Number(detail), params); return; }
  const [res, reviewRes] = await Promise.all([api('GET', '/api/publications'), api('GET', '/api/publications/review')]);
  const items = (res.ok && Array.isArray(res.data)) ? res.data : null;
  const head = pageHeader({
    title: 'Envois aux PC',
    description: 'Ce qui part vers les PC équipés, et ce qu\'ils en ont fait.',
    help: ['Enregistrer ne suffit pas : les changements partent vers les PC quand vous cliquez sur « Envoyer aux PC », après un bilan. Les brouillons ne partent jamais.',
      'Chaque envoi reste dans l\'historique : « Revenir à cet envoi » (menu ⋯ d\'un envoi) renvoie son contenu comme un nouvel envoi, après un bilan.'],
  });
  if (!items) {
    main.replaceChildren(head, unavailable({ title: 'Historique indisponible', text: 'la console n\'a pas pu lire les envois.', onRetry: () => navigate() }));
    return;
  }
  const latest = items.length ? items[0].version : 0;
  const review = reviewRes.ok ? reviewRes.data : null;

  // Historique : une ligne par envoi ; actions rares dans « ⋯ » ; ce qui a changé replié.
  const entry = (p) => {
    const isLatest = p.version === latest;
    const more = h('details', { class: 'row-menu' }, h('summary', { 'aria-label': 'Plus d\'actions pour l\'envoi n° ' + p.version, title: 'Plus d\'actions', text: '⋯' }),
      h('div', { class: 'row-menu-list' },
        isLatest ? null : h('button', { type: 'button', class: 'restore-button', text: 'Revenir à cet envoi…', disabled: !p.canRestore || undefined, title: p.canRestore ? null : 'Envoi antérieur à l\'historique détaillé : retour impossible.', onclick: () => { more.open = false; openRestore(p); } }),
        h('a', { class: 'button-link subtle', href: '/api/publications/' + p.version + '/kit', download: 'sigmgr-kit-passerelle-v' + p.version + '.zip', text: 'Télécharger le kit passerelle' })));
    return h('article', { class: 'pub-entry' + (isLatest ? ' current' : ''), id: 'publication-' + p.version, 'aria-labelledby': 'pub-title-' + p.version },
      h('div', { class: 'pub-head' },
        h('h3', { id: 'pub-title-' + p.version }, h('a', { href: envoiHref(p.version), text: envoiName(p.version, p.publishedAtUtc, { capital: true }) })),
        isLatest ? badge('En place', 'ok') : null,
        p.restoredFromVersion ? badge('Retour à l\'envoi n° ' + p.restoredFromVersion, 'warning') : null,
        h('span', { class: 'muted small-text pub-when', text: 'envoyé ' + momentText(p.publishedAtUtc) }),
        h('span', { class: 'pub-actions' }, h('a', { class: 'button-link small', href: envoiHref(p.version), text: 'Suivi' }), more)),
      h('details', { class: 'pub-changes' }, h('summary', { text: 'Ce qui a changé' + (p.changes && p.changes.comparedToVersion ? ' depuis l\'envoi n° ' + p.changes.comparedToVersion : '') }), changesView(p.changes, p.version)));
  };

  main.replaceChildren(...[
    head,
    pendingCard(review, latest),
    latest ? lastCard(items[0]) : null,
    items.length
      ? h('section', { class: 'card pub-history', id: 'publication-history', 'aria-labelledby': 'pub-history-title' }, h('h2', { id: 'pub-history-title', text: 'Historique des envois' }), items.map(entry))
      : null].filter(Boolean));
}
