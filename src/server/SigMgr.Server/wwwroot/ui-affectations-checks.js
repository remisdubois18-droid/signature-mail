// Écrans « Destinataires et périodes » : vérifications calculées par la console sur la saisie (rien n'est enregistré).
// - qui est inclus, exclu (exceptions), qui reçoit une signature plus précise ou est à égalité — /api/rules/coverage ;
// - personnes qui changent de signature — /api/rules/compare ;
// - qui reçoit quoi à quelques dates (avant, premier jour, après) — /api/rules/timeline.
// Ces calculs portent sur la « signature de chacun » (les bannières ont leur propre bilan, /api/ajouts/bilan).
import { h, api, contextLink, isoToday } from './core.js';
import { dayText, dayTextAuto, plural, audienceText, addDays } from './ui-commun.js';
import { KIND_HINT, isAddition } from './ui-affectations-text.js';

const SHOWN = 12;

// Lignes « signature de chacun » d'une liste (sans les bannières), avec des priorités suivant l'ordre donné.
export function renumbered(rules) {
  return rules.filter((r) => !isAddition(r)).map((r, i) => ({ ...r, priority: (i + 1) * 10 }));
}

// Brouillon compté « comme s'il était prêt » (vérification de la saisie).
export const asLive = (rule) => ({ ...rule, draft: false });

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

// ---------- inclus, exclus, signature plus précise ----------

export async function coverageFor(rules, index, date, limit = 300) {
  const r = await api('POST', '/api/rules/coverage', { rules: renumbered(rules), date, limit });
  if (!r.ok || !Array.isArray(r.data)) return { error: (r.data && r.data.message) || 'Calcul impossible pour l\'instant.' };
  return r.data.find((c) => c.index === index) || { error: 'Calcul impossible pour l\'instant.' };
}

// Au-delà de ce nombre de personnes, l'écart est résumé et la liste des noms repliée (en deçà : les noms sont l'explication).
const GAP_SHOWN = 5;

