import { state, h, api, issuesList, previewFrame, isoToday, frDate, contextLink, routeHref, pageHeader } from './core.js';
import { dayText, plural } from './ui-commun.js';
import { isAddition } from './ui-affectations-text.js';

// ---------- écran « Signature de chacun » (second niveau de « Destinataires et périodes ») ----------
// Adresse : #/result[/rule:<id> | /template:<id> | /template:none | /template:personal][?date=aaaa-mm-jj&q=…&template=…&rule=…&banner=…]
// Tableau Personne / Signature : la signature de chacun (de l'organisation, la sienne écrite dans Outlook, ou aucune) et,
// dessous, les bannières ajoutées. Une recherche, et « Filtres » (signature, bannière, ligne de la liste, date) ; les
// filtres actifs restent visibles en puces et sont recopiés dans l'adresse (un « Retour » les retrouve). Détail à droite :
// l'aperçu, puis « Pourquoi cette signature ? » replié. Liste affichée par paquets (annuaire volumineux).

const STEP = 200;
// Retenus pendant la session : l'écran se redessine quand la date change (panneau ouvert) ou d'une personne à l'autre.
let filtersOpen = false;
let whyOpen = false;

const capital = (t) => t.charAt(0).toUpperCase() + t.slice(1);

export async function renderResult(main, arg, params) {
  const p = params || new URLSearchParams();
  const filters = { q: p.get('q') || '', template: p.get('template') || '', rule: p.get('rule') || '', banner: p.get('banner') || '' };
  if (arg && arg.startsWith('rule:')) {
    const id = arg.slice(5);
    const rule = state.rules.find((r) => r.id === id);
    if (rule && isAddition(rule)) filters.banner = id; else filters.rule = id;
  }
  if (arg && arg.startsWith('template:')) filters.template = arg.slice(9);
  // La date vient de l'adresse (aujourd'hui sinon) : un lien partagé ou un « Retour » montre la même chose.
  const requestedDate = p.get('date');
  const day = requestedDate && /^\d{4}-\d{2}-\d{2}$/.test(requestedDate) ? requestedDate : isoToday();
  const isToday = day === isoToday();
  state.previewDate = isToday ? '' : day;
  const dateQuery = '&date=' + day;
  const res = await api('GET', '/api/assignments?' + dateQuery.slice(1));
  const head = pageHeader({
    title: 'Signature de chacun',
    description: 'Ce que chaque personne recevra : sa signature et les bannières ajoutées dessous.',
    help: [
      'Calculé sur ce qui est enregistré (brouillons non compris), adresse par adresse. Rien n\'est envoyé aux PC tant que vous n\'avez pas cliqué sur « Envoyer aux PC ».',
      'Cliquez sur une personne pour voir sa signature et pourquoi elle la reçoit. « Filtres » : par signature, par bannière, par ligne de « Destinataires et périodes », ou à une autre date (pour voir une campagne programmée).',
      'L\'export (fichier lisible par Excel) reprend la recherche et les filtres en cours.',
    ],
  });
  const backToRules = h('p', { class: 'small-text' }, contextLink({ href: '#/rules', text: '← Destinataires et périodes', className: 'back-link-inline' }));
  if (!res.data || !res.data.ok) {
    main.replaceChildren(h('div', { class: 'dest-screen stack' }, backToRules, head, h('div', { class: 'card stack' }, h('h2', { text: 'À corriger avant tout envoi aux PC' }), issuesList(res.data && res.data.issues))));
    return;
  }

  const rows = res.data.rows;
  const changes = res.data.scheduledChanges || [];
  const tbody = h('tbody');
  const count = h('span', { class: 'muted small-text', id: 'result-count', 'aria-live': 'polite' });
  const moreButton = h('button', { type: 'button', class: 'small', id: 'result-more', hidden: true });
  const detail = h('div', { class: 'card stack', id: 'result-detail' }, h('p', { class: 'muted', text: 'Cliquez sur une personne pour voir sa signature et pourquoi elle la reçoit.' }));
  let shown = STEP;

  // ---------- date ----------
  const goDate = (value) => { state.previewDate = value; location.hash = routeHref('result', null, { ...currentParams(), date: value === isoToday() ? '' : value }); };
  const dateInput = h('input', { type: 'date', id: 'result-date', value: day });
  dateInput.addEventListener('change', () => goDate(dateInput.value || isoToday()));

  // ---------- filtres ----------
  const search = h('input', { type: 'search', id: 'result-search', placeholder: 'Rechercher un nom ou une adresse…', value: filters.q, 'aria-label': 'Rechercher une personne ou une adresse' });
  const templateOptions = new Map();
  const ruleOptions = new Map();
  const bannerOptions = new Map();
  let hasNone = false;
  let hasPersonal = false;
  for (const row of rows) {
    if (row.personal) hasPersonal = true; else if (row.action === 'NoSignature') hasNone = true; else templateOptions.set(row.templateId, row.templateName || row.templateId);
    ruleOptions.set(row.ruleId, row.ruleName);
    for (const a of row.additions || []) bannerOptions.set(a.ruleId, a.name);
  }
  // Une bannière demandée par l'adresse mais absente à cette date (programmée plus tard) reste proposée.
  if (filters.banner && !bannerOptions.has(filters.banner)) { const r = state.rules.find((x) => x.id === filters.banner); if (r) bannerOptions.set(r.id, r.name || r.id); }
  const byLabel = (a, b) => String(a[1]).localeCompare(String(b[1]), 'fr');
  const templateSelect = h('select', { id: 'result-template' },
    h('option', { value: '', text: 'Toutes les signatures' }),
    [...templateOptions].sort(byLabel).map(([id, name]) => h('option', { value: id, text: name })),
    hasPersonal ? h('option', { value: 'personal', text: 'Sa propre signature' }) : null,
    hasNone ? h('option', { value: 'none', text: 'Aucune signature' }) : null);
  const bannerSelect = h('select', { id: 'result-banner' },
    h('option', { value: '', text: 'Avec ou sans bannière' }),
    h('option', { value: 'any', text: 'Avec au moins une bannière' }),
    h('option', { value: 'without', text: 'Sans bannière' }),
    [...bannerOptions].sort(byLabel).map(([id, name]) => h('option', { value: id, text: 'Bannière « ' + name + ' »' })));
  const ruleSelect = h('select', { id: 'result-rule' },
    h('option', { value: '', text: 'Toutes les lignes' }),
    [...ruleOptions].sort(byLabel).map(([id, name]) => h('option', { value: id, text: name })));
  templateSelect.value = templateOptions.has(filters.template) || ['none', 'personal'].includes(filters.template) ? filters.template : '';
  ruleSelect.value = ruleOptions.has(filters.rule) ? filters.rule : '';
  bannerSelect.value = bannerOptions.has(filters.banner) || ['any', 'without'].includes(filters.banner) ? filters.banner : '';
  const exportLink = h('a', { class: 'button-link', id: 'result-export', text: 'Exporter (Excel)' });
  const clearAll = () => {
    search.value = ''; templateSelect.value = ''; ruleSelect.value = ''; bannerSelect.value = ''; shown = STEP;
    if (!isToday) { goDate(isoToday()); return; }
    apply();
  };
  const reset = h('button', { type: 'button', class: 'link-button', id: 'result-reset', text: 'Effacer les filtres', onclick: clearAll });

  const panel = h('div', { class: 'result-filter-panel', id: 'result-filters', hidden: !filtersOpen },
    h('div', { class: 'field' }, h('label', { for: 'result-template', text: 'Signature' }), templateSelect),
    h('div', { class: 'field' }, h('label', { for: 'result-banner', text: 'Bannière' }), bannerSelect),
    h('div', { class: 'field' }, h('label', { for: 'result-rule', text: 'Ligne de « Destinataires et périodes »' }), ruleSelect),
    h('div', { class: 'field result-date-field' }, h('label', { for: 'result-date', text: 'À la date du' }),
      h('div', { class: 'row' }, dateInput, isToday ? null : h('button', { type: 'button', class: 'small', text: 'Aujourd\'hui', onclick: () => goDate(isoToday()) }))));
  const toggle = h('button', { type: 'button', id: 'result-filters-toggle', class: 'result-filters-toggle', 'aria-expanded': String(filtersOpen), 'aria-controls': 'result-filters' });
  const showPanel = (open) => {
    filtersOpen = open;
    panel.hidden = !open;
    toggle.setAttribute('aria-expanded', String(open));
  };
  toggle.addEventListener('click', () => { showPanel(panel.hidden); if (filtersOpen) templateSelect.focus(); });
  // Échap dans le panneau : le referme et revient au bouton « Filtres ».
  panel.addEventListener('keydown', (e) => { if (e.key === 'Escape') { e.preventDefault(); showPanel(false); toggle.focus(); } });
  // Filtres actifs : une puce par filtre, retirable (la date n'apparaît que si ce n'est pas aujourd'hui).
  const active = h('div', { class: 'result-active', id: 'result-active' });
  const chip = (label, value, onRemove) => h('span', { class: 'filter-chip' },
    h('span', {}, label + ' : ', h('strong', { text: value })),
    h('button', { type: 'button', class: 'chip-remove', 'aria-label': 'Retirer le filtre ' + label.toLowerCase() + ' « ' + value + ' »', text: '✕', onclick: onRemove }));
  const templateLabel = (v) => (v === 'none' ? 'Aucune signature' : v === 'personal' ? 'Sa propre signature' : templateOptions.get(v) || v);
  const bannerLabel = (v) => (v === 'any' ? 'au moins une' : v === 'without' ? 'aucune' : '« ' + (bannerOptions.get(v) || v) + ' »');

  function drawActive() {
    const chips = [];
    if (filters.template) chips.push(chip('Signature', templateLabel(filters.template), () => { templateSelect.value = ''; shown = STEP; apply(); toggle.focus(); }));
    if (filters.banner) chips.push(chip('Bannière', bannerLabel(filters.banner), () => { bannerSelect.value = ''; shown = STEP; apply(); toggle.focus(); }));
    if (filters.rule) chips.push(chip('Ligne', ruleOptions.get(filters.rule) || filters.rule, () => { ruleSelect.value = ''; shown = STEP; apply(); toggle.focus(); }));
    if (!isToday) chips.push(chip('Date', dayText(day, true), () => goDate(isoToday())));
    toggle.replaceChildren(h('span', { text: 'Filtres' }), ...(chips.length ? [h('span', { class: 'filter-count', text: String(chips.length) })] : []));
    toggle.setAttribute('aria-label', chips.length ? 'Filtres (' + chips.length + (chips.length > 1 ? ' actifs)' : ' actif)') : 'Filtres');
    const any = chips.length || filters.q.trim();
    active.replaceChildren(...chips, any ? reset : '');
    active.hidden = !any;
  }

  function currentParams() {
    return { q: filters.q.trim(), template: filters.template, rule: filters.rule, banner: filters.banner, date: isToday ? '' : day };
  }

  const matches = (row) => {
    const q = filters.q.trim().toLocaleLowerCase('fr');
    if (q && !String(row.displayName).toLocaleLowerCase('fr').includes(q) && !String(row.address).toLowerCase().includes(q)) return false;
    if (filters.template === 'personal' && !row.personal) return false;
    if (filters.template === 'none' && (row.action !== 'NoSignature' || row.personal)) return false;
    if (filters.template && !['none', 'personal'].includes(filters.template) && (row.templateId !== filters.template || row.personal)) return false;
    if (filters.rule && row.ruleId !== filters.rule) return false;
    const additions = row.additions || [];
    if (filters.banner === 'any' && !additions.length) return false;
    if (filters.banner === 'without' && additions.length) return false;
    if (filters.banner && !['any', 'without'].includes(filters.banner) && !additions.some((a) => a.ruleId === filters.banner)) return false;
    return true;
  };

  // ---------- lignes : Personne / Signature (+ bannières ; la ligne qui décide en petit) ----------
  let selectedAddress = null;
  function signatureCell(row) {
    const sig = row.personal
      ? h('span', { class: 'result-signature personal', text: 'Sa propre signature', title: 'La signature écrite par la personne dans Outlook, gardée telle quelle' })
      : row.action === 'NoSignature'
        ? h('span', { class: 'pill none', text: 'Aucune signature' })
        : contextLink({ href: '#/templates/' + encodeURIComponent(row.templateId), text: row.templateName || row.templateId, className: 'result-signature', attrs: { title: 'Ouvrir la signature « ' + (row.templateName || row.templateId) + ' »' } });
    const additions = (row.additions || []).map((a) => h('li', { class: 'result-addition' }, '+ bannière ',
      contextLink({ href: '#/campagne/' + encodeURIComponent(a.ruleId), text: '« ' + a.name + ' »', className: 'result-banner', attrs: { title: 'Voir la fiche de la bannière « ' + a.name + ' »' } })));
    const via = h('div', { class: 'muted small-text result-via' }, 'selon ',
      contextLink({ href: '#/rules?regle=' + encodeURIComponent(row.ruleId), text: '« ' + row.ruleName + ' »', className: 'result-rule', attrs: { title: 'Ouvrir la ligne « ' + row.ruleName + ' » de Destinataires et périodes' } }),
      row.action === 'ApplyTemplate' && !row.personal && row.lock !== 'Enforced' ? ' · modifiable par la personne' : null);
    const internal = row.internal && (row.internal.signature || row.internal.templateId)
      ? h('div', { class: 'small-text result-internal' }, 'Messages internes : ', row.internal.templateId
        ? contextLink({ href: '#/templates/' + encodeURIComponent(row.internal.templateId), text: '« ' + (row.internal.signature || row.internal.templateId) + ' »', className: 'result-signature-internal' })
        : '« ' + row.internal.signature + ' »')
      : null;
    return [sig, additions.length ? h('ul', { class: 'result-additions' }, additions) : null, internal, via];
  }

  function rowElement(row) {
    const person = row.personId ? contextLink({ href: '#/directory?personne=' + encodeURIComponent(row.personId), text: row.displayName, className: 'result-person', attrs: { title: 'Ouvrir la fiche de ' + row.displayName } }) : h('strong', { text: row.displayName });
    const tr = h('tr', { class: 'selectable' + (row.address === selectedAddress ? ' selected' : ''), tabindex: '0', 'data-address': row.address, 'aria-label': row.displayName + ', ' + row.address + ' : voir sa signature' },
      h('td', {}, person, h('div', { class: 'muted small-text', text: row.address })),
      h('td', {}, signatureCell(row)));
    tr.addEventListener('click', (e) => { if (!e.target.closest('a')) select(row, tr); });
    tr.addEventListener('keydown', (e) => { if ((e.key === 'Enter' || e.key === ' ') && e.target === tr) { e.preventDefault(); select(row, tr); } });
    return tr;
  }

  function apply() {
    filters.q = search.value;
    filters.template = templateSelect.value;
    filters.rule = ruleSelect.value;
    filters.banner = bannerSelect.value;
    const visible = rows.filter(matches);
    tbody.replaceChildren(...visible.slice(0, shown).map(rowElement));
    moreButton.hidden = visible.length <= shown;
    moreButton.textContent = 'Afficher ' + Math.min(STEP, visible.length - shown) + ' de plus (' + visible.length + ' au total)';
    count.textContent = visible.length === rows.length ? plural(rows.length, 'adresse', 'adresses') : visible.length + ' ' + (visible.length > 1 ? 'adresses' : 'adresse') + ' sur ' + rows.length;
    const query = new URLSearchParams({ date: day });
    if (filters.q.trim()) query.set('q', filters.q.trim());
    if (filters.template && !['personal'].includes(filters.template)) query.set('template', filters.template);
    if (filters.rule) query.set('rule', filters.rule);
    exportLink.href = '/api/assignments/export?' + query.toString();
    exportLink.setAttribute('download', 'qui-recoit-quoi-' + day + '.csv'); // nom donné par la console (à renommer côté serveur)
    exportLink.title = 'Télécharger les adresses (recherche, signature et ligne en cours ; le filtre « bannière » n\'est pas repris)';
    empty.hidden = visible.length > 0;
    drawActive();
    // Filtres dans l'adresse (sans recharger l'écran) : le « Retour » d'une fiche les retrouve.
    const target = routeHref('result', null, currentParams());
    if (location.hash !== target) history.replaceState(null, '', target);
    return visible;
  }

  moreButton.addEventListener('click', () => { shown += STEP; apply(); });
  const empty = h('p', { class: 'empty', text: 'Aucune adresse ne correspond à ces filtres.', hidden: true });

  // ---------- détail : signature, puis « Pourquoi » et version texte repliés ----------
  async function select(row, tr, userChoice = true) {
    selectedAddress = row.address;
    tbody.querySelectorAll('tr').forEach((r) => r.classList.remove('selected'));
    if (tr) tr.classList.add('selected');
    const [sig, why] = await Promise.all([
      api('GET', '/api/signature?address=' + encodeURIComponent(row.address) + dateQuery),
      api('GET', '/api/rules/explain?address=' + encodeURIComponent(row.address) + dateQuery),
    ]);
    if (selectedAddress !== row.address) return; // une autre personne a été choisie entre-temps
    const narrow = window.matchMedia('(max-width: 900px)').matches;
    detail.replaceChildren(
      h('div', { class: 'detail-head result-detail-head' },
        h('h2', { text: row.displayName }),
        h('p', { class: 'muted small-text' }, row.address,
          row.personId ? [' · ', contextLink({ href: '#/directory?personne=' + encodeURIComponent(row.personId), text: 'Fiche de la personne' })] : null,
          ' · ', h('a', { href: '#/simulator/' + encodeURIComponent(row.address), text: 'Tester avec cette personne' }))),
      previewFrame(sig.data && sig.data.html, { personal: sig.data && sig.data.complement ? row.displayName : null }),
      why.ok ? explanation(why.data) : '',
      h('details', { class: 'result-text' }, h('summary', { text: 'Version texte' }),
        h('pre', { class: 'preview-text', text: (sig.data && sig.data.text) || '—' })));
    // Sur tablette, le détail est sous le tableau : on l'amène à l'écran quand on choisit une personne.
    if (narrow && tr && userChoice) detail.scrollIntoView({ block: 'start', behavior: 'smooth' });
  }

  search.addEventListener('input', () => { shown = STEP; apply(); });
  templateSelect.addEventListener('change', () => { shown = STEP; apply(); });
  ruleSelect.addEventListener('change', () => { shown = STEP; apply(); });
  bannerSelect.addEventListener('change', () => { shown = STEP; apply(); });

  const warnings = res.data.warnings && res.data.warnings.length ? h('div', { class: 'card' }, h('h3', { text: 'Points d\'attention' }), issuesList(res.data.warnings)) : null;
  main.replaceChildren(h('div', { class: 'dest-screen' }, backToRules, head,
    h('div', { class: 'stack result-top' },
      h('div', { class: 'result-toolbar' },
        h('div', { class: 'row result-search' }, search, toggle),
        h('div', { class: 'row result-tools' }, count, exportLink)),
      active,
      changes.length ? h('p', { class: 'small-text muted result-changes' }, 'Changements prévus le ',
        changes.flatMap((c, i) => [i ? ', ' : '', h('a', { href: '#/result', class: 'date-link', onclick: (e) => { e.preventDefault(); goDate(c); }, text: frDate(c) })])) : null,
      panel),
    h('div', { class: 'grid-2 result-layout' },
      h('div', { class: 'stack' },
        h('div', { class: 'table-wrap' }, h('table', { class: 'result-table' },
          h('thead', {}, h('tr', {}, h('th', { text: 'Personne' }), h('th', { text: 'Signature' }))),
          tbody)),
        moreButton,
        empty,
        warnings),
      detail)));
  const visible = apply();
  if (visible.length) select(visible[0], tbody.querySelector('tr'), false);
}

