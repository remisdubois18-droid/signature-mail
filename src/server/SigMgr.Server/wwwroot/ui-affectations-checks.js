// Écran « Affectations » : vérifications calculées par la console sur le brouillon (rien n'est enregistré).
// - écart entre la population visée et les bénéficiaires (noms et motifs) — /api/rules/coverage ;
// - personnes qui changent de signature — /api/rules/compare ;
// - qui reçoit quoi à quelques dates (campagne : veille, premier jour, lendemain de la fin) — /api/rules/timeline.
import { h, api, contextLink, isoToday } from './core.js';
import { dayText, dayTextAuto, plural, KIND_HINT } from './ui-affectations-text.js';

const SHOWN = 12;

export function renumbered(rules) {
  return rules.map((r, i) => ({ ...r, priority: (i + 1) * 10 }));
}

function personLink(p) {
  return contextLink({ href: '#/directory?personne=' + encodeURIComponent(p.id), text: p.name, className: 'person-link' });
}

function kindHint(p) {
  return KIND_HINT[p.kind] ? ' (' + KIND_HINT[p.kind] + ')' : '';
}

// Liste dépliable au-delà de quelques éléments (les plus longues restent lisibles).
export function foldList(items, render, { className = 'check-list', more = 'Afficher tout' } = {}) {
  const list = h('ul', { class: className });
  const toggle = h('button', { type: 'button', class: 'link-button' });
  let open = false;
  const draw = () => {
    list.replaceChildren(...(open ? items : items.slice(0, SHOWN)).map((item) => h('li', {}, render(item))));
    toggle.hidden = items.length <= SHOWN;
    toggle.textContent = open ? 'Réduire la liste' : more + ' (' + items.length + ')';
  };
  toggle.addEventListener('click', () => { open = !open; draw(); });
  draw();
  return h('div', {}, list, toggle);
}

// ---------- écart population / bénéficiaires ----------

export async function coverageFor(rules, index, date, limit = 300) {
  const r = await api('POST', '/api/rules/coverage', { rules: renumbered(rules), date, limit });
  if (!r.ok || !Array.isArray(r.data)) return { error: (r.data && r.data.message) || 'Calcul impossible pour l\'instant.' };
  return r.data.find((c) => c.index === index) || { error: 'Calcul impossible pour l\'instant.' };
}

// Au-delà de ce nombre de personnes, l'écart est résumé et la liste des noms repliée (en deçà : les noms sont l'explication).
const GAP_SHOWN = 5;