// c : couverture de la ligne ; rule : saisie ; dateLabel : « aujourd'hui », « le 1er mars (premier jour) ».
// Ordre de lecture : combien la recevront, sur combien de personnes visées, qui ne la recevra pas et pourquoi (nom par nom).
export function gapView(c, rule, { dateLabel, signature, savedId, date } = {}) {
  if (c.error) return h('p', { class: 'warning-box', text: c.error });
  const applied = c.appliedCount; const shadowed = c.shadowedCount; const excluded = c.excludedCount; const disabled = c.disabledCount;
  const population = applied + shadowed + excluded + disabled;
  const parts = [];
  if (rule.enabled === false) {
    parts.push(h('p', { class: 'warning-box', text: 'Arrêtée : elle ne s\'applique à personne. Les personnes ci-dessous gardent leur signature actuelle.' }));
  } else if (!c.active) {
    parts.push(h('p', { class: 'warning-box', text: 'Hors de la période à cette date : elle ne s\'applique à personne.' }));
  }
  const receive = rule.action === 'NoSignature' ? 'n\'auront aucune signature' : rule.action === 'KeepPersonal' ? 'garderont leur propre signature' : 'recevront « ' + signature + ' »';
  const receiveOne = rule.action === 'NoSignature' ? 'n\'aura aucune signature' : rule.action === 'KeepPersonal' ? 'gardera sa propre signature' : 'recevra « ' + signature + ' »';
  parts.push(h('p', { class: 'check-figure ok', id: 'check-applied' }, h('strong', { text: String(applied) }), ' ' + (applied > 1 ? receive : receiveOne) + ' ' + dateLabel + '.'));
  const who = audienceText(rule, { exceptions: false });
  parts.push(h('p', { class: 'check-figure muted', id: 'check-population' }, h('strong', { text: who.charAt(0).toUpperCase() + who.slice(1) + ' : ' + plural(population, 'personne', 'personnes') }), ' dans Personnes et services.'));

  const gap = shadowed + excluded + disabled;
  // Personne ne la reçoit parce qu'une même ligne, plus haut, décide pour tous : le dire en clair, avec le remède.
  const deciders = [...new Set(c.shadowed.map((s) => s.decidedBy).filter(Boolean))];
  if (applied === 0 && shadowed > 0 && deciders.length === 1 && rule.enabled !== false && c.active) {
    parts.push(h('p', { class: 'warning-box', id: 'check-shadowed-all' }, 'Personne ne la recevra : « ' + deciders[0] + ' » est plus précise pour ces personnes et passe avant. Pour la leur donner quand même, nommez ces personnes ici, ou ajoutez-les en exception dans « ' + deciders[0] + ' ».'));
  }
  if (gap > 0 && rule.enabled !== false && c.active) {
    const reasons = [
      ...c.excluded.map((p) => ({ p, why: 'exclu(e) par une exception' + kindHint(p), kind: 'excluded' })),
      ...c.shadowed.map((s) => ({ p: s.person, why: s.decidedBy ? (s.decidedBySignature === 'Signature personnelle' ? 'garde sa propre signature' : s.decidedBySignature === 'Aucune signature' ? 'n\'a aucune signature' : 'reçoit « ' + s.decidedBySignature + ' »') + ' : « ' + s.decidedBy + ' » passe avant' + (s.reason ? ' (' + s.reason + ')' : '') : 'aucun choix ne la concerne', kind: 'shadowed' })),
      ...c.disabled.map((p) => ({ p, why: 'désactivé(e) dans Personnes et services' + kindHint(p), kind: 'disabled' })),
    ];
    const listed = reasons.length;
    const names = foldList(reasons, (r) => [personLink(r.p), h('span', { class: 'muted small-text gap-' + r.kind, text: ' — ' + r.why })], { more: 'Voir toutes ces personnes' });
    const more = gap > listed ? h('p', { class: 'muted small-text', text: '… et ' + (gap - listed) + ' autres (liste limitée).' }) : null;
    const head = h('strong', { text: plural(gap, 'personne ne la recevra pas', 'personnes ne la recevront pas') });
    const detail = [excluded ? plural(excluded, 'exclue', 'exclues') + ' (exceptions)' : '', shadowed ? plural(shadowed, 'reçoit', 'reçoivent') + ' une signature plus précise' : '', disabled ? plural(disabled, 'désactivée', 'désactivées') : ''].filter(Boolean).join(', ');
    parts.push(gap <= GAP_SHOWN
      ? h('div', { class: 'check-gap', id: 'check-gap' }, h('p', {}, head, ' :'), names, more)
      : h('div', { class: 'check-gap', id: 'check-gap' },
        h('p', {}, head, h('span', { class: 'muted small-text', text: ' : ' + detail + '.' })),
        h('details', { class: 'check-details' }, h('summary', { text: 'Voir ces personnes et pourquoi' }), names, more)));
  }
  const mailboxes = c.applied.filter((p) => p.kind === 'SharedMailbox');
  if (mailboxes.length && rule.action === 'ApplyTemplate') {
    parts.push(h('p', { class: 'small-text check-note' }, 'Dont ' + plural(mailboxes.length, 'boîte partagée', 'boîtes partagées') + ' : ', mailboxes.slice(0, 3).map((p, i) => [i ? ', ' : '', personLink(p)]).flat(), '. Ajoutez une exception si elle ne doit pas recevoir cette signature.'));
  }
  if (applied > 0) {
    parts.push(h('details', { class: 'check-details', id: 'check-included' },
      h('summary', { text: 'Voir les ' + plural(applied, 'personne incluse', 'personnes incluses') }),
      foldList(c.applied, (p) => [personLink(p), h('span', { class: 'muted small-text', text: ' ' + p.email + kindHint(p) })]),
      applied > c.applied.length ? h('p', { class: 'muted small-text', text: '… liste limitée aux ' + c.applied.length + ' premières personnes.' }) : null,
      savedId ? contextLink({ href: '#/result/rule:' + encodeURIComponent(savedId) + (date && date !== isoToday() ? '?date=' + date : ''), text: 'Voir dans « Signature de chacun »' }) : null));
  }
  return h('div', { class: 'stack check-coverage' }, parts);
}

// ---------- avertissement : des personnes ont déjà une autre signature ----------