// Texte de chaque étape, dans les mots de l'écran (les textes de la console parlent encore d'« affectation »).
const STEP_TEXT = {
  Applied: (s) => 'Décide : c\'est la plus précise pour elle' + (s.reason ? ' (' + s.reason + ')' : '') + '.',
  Excluded: () => 'La concerne, mais elle en est exclue (exception).',
  NotTargeted: () => 'Ne la concerne pas.',
  NotReached: (s) => 'Sans effet : une signature plus précise passe avant' + (s.reason ? ' (' + s.reason + ')' : '') + '.',
  Disabled: () => 'Arrêtée : ignorée.',
  OutsidePeriod: () => 'Pas à cette date (hors de ses dates ou de ses jours).',
  OtherMessages: (s) => (String(s.messages).toLowerCase() === 'internal' ? 'Seulement pour les messages internes.' : String(s.messages).toLowerCase() === 'external' ? 'Seulement pour les messages vers l\'extérieur.' : 'Pour un autre type de message.'),
  Draft: () => 'Brouillon : pas pris en compte.',
};
const ADDITION_TEXT = {
  Applied: 'Ajoutée sous sa signature.',
  Excluded: 'La concerne, mais elle en est exclue (exception).',
  NotTargeted: 'Ne la concerne pas.',
  NotReached: 'Pas ajoutée : cette personne n\'a aucune signature (compte technique).',
  Disabled: 'Arrêtée : n\'est plus ajoutée.',
  OutsidePeriod: 'Pas à cette date (hors de sa période).',
  Draft: 'Brouillon : pas pris en compte.',
};