// c : couverture de l'affectation ; rule : brouillon ; dateLabel : « aujourd'hui », « le 1er mars (premier jour) ».
// Ordre de lecture : combien la recevront, sur combien de personnes visées, qui ne la recevra pas et pourquoi (nom par nom).
export function gapView(c, rule, { dateLabel, signature, savedId, date } = {}) {
  if (c.error) return h('p', { class: 'warning-box', text: c.error });
  const applied = c.appliedCount; const shadowed = c.shadowedCount; const excluded = c.excludedCount; const disabled = c.disabledCount;
  const population = applied + shadowed + excluded + disabled;
  const parts = [];
  if (rule.enabled === false) {
    parts.push(h('p', { class: 'warning-box', text: 'Affectation désactivée : elle ne s\'applique à personne. Les personnes ci-dessous gardent leur signature actuelle.' }));
  } else if (!c.active) {
    parts.push(h('p', { class: 'warning-box', text: 'Hors de la période à cette date : elle ne s\'applique à personne.' }));
  }
  const receive = rule.action === 'NoSignature' ? 'n\'auront aucune signature' : 'recevront « ' + signature + ' »';
  const receiveOne = rule.action === 'NoSignature' ? 'n\'aura aucune signature' : 'recevra « ' + signature + ' »';
  parts.push(h('p', { class: 'check-figure ok', id: 'check-applied' }, h('strong', { text: String(applied) }), ' ' + (applied > 1 ? receive : receiveOne) + ' ' + dateLabel + '.'));
  const who = rule.target.kind === 'All' ? 'Tout le monde' : rule.target.kind === 'Group' ? 'Groupe ' + (rule.target.value || '…') : 'Personne ou adresse visée';
  parts.push(h('p', { class: 'check-figure muted', id: 'check-population' }, h('strong', { text: who + ' : ' + plural(population, 'personne', 'personnes') }), ' dans l\'annuaire.'));

  const gap = shadowed + excluded + disabled;
  if (gap > 0 && rule.enabled !== false && c.active) {
    const reasons = [
      ...c.excluded.map((p) => ({ p, why: 'exclu(e) par une exception' + kindHint(p) })),
      ...c.shadowed.map((s) => ({ p: s.person, why: s.decidedBy ? 'reçoit « ' + s.decidedBySignature + ' » : l\'affectation « ' + s.decidedBy + ' » est prioritaire' : 'aucune affectation ne la concerne' })),
      ...c.disabled.map((p) => ({ p, why: 'désactivé(e) dans l\'annuaire' + kindHint(p) })),
    ];
    const listed = reasons.length;
    const names = foldList(reasons, (r) => [personLink(r.p), h('span', { class: 'muted small-text', text: ' — ' + r.why })], { more: 'Voir toutes ces personnes' });
    const more = gap > listed ? h('p', { class: 'muted small-text', text: '… et ' + (gap - listed) + ' autres (liste limitée).' }) : null;
    const head = h('strong', { text: plural(gap, 'personne ne la recevra pas', 'personnes ne la recevront pas') });
    parts.push(gap <= GAP_SHOWN
      ? h('div', { class: 'check-gap', id: 'check-gap' }, h('p', {}, head, ' :'), names, more)
      : h('div', { class: 'check-gap', id: 'check-gap' },
        h('p', {}, head, h('span', { class: 'muted small-text', text: ' : ' + [excluded ? plural(excluded, 'exception', 'exceptions') : '', shadowed ? plural(shadowed, 'servie par une affectation prioritaire', 'servies par une affectation prioritaire') : '', disabled ? plural(disabled, 'désactivée', 'désactivées') : ''].filter(Boolean).join(', ') + '.' })),
        h('details', { class: 'check-details' }, h('summary', { text: 'Voir ces personnes et pourquoi' }), names, more)));
  }
  const mailboxes = c.applied.filter((p) => p.kind === 'SharedMailbox');
  if (mailboxes.length && rule.action !== 'NoSignature') {
    parts.push(h('p', { class: 'small-text check-note' }, 'Dont ' + plural(mailboxes.length, 'boîte partagée', 'boîtes partagées') + ' : ', mailboxes.slice(0, 3).map((p, i) => [i ? ', ' : '', personLink(p)]).flat(), '. Ajoutez une exception si elle ne doit pas recevoir cette signature.'));
  }
  if (applied > 0) {
    parts.push(h('details', { class: 'check-details' },
      h('summary', { text: 'Voir les ' + plural(applied, 'bénéficiaire', 'bénéficiaires') }),
      foldList(c.applied, (p) => [personLink(p), h('span', { class: 'muted small-text', text: ' ' + p.email + kindHint(p) })]),
      applied > c.applied.length ? h('p', { class: 'muted small-text', text: '… liste limitée aux ' + c.applied.length + ' premières personnes.' }) : null,
      savedId ? contextLink({ href: '#/result/rule:' + encodeURIComponent(savedId) + (date && date !== isoToday() ? '?date=' + date : ''), text: 'Voir dans « Qui reçoit quoi »' }) : null));
  }
  return h('div', { class: 'stack check-coverage' }, parts);
}

// ---------- qui change de signature ----------

export async function compareRules(before, after, limit = 300) {
  const r = await api('POST', '/api/rules/compare', { before: renumbered(before), after: renumbered(after), date: isoToday(), limit });
  if (!r.ok) return { error: (r.data && r.data.message) || 'Calcul impossible pour l\'instant.' };
  return r.data;
}

// fold : le nombre seul, la liste nominative repliée (formulaire) ; sinon la liste est visible (bilan avant de valider).
// lead : début de phrase avant le nombre (« Avec ces modifications : »).
export function changesView(result, { empty = 'Personne ne change de signature.', title, fold = false, lead = '' } = {}) {
  if (!result) return h('p', { class: 'muted', text: 'Calcul en cours…' });
  if (result.error) return h('p', { class: 'warning-box', text: result.error });
  if (!result.count) return h('p', { class: fold ? 'muted small-text' : 'ok-text', text: empty });
  const today = isoToday();
  const heading = [
    lead || null,
    h('strong', { text: title ? title(result.count) : plural(result.count, 'personne change de signature', 'personnes changent de signature') }),
    result.count > result.people.length ? ' (liste limitée aux ' + result.people.length + ' premières)' : null,
  ];
  const list = foldList(result.people, (p) => [
    personLink(p), ' : ',
    h('span', { class: 'sig-before', text: '« ' + p.before.signature + ' »' }), ' → ',
    h('span', { class: 'sig-after', text: '« ' + p.after.signature + ' »' }),
    h('span', { class: 'muted small-text', text: (p.date === today ? ' dès aujourd\'hui' : ' à partir du ' + dayTextAuto(p.date)) + (p.after.rule ? ' — affectation « ' + p.after.rule + ' »' : '') }),
  ], { className: 'check-list changes-list', more: 'Voir toutes les personnes' });
  if (fold) return h('details', { class: 'check-details check-changes' }, h('summary', {}, heading), list);
  return h('div', { class: 'stack check-changes' }, h('p', {}, heading), list);
}