// Au moment de choisir les destinataires : qui passera de sa signature actuelle à celle-ci, qui gardera une signature
// plus précise (et pourquoi), qui est aussi dans un autre groupe qui a sa signature : la question est posée tout de suite
// (« les faire passer à cette signature ? »), sinon elle reste dans « À décider ».
// c : couverture de la saisie (/api/rules/coverage) ; diff : comparaison avant / après (/api/rules/compare) ;
// tie : égalité retenue par le formulaire { count, personIds:Set, others:[{ id, name, signature }] } ; tieChoice :
// « mine » (elles passent à cette signature), « theirs » (elles gardent l'autre), null ; onTie(choix).
export function overlapView(c, diff, rule, { signature, editing = false, tie = null, tieChoice = null, onTie } = {}) {
  if (!c || c.error || rule.enabled === false) return '';
  const tiedIds = tie ? tie.personIds : new Set();
  const mine = rule.action === 'NoSignature' ? 'aucune signature' : rule.action === 'KeepPersonal' ? 'leur propre signature' : '« ' + signature + ' »';
  const items = [];
  // 1. Personnes qui reçoivent aujourd'hui une autre signature et passeront à celle-ci.
  if (diff && !diff.error && diff.count) {
    const groups = new Map();
    for (const p of diff.people || []) {
      if (p.after && p.after.signature === p.before.signature) continue;
      if (tiedIds.has(p.id)) continue;
      const key = p.before.signature + '\u0001' + (p.messages === 'internal' ? 'internal' : '');
      groups.set(key, (groups.get(key) || 0) + 1);
    }
    const partial = diff.count > (diff.people || []).length;
    for (const [key, n] of groups) {
      const [before, scope] = key.split('\u0001');
      const suffix = scope === 'internal' ? ' pour leurs messages internes' : '';
      const who = before === 'Aucune signature' ? plural(n, 'personne n\'a', 'personnes n\'ont') + ' aucune signature aujourd\'hui'
        : before === 'Signature personnelle' ? plural(n, 'personne garde', 'personnes gardent') + ' aujourd\'hui sa propre signature'
          : plural(n, 'personne reçoit', 'personnes reçoivent') + ' déjà « ' + before + ' »';
      items.push(h('li', { class: 'overlap-switch' }, h('strong', { text: who + suffix }), ' : ' + (n > 1 ? 'elles recevront ' : 'elle recevra ') + mine + ' à la place.'));
    }
    if (partial) items.push(h('li', { class: 'muted small-text', text: '… et d\'autres (' + diff.count + ' personnes en tout changent de signature).' }));
  }
  // 2. Personnes visées qui garderont une signature plus précise.
  if (c.active) {
    const keep = new Map();
    for (const s of c.shadowed || []) {
      if (!s.decidedBy || tiedIds.has(s.person.id)) continue;
      const key = (s.decidedBySignature || '') + '\u0001' + (s.reason || '');
      keep.set(key, (keep.get(key) || 0) + 1);
    }
    const total = (c.shadowedCount || 0) - (c.shadowed || []).filter((s) => tiedIds.has(s.person.id)).length;
    let counted = 0;
    for (const [key, n] of keep) {
      counted += n;
      const [sig, reason] = key.split('\u0001');
      const what = sig === 'Aucune signature' ? 'resteront sans signature' : sig === 'Signature personnelle' ? 'garderont leur propre signature' : 'garderont « ' + sig + ' »';
      const whatOne = sig === 'Aucune signature' ? 'restera sans signature' : sig === 'Signature personnelle' ? 'gardera sa propre signature' : 'gardera « ' + sig + ' »';
      items.push(h('li', { class: 'overlap-keep' }, h('strong', { text: plural(n, 'personne', 'personnes') }), ' ' + (n > 1 ? what : whatOne) + (reason ? ' (' + reason + ')' : ', plus précise pour elles') + '.'));
    }
    if (total > counted) items.push(h('li', { class: 'muted small-text', text: '… et ' + (total - counted) + ' autres personnes gardent une autre signature.' }));
  }
  // 3. Égalité entre deux groupes : la question est posée tout de suite.
  if (tie && tie.count) {
    const theirs = [...new Set(tie.others.map((o) => '« ' + o.signature + ' »'))].join(' ou ');
    const radio = (value, label) => h('label', { class: 'uc-choice' + (tieChoice === value ? ' selected' : '') },
      h('input', { type: 'radio', name: 'rule-tie', value, id: 'rule-tie-' + value, checked: tieChoice === value, onchange: () => onTie && onTie(value) }),
      h('span', { text: label }));
    items.push(h('li', { class: 'overlap-tied' },
      h('p', {}, h('strong', { text: plural(tie.count, 'personne est', 'personnes sont') + ' aussi dans un groupe' }), ' qui reçoit ' + theirs + '. ' + (tie.count > 1 ? 'Elles reçoivent :' : 'Elle reçoit :')),
      h('div', { class: 'uc-choice-row', role: 'radiogroup', 'aria-label': 'Quelle signature pour ces personnes ?' },
        radio('mine', mine.charAt(0).toUpperCase() + mine.slice(1) + ' : les faire passer à celle-ci'),
        radio('theirs', theirs + ' : elles la gardent')),
      tieChoice ? null : h('p', { class: 'small-text muted', text: 'Sans réponse, la question restera dans « À décider » après l\'enregistrement.' })));
  }
  if (!items.length) return '';
  return h('div', { class: 'warning-box stack overlap-box', id: 'rule-overlap-box', role: 'status' },
    h('p', {}, h('strong', { text: editing ? 'Avec ces modifications, certaines personnes changent de signature :' : 'Certaines personnes ont déjà une autre signature :' })),
    h('ul', { class: 'overlap-list' }, items));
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
    h('span', { class: 'muted small-text', text: (p.date === today ? ' dès l\'envoi aux PC' : ' à partir du ' + dayTextAuto(p.date)) + (p.after.rule ? ' — ligne « ' + p.after.rule + ' »' : '') }),
  ], { className: 'check-list changes-list', more: 'Voir toutes les personnes' });
  if (fold) return h('details', { class: 'check-details check-changes' }, h('summary', {}, heading), list);
  return h('div', { class: 'stack check-changes' }, h('p', {}, heading), list);
}