// « Pourquoi cette personne reçoit cette signature » (replié) : résumé, liens, puis la liste lue de haut en bas, et les
// bannières avec leur sort.
function explanation(data) {
  const statusClass = { Applied: 'applied', Excluded: 'excluded', NotReached: 'skipped', NotTargeted: 'skipped', Disabled: 'skipped', OutsidePeriod: 'skipped', OtherMessages: 'skipped', Draft: 'skipped' };
  const name = (data.person && data.person.name) || '';
  // Rang dans la liste telle que l'écran la montre (les brouillons, jamais pris en compte, ne sont pas comptés).
  const steps = (data.steps || []).filter((s) => s.status !== 'Draft');
  const rank = Math.max(1, steps.findIndex((s) => s.ruleId === data.ruleId) + 1);
  const additions = (data.additions || []).filter((a) => a.status !== 'Draft');
  const applied = additions.filter((a) => a.status === 'Applied').map((a) => '« ' + a.banner + ' »');
  let summary;
  if (data.person && data.person.enabled === false) summary = name + ' est désactivé(e) dans Personnes et services : aucune signature.';
  else if (!data.ruleId) summary = 'Aucune signature ne concerne ' + name + ' à cette date : donnez une signature à « tout le personnel ».';
  else {
    const reason = data.reason ? ' (' + data.reason + ')' : '';
    const line = 'choix « ' + data.ruleName + ' »' + reason + (rank > 1 ? ', plus précis pour elle que les autres' : '') + '.';
    summary = data.personal ? name + ' garde sa propre signature, écrite dans Outlook : ' + line
      : !data.templateId ? name + ' ne reçoit aucune signature : ' + line
        : name + ' reçoit la signature « ' + data.signature + ' » : ' + line;
    if (applied.length) summary += applied.length > 1 ? ' Les bannières ' + applied.join(', ') + ' sont ajoutées dessous.' : ' La bannière ' + applied[0] + ' est ajoutée dessous.';
  }
  const links = [];
  if (data.templateId) links.push(contextLink({ href: '#/templates/' + encodeURIComponent(data.templateId), text: 'Signature « ' + data.signature + ' »' }));
  if (data.ruleId) links.push(contextLink({ href: '#/rules?regle=' + encodeURIComponent(data.ruleId), text: 'Ligne « ' + data.ruleName + ' »' }));
  const why = h('details', { class: 'why', id: 'result-why', open: whyOpen || undefined },
    h('summary', { text: 'Pourquoi cette signature ?' }),
    h('p', { class: 'why-summary', text: capital(summary) }),
    data.internal && data.internal.summary ? h('p', { class: 'why-summary why-internal', text: data.internal.summary }) : null,
    links.length ? h('p', { class: 'why-links small-text' }, links.map((l, i) => [i ? ' · ' : '', l]).flat()) : null,
    h('p', { class: 'small-text muted', text: 'Les signatures qui la concernent, de la plus précise à la moins précise :' }),
    h('ol', { class: 'why-steps' }, steps.map((s, i) => h('li', { class: 'why-step ' + (statusClass[s.status] || 'skipped') },
      contextLink({ href: '#/rules?regle=' + encodeURIComponent(s.ruleId), text: (i + 1) + '. « ' + s.ruleName + ' »', className: 'why-rule' }),
      h('span', { class: 'muted small-text', text: ' — ' + s.signature }),
      h('div', { class: 'small-text', text: (STEP_TEXT[s.status] || (() => s.text))(s) })))),
    additions.length ? [h('p', { class: 'small-text muted', text: 'Bannières :' }),
      h('ul', { class: 'why-steps why-additions' }, additions.map((a) => h('li', { class: 'why-step ' + (statusClass[a.status] || 'skipped') },
        contextLink({ href: '#/campagne/' + encodeURIComponent(a.ruleId), text: '« ' + a.banner + ' »', className: 'why-rule' }),
        h('div', { class: 'small-text', text: ADDITION_TEXT[a.status] || a.text }))))] : null,
    h('p', { class: 'muted small-text' }, 'Pour nommer cette personne dans une autre signature ou ajouter une exception : ', contextLink({ href: '#/rules', text: 'Destinataires et périodes' }), '.'));
  why.addEventListener('toggle', () => { whyOpen = why.open; });
  return why;
}