// ---------- campagne : trois dates ----------

export async function timelineFor(rules, index, dates) {
  const r = await api('POST', '/api/rules/timeline', { rules: renumbered(rules), index, dates, limit: 200 });
  if (!r.ok) return { error: (r.data && r.data.message) || 'Vérification impossible pour l\'instant.' };
  return r.data;
}

// dates : [{ date, label }]. Bilan par date (la case de l'affectation vérifiée est surlignée), verdict, détail replié.
export function timelineView(t, dates) {
  if (t.error) return h('p', { class: 'warning-box', text: t.error });
  // Bilan par date (lisible d'un coup d'œil), puis détail par personne à la demande.
  const summary = h('ol', { class: 'timeline-days', id: 'timeline-days' }, t.dates.map((d, i) => h('li', { class: 'timeline-day' + (dates[i].kind === 'first' ? ' first' : '') },
    h('p', { class: 'timeline-day-label' }, h('strong', { text: dates[i].label }), h('span', { class: 'muted small-text block', text: dayText(d.date, true) })),
    h('ul', { class: 'timeline-groups' }, d.groups.map((g) => h('li', { class: g.byThisRule ? 'campaign' : '' }, h('strong', { text: String(g.count) }), ' × ' + g.signature))))));
  const head = h('tr', {}, h('th', { scope: 'col', text: 'Personne' }), dates.map((d) => h('th', { scope: 'col', text: d.label })));
  const rows = t.people.map((p) => h('tr', {},
    h('td', { class: 'timeline-person' }, h('strong', { text: p.name }), h('span', { class: 'muted small-text block', text: p.email })),
    p.cells.map((c) => h('td', { class: c.byThisRule ? 'campaign' : '' }, c.signature))));
  // La signature habituelle revient-elle le lendemain ? (même signature que la veille pour chacun)
  let verdict = null;
  const before = dates.findIndex((d) => d.kind === 'before');
  const after = dates.findIndex((d) => d.kind === 'after');
  if (before >= 0 && after >= 0) {
    const different = t.people.filter((p) => p.cells[before].signature !== p.cells[after].signature);
    // Tout va bien : une simple ligne verte (la classe ok-box reste pour les parcours existants, affichée comme une ligne).
    verdict = different.length === 0
      ? h('p', { class: 'ok-box ok-line', id: 'timeline-verdict', text: '✓ Le lendemain de la fin, chacun retrouve sa signature d\'avant : la signature habituelle revient toute seule, sans republier.' })
      : h('p', { class: 'warning-box', id: 'timeline-verdict', text: plural(different.length, 'personne n\'aura pas', 'personnes n\'auront pas') + ' la même signature le lendemain de la fin que la veille du début (une autre affectation change entre-temps) : ' + different.slice(0, 5).map((p) => p.name).join(', ') + (different.length > 5 ? '…' : '') + '.' });
  }
  return h('div', { class: 'stack timeline' },
    summary,
    verdict,
    h('details', { class: 'check-details timeline-detail' }, h('summary', { text: 'Détail par personne (' + t.total + ')' }),
      h('div', { class: 'table-wrap timeline-wrap' }, h('table', { class: 'timeline-table' }, h('thead', {}, head), h('tbody', {}, rows))),
      t.total > t.people.length ? h('p', { class: 'muted small-text', text: 'Tableau limité aux ' + t.people.length + ' premières personnes ; le bilan compte tout le monde.' }) : null,
      t.disabled ? h('p', { class: 'muted small-text', text: plural(t.disabled, 'personne désactivée dans l\'annuaire n\'est pas comptée', 'personnes désactivées dans l\'annuaire ne sont pas comptées') + ' (aucune signature).' }) : null));
}