// ---------- campagne : avant, premier jour, après ----------

export async function timelineFor(rules, index, dates) {
  const r = await api('POST', '/api/rules/timeline', { rules: renumbered(rules), index, dates, limit: 200 });
  if (!r.ok) return { error: (r.data && r.data.message) || 'Vérification impossible pour l\'instant.' };
  return r.data;
}

// Dates à vérifier pour une période : veille du début, premier jour, lendemain de la fin (ou aujourd'hui sans début).
export function checkDates(from, until, today = isoToday()) {
  const dates = [];
  if (from) dates.push({ date: addDays(from, -1), label: 'Avant', hint: 'la veille du début', kind: 'before' }, { date: from, label: 'Pendant', hint: 'le premier jour', kind: 'first' });
  else dates.push({ date: today, label: 'Pendant', hint: 'aujourd\'hui', kind: 'first' });
  if (until) dates.push({ date: addDays(until, 1), label: 'Après', hint: 'le lendemain de la fin', kind: 'after' });
  return dates;
}

// dates : [{ date, label, hint }]. Bilan par date (la case de la ligne vérifiée est surlignée), verdict, détail replié.
export function timelineView(t, dates) {
  if (t.error) return h('p', { class: 'warning-box', text: t.error });
  const summary = h('ol', { class: 'timeline-days', id: 'timeline-days' }, t.dates.map((d, i) => h('li', { class: 'timeline-day' + (dates[i].kind === 'first' ? ' first' : '') },
    h('p', { class: 'timeline-day-label' }, h('strong', { text: dates[i].label }), h('span', { class: 'muted small-text block', text: (dates[i].hint ? dates[i].hint + ', ' : '') + dayText(d.date, true) })),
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
    verdict = different.length === 0
      ? h('p', { class: 'ok-box ok-line', id: 'timeline-verdict', text: '✓ Le lendemain de la fin, chacun retrouve sa signature d\'avant, toute seule : rien à refaire.' })
      : h('p', { class: 'warning-box', id: 'timeline-verdict', text: plural(different.length, 'personne n\'aura pas', 'personnes n\'auront pas') + ' la même signature après la fin qu\'avant le début (une autre ligne change entre-temps) : ' + different.slice(0, 5).map((p) => p.name).join(', ') + (different.length > 5 ? '…' : '') + '.' });
  }
  return h('div', { class: 'stack timeline' },
    summary,
    verdict,
    h('details', { class: 'check-details timeline-detail' }, h('summary', { text: 'Détail par personne (' + t.total + ')' }),
      h('div', { class: 'table-wrap timeline-wrap' }, h('table', { class: 'timeline-table' }, h('thead', {}, head), h('tbody', {}, rows))),
      t.total > t.people.length ? h('p', { class: 'muted small-text', text: 'Tableau limité aux ' + t.people.length + ' premières personnes ; le bilan compte tout le monde.' }) : null,
      t.disabled ? h('p', { class: 'muted small-text', text: plural(t.disabled, 'personne désactivée n\'est pas comptée', 'personnes désactivées ne sont pas comptées') + ' (aucune signature).' }) : null));
}
